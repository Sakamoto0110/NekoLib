using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace NekoLib.Http.Tests.Unit
{
    public sealed class HttpStreamingTests
    {
        private static readonly HttpEndpoint<string> Feed =
            HttpEndpoint.Get<string>("feed", RelativeUri.FromPathSegments("feed"));

        [Fact]
        public async Task StreamingEnforcesIdentityAndCancellationBeforeBuildingTheRequest()
        {
            var calls = 0;
            var endpoint = HttpEndpoint.Create<int, string>("write", HttpMethod.Put,
                id => { calls++; return RelativeUri.FromPathSegments("write"); });
            using var http = Client(_ => throw new InvalidOperationException("Unexpected transport."));
            var api = Api(http, endpoint);
            using var source = new MemoryStream();
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();

            var other = HttpEndpoint.Get<string>("write", RelativeUri.FromPathSegments("write"));
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => api.OpenStreamAsync(other));
            Assert.Contains("different endpoint instance", error.Message);
            await Assert.ThrowsAsync<InvalidOperationException>(() => api.OpenStreamAsync(Feed));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => api.OpenStreamAsync(endpoint, 1, cancellationToken: cancelled.Token));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => api.UploadAsync(endpoint, 1, source, 10, cancellationToken: cancelled.Token));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => api.OpenStreamAsync(endpoint, 1, 0));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => api.UploadAsync(endpoint, 1, source, 0));
            Assert.Equal(0, calls);
        }

        [Fact]
        public async Task DownloadReportsWrittenBytesAndLeavesTransportAndDestinationOpen()
        {
            var endpoint = HttpEndpoint.Post<int, string>("report", id => RelativeUri.FromPathSegments("report"));
            var calls = 0;
            var body = new FragmentedStream("done");
            using var http = Client(async message =>
            {
                calls++;
                Assert.Equal("12", await message.Content.ReadAsStringAsync());
                var reply = new HttpResponseMessage(HttpStatusCode.BadRequest)
                {
                    Content = new StreamContent(calls == 1 ? body : new FragmentedStream("err"))
                };
                reply.Headers.Add("X-Trace", "one");
                reply.Content.Headers.Add("X-Trace", "two");
                return reply;
            });
            var api = Api(http, endpoint, 3);
            using var output = new MemoryStream();
            var progress = new Recorder();
            using (var result = await api.OpenStreamAsync(endpoint, 12, 4))
            {
                Assert.False(result.IsSuccessStatusCode);
                Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
                Assert.Equal(new[] { "one", "two" }, result.Headers["x-trace"]);
                Assert.Throws<InvalidOperationException>(() => result.OpenEventStream());
                Assert.Equal(4, await result.DownloadToAsync(output, progress));
                Assert.Equal(new long[] { 1, 2, 3, 4 }, progress.Values);
            }
            Assert.False(body.CanRead);
            Assert.True(output.CanWrite);
            Assert.Equal("done", Encoding.UTF8.GetString(output.ToArray()));
            Assert.Equal("err", (await api.SendAsync(endpoint, 12)).Body);
            Assert.Equal(2, calls);
        }

        [Theory]
        [InlineData(null, 3)]
        [InlineData(2L, 3)]
        [InlineData(4L, 0)]
        public async Task DownloadRejectsExcessAndClosesBody(long? declared, int expectedPrefix)
        {
            var source = new FragmentedStream("abcd");
            using var http = Client(_ =>
            {
                var content = new StreamContent(source);
                content.Headers.ContentLength = declared;
                return Task.FromResult(new HttpResponseMessage { Content = content });
            });
            using var response = await Api(http, Feed, 3).OpenStreamAsync(Feed);
            using var output = new MemoryStream();
            await Assert.ThrowsAsync<InvalidDataException>(() => response.DownloadToAsync(output));
            Assert.Equal(expectedPrefix, output.Length);
            Assert.False(source.CanRead);
            await Assert.ThrowsAsync<ObjectDisposedException>(() => response.ReadAsync(new byte[1], 0, 1));
        }

        [Fact]
        public async Task IdleCancellationDisposesEvenWithoutAnotherRead()
        {
            using var lifetime = new CancellationTokenSource();
            var source = new FragmentedStream("unused");
            using var http = Events(source);
            using var response = await Api(http, Feed).OpenStreamAsync(Feed, cancellationToken: lifetime.Token);
            Assert.True(source.CanRead);
            lifetime.Cancel();
            Assert.False(source.CanRead);
            response.Dispose();
        }

        [Fact]
        public async Task UploadUsesCurrentPositionAndBoundedReplyAndCannotReplay()
        {
            var configured = 0;
            var upload = HttpEndpoint.Create<int, string>("upload", HttpMethod.Put,
                id => RelativeUri.FromPathSegments("items", id.ToString()), configureRequest: (request, id) =>
                {
                    configured++;
                    Assert.Equal("image/png", request.Content.Headers.ContentType.MediaType);
                    Assert.Equal(3, request.Content.Headers.ContentLength);
                });
            using var source = new MemoryStream(new byte[] { 0, 1, 2, 3 }) { Position = 1 };
            var progress = new Recorder();
            using var http = Client(async message =>
            {
                Assert.Equal("/items/42", message.RequestUri.AbsolutePath);
                using var sink = new MemoryStream();
                await message.Content.CopyToAsync(sink);
                Assert.Equal(new byte[] { 1, 2, 3 }, sink.ToArray());
                await Assert.ThrowsAsync<InvalidOperationException>(() => message.Content.CopyToAsync(sink));
                return new HttpResponseMessage { Content = new StringContent("large") };
            });
            var api = Api(http, upload, 3);
            await Assert.ThrowsAsync<InvalidDataException>(() => api.UploadAsync(upload, 42, source, 2));
            Assert.Equal(0, configured);
            await Assert.ThrowsAsync<HttpResponseContentTooLargeException>(
                () => api.UploadAsync(upload, 42, source, 3, "image/png", progress));
            Assert.True(source.CanRead);
            Assert.Equal(1, configured);
            Assert.Equal(new long[] { 3 }, progress.Values);
        }

        [Theory]
        [InlineData("abc", false)]
        [InlineData("abcd", true)]
        public async Task UnknownLengthUploadNeverWritesBeyondLimit(string input, bool exceeds)
        {
            var endpoint = HttpEndpoint.Create<int, string>("put", HttpMethod.Put,
                id => RelativeUri.FromPathSegments("put"));
            using var source = new FragmentedStream(input);
            using var sink = new MemoryStream();
            using var http = Client(async message =>
            {
                Assert.True(message.Headers.TransferEncodingChunked);
                await message.Content.CopyToAsync(sink);
                return new HttpResponseMessage(HttpStatusCode.Conflict) { Content = new StringContent("conflict") };
            });
            var progress = new Recorder();
            var task = Api(http, endpoint).UploadAsync(endpoint, 1, source, 3, progress: progress);
            if (exceeds)
                await Assert.ThrowsAsync<InvalidDataException>(() => task);
            else
                Assert.Equal("conflict", (await task).Body);
            Assert.Equal("abc", Encoding.UTF8.GetString(sink.ToArray()));
            Assert.Equal(new long[] { 1, 2, 3 }, progress.Values);
            Assert.True(source.CanRead);
        }

        [Fact]
        public async Task UploadRejectsConflictingBodiesBeforeTransport()
        {
            var normal = HttpEndpoint.Post<int, string>("post", id => RelativeUri.FromPathSegments("p"));
            var overridden = HttpEndpoint.Create<int, string>("put", HttpMethod.Put,
                id => RelativeUri.FromPathSegments("p"), configureRequest: (m, id) => m.Content = null);
            using var source = new MemoryStream();
            using var http = Client(_ => throw new Exception("Unexpected transport."));
            foreach (var endpoint in new[] { normal, overridden })
                await Assert.ThrowsAsync<InvalidOperationException>(
                    () => Api(http, endpoint).UploadAsync(endpoint, 1, source, 1));
            Assert.True(source.CanRead);
        }

        [Fact]
        public async Task EventsHandleFragmentedUtf8AllLineEndingsAndPersistentState()
        {
            var source = new FragmentedStream(
                "\uFEFFid: 42\r\n: comment\nevent: ignored\rretry: 005\r\n\r\n" +
                "data:  λ🍒:fruit\rdata:two\nevent: price\rid: no\0pe\nretry: +9\nData: ignored\n\n" +
                "data\r\rid\ndata:\ndata\nretry: １２\n\nid: final\n\nid: pending\ndata: incomplete\n");
            using var http = Events(source);
            using var response = await Api(http, Feed).OpenStreamAsync(Feed);
            using var events = response.OpenEventStream();
            await Assert.ThrowsAsync<InvalidOperationException>(() => response.ReadAsync(new byte[1], 0, 1));
            Assert.Throws<InvalidOperationException>(() => response.OpenEventStream());
            var first = await events.ReadAsync();
            Assert.Equal(" λ🍒:fruit\ntwo", first.Data);
            Assert.Equal("price", first.Type);
            Assert.Equal("42", first.LastEventId);
            Assert.Equal(5, events.RetryMilliseconds);
            var second = await events.ReadAsync();
            Assert.Equal("", second.Data);
            Assert.Equal("message", second.Type);
            Assert.Equal("42", second.LastEventId);
            var third = await events.ReadAsync();
            Assert.Equal("", third.LastEventId);
            Assert.Equal("\n", third.Data);
            Assert.Equal(5, events.RetryMilliseconds);
            Assert.Null(await events.ReadAsync());
            Assert.Equal("final", events.LastEventId);
            Assert.Null(await events.ReadAsync());
            events.Dispose();
            Assert.False(source.CanRead);
        }

        [Theory]
        [InlineData(":123456789")]
        [InlineData("data:λ\n\n")]
        [InlineData(":\n:\n:\n:\n\n")]
        [InlineData("data:\nid\n\n")]
        public async Task EventLimitIncludesCommentsFieldsAndUnterminatedLines(string input)
        {
            var source = new FragmentedStream(input);
            using var http = Events(source);
            using var response = await Api(http, Feed).OpenStreamAsync(Feed);
            using var events = response.OpenEventStream(7);
            await Assert.ThrowsAsync<InvalidDataException>(() => events.ReadAsync());
            Assert.False(source.CanRead);
        }

        [Fact]
        public async Task EventLimitResetsForEveryCompleteBlock()
        {
            using var http = Events(new FragmentedStream("\uFEFFdata:a\r\n\r\ndata:b\n\n"));
            using var response = await Api(http, Feed).OpenStreamAsync(Feed);
            Assert.Throws<ArgumentOutOfRangeException>(() => response.OpenEventStream(0));
            using var events = response.OpenEventStream(7);
            Assert.Equal("a", (await events.ReadAsync()).Data);
            Assert.Equal("b", (await events.ReadAsync()).Data);
            Assert.Null(await events.ReadAsync());
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public async Task BodylessResponseLengthDescribesTheRepresentation(bool buffered, bool head)
        {
            var endpoint = HttpEndpoint.Create<int, string>("feed", head ? HttpMethod.Head : HttpMethod.Get,
                id => RelativeUri.FromPathSegments("feed"));
            var status = head ? HttpStatusCode.OK : HttpStatusCode.NotModified;
            using var http = Client(_ =>
            {
                var content = new ByteArrayContent(Array.Empty<byte>());
                content.Headers.ContentLength = 4096;
                return Task.FromResult(new HttpResponseMessage(status) { Content = content });
            });
            var api = Api(http, endpoint, 8);

            if (buffered)
            {
                var reply = await api.SendAsync(endpoint, 1);
                Assert.Equal(status, reply.StatusCode);
                Assert.Equal("4096", Assert.Single(reply.Headers["Content-Length"]));
                Assert.Equal("", reply.Body);
            }
            else
            {
                using var response = await api.OpenStreamAsync(endpoint, 1);
                Assert.Equal(status, response.StatusCode);
                Assert.Equal("4096", Assert.Single(response.Headers["Content-Length"]));
                Assert.Equal(0, await response.ReadAsync(new byte[1], 0, 1));
            }
        }

        [Fact]
        public async Task IncompleteBomAtEofStillConsumesTheEventBudget()
        {
            using var http = Events(new MemoryStream(new byte[] { 0xef, 0xbb }));
            using var response = await Api(http, Feed).OpenStreamAsync(Feed);
            using var events = response.OpenEventStream(1);
            await Assert.ThrowsAsync<InvalidDataException>(() => events.ReadAsync());
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task CancellationWhileOpeningReleasesLateBody(bool upload)
        {
            var delayed = new DeferredContent();
            using var lifetime = new CancellationTokenSource();
            using var sourceStream = new MemoryStream();
            using var http = Client(_ => Task.FromResult(new HttpResponseMessage { Content = delayed }));
            var endpoint = HttpEndpoint.Create<int, string>("put", HttpMethod.Put,
                id => RelativeUri.FromPathSegments("put"));
            Task open = upload
                ? Api(http, endpoint).UploadAsync(endpoint, 1, sourceStream, 1024, cancellationToken: lifetime.Token)
                : Api(http, Feed).OpenStreamAsync(Feed, cancellationToken: lifetime.Token);
            await delayed.Started.Task;
            lifetime.Cancel();
            var source = new NotifyingStream();
            try
            {
                Assert.Same(open, await Task.WhenAny(open, Task.Delay(1500)));
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => open);
            }
            finally { delayed.Available.TrySetResult(source); }
            Assert.Same(source.Closed.Task, await Task.WhenAny(source.Closed.Task, Task.Delay(1500)));
        }

        [Fact]
        public async Task EarlyReplyDoesNotReturnAnActiveUploadSourceToItsCaller()
        {
            var endpoint = HttpEndpoint.Create<int, string>("put", HttpMethod.Put, id => RelativeUri.FromPathSegments("put"));
            using var source = new PausedStream();
            Task pending = null;
            using var http = Client(message =>
            {
                pending = message.Content.CopyToAsync(Stream.Null);
                return Task.FromResult(new HttpResponseMessage { Content = new StringContent("ok") });
            });
            var reply = Api(http, endpoint).UploadAsync(endpoint, 1, source, 1024);
            await source.Started.Task;
            try { Assert.False(reply.IsCompleted); }
            finally { source.End.TrySetResult(0); }
            Assert.Equal("ok", (await reply).Body);
            await pending;
            Assert.True(source.CanRead);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task FailedRequestConfigurationDisposesAssignedContent(bool typed)
        {
            using var source = new MemoryStream();
            using var http = Client(_ => throw new InvalidOperationException("Unexpected transport."));
            var uri = RelativeUri.FromPathSegments("feed");
            var failure = new FormatException("Invalid request configuration.");

            void Configure(HttpRequestMessage message)
            {
                message.Content = new StreamContent(source);
                throw failure;
            }

            var fixedEndpoint = HttpEndpoint.Get<string>("fixed", uri, Configure);
            var typedEndpoint = HttpEndpoint.Get<int, string>("typed", _ => uri, (message, _) => Configure(message));
            Task open = typed
                ? Api(http, typedEndpoint).OpenStreamAsync(typedEndpoint, 1)
                : Api(http, fixedEndpoint).OpenStreamAsync(fixedEndpoint);

            Assert.Same(failure, await Assert.ThrowsAsync<FormatException>(() => open));
            Assert.False(source.CanRead);
        }

        private sealed class PausedStream : MemoryStream
        {
            public override bool CanSeek => false;
            public readonly TaskCompletionSource<bool> Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
            public readonly TaskCompletionSource<int> End = new(TaskCreationOptions.RunContinuationsAsynchronously);

            public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken token)
            {
                Started.TrySetResult(true);
                return End.Task;
            }
        }

        private sealed class NotifyingStream : MemoryStream
        {
            public readonly TaskCompletionSource<bool> Closed = new(TaskCreationOptions.RunContinuationsAsynchronously);

            protected override void Dispose(bool disposing)
            {
                base.Dispose(disposing);
                if (disposing) Closed.TrySetResult(true);
            }
        }

        private sealed class DeferredContent : HttpContent
        {
            public readonly TaskCompletionSource<bool> Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
            public readonly TaskCompletionSource<Stream> Available = new(TaskCreationOptions.RunContinuationsAsynchronously);

            protected override Task<Stream> CreateContentReadStreamAsync()
            {
                Started.TrySetResult(true);
                return Available.Task;
            }

            protected override Task SerializeToStreamAsync(Stream stream, TransportContext context) =>
                throw new InvalidOperationException("The content must be streamed.");

            protected override bool TryComputeLength(out long length)
            {
                length = 0;
                return false;
            }
        }

        private static HttpClient Events(Stream source) => Client(_ =>
        {
            var content = new StreamContent(source);
            content.Headers.ContentType = MediaTypeHeaderValue.Parse("Text/Event-Stream; charset=utf-8");
            return Task.FromResult(new HttpResponseMessage { Content = content });
        });

        private static HttpClient Client(Func<HttpRequestMessage, Task<HttpResponseMessage>> send)
            => new HttpClient(new Handler(send)) { BaseAddress = new Uri("http://example.test/") };

        private static HttpApiClient Api(HttpClient http, HttpEndpoint endpoint, int maximum = 1024)
            => new HttpApiClient(http, HttpApiCatalog.Create(b => b.Register(endpoint)),
                new HttpApiClientOptions { MaxResponseContentBytes = maximum });

        private sealed class Handler : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, Task<HttpResponseMessage>> _send;
            public Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) => _send = send;
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
                => _send(request);
        }

        private sealed class FragmentedStream : MemoryStream
        {
            public FragmentedStream(string input) : base(Encoding.UTF8.GetBytes(input)) { }
            public override bool CanSeek => false;
            public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken token)
                => base.ReadAsync(buffer, offset, Math.Min(1, count), token);
        }

        private sealed class Recorder : IProgress<long>
        {
            public readonly List<long> Values = new List<long>();
            public void Report(long value) => Values.Add(value);
        }
    }
}
