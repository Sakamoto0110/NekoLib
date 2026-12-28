using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace NekoLib.Http.RuntimeTests.Streaming
{
    // A scripted HTTP/1.1 peer. The response never sends the final chunk.
    // Waiting for EOF at the peer distinguishes task cancellation from socket release.
    public sealed class StreamingTests
    {
        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public async Task FirstBlockArrivesBeforeEofAndCancellationClosesSocket(bool events, bool cancelLifetime)
        {
            using var peer = new Peer();
            using var transport = peer.CreateClient();
            using var lifetime = new CancellationTokenSource();
            using var read = new CancellationTokenSource();
            var endpoint = HttpEndpoint.Get<string>("read", RelativeUri.FromPathSegments("stream"));
            var client = new HttpApiClient(transport, HttpApiCatalog.Create(b => b.Register(endpoint)));
            var opening = client.OpenStreamAsync(endpoint, cancellationToken: lifetime.Token);
            await peer.AcceptAsync();
            var body = events ? "data:first\r\r" : "first";
            await peer.WriteAsync("HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\n" +
                "Transfer-Encoding: chunked\r\n\r\n" + body.Length.ToString("X") + "\r\n" + body + "\r\n");

            using var response = await Within(opening);
            Task pending;
            if (events)
            {
                var reader = response.OpenEventStream();
                Assert.Equal("first", (await Within(reader.ReadAsync())).Data);
                pending = reader.ReadAsync(read.Token);
            }
            else
            {
                var bytes = new byte[5];
                int length = 0;
                while (length < bytes.Length)
                {
                    var count = await Within(response.ReadAsync(bytes, length, bytes.Length - length));
                    Assert.True(count > 0);
                    length += count;
                }
                Assert.Equal(body, Encoding.ASCII.GetString(bytes));
                pending = response.ReadAsync(bytes, 0, 1, read.Token);
            }

            Assert.False(pending.IsCompleted);
            await Within(Task.Run(() => (cancelLifetime ? lifetime : read).Cancel()));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Within(pending));
            await peer.ExpectDisconnectAsync();
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task UploadReachesPeerBeforeSourceEnds(bool cancel)
        {
            using var peer = new Peer();
            using var transport = peer.CreateClient();
            using var lifetime = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            using var source = new GatedSource();
            var endpoint = HttpEndpoint.Create<int, string>("write", HttpMethod.Post,
                id => RelativeUri.FromPathSegments("upload", id.ToString()));
            var client = new HttpApiClient(transport, HttpApiCatalog.Create(b => b.Register(endpoint)));
            var upload = client.UploadAsync(endpoint, 1, source, 65536, cancellationToken: lifetime.Token);
            await peer.AcceptAsync();
            await peer.ReadThroughAsync("xxxx", 128);
            Assert.False(upload.IsCompleted);
            if (cancel)
            {
                lifetime.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Within(upload));
                await peer.ExpectDisconnectAsync();
            }
            else
            {
                source.Complete();
                await peer.ReadThroughAsync("\r\n0\r\n\r\n", 70000);
                await peer.WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\nok");
                Assert.Equal("ok", (await Within(upload)).RequireValue());
            }
            Assert.True(source.CanRead);
        }

        private static async Task Within(Task task)
        {
            if (await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(5))) != task)
                throw new TimeoutException("The loopback exchange stalled.");
            await task;
        }

        private static async Task<T> Within<T>(Task<T> task)
        {
            await Within((Task)task);
            return await task;
        }

        private sealed class GatedSource : MemoryStream
        {
            private readonly TaskCompletionSource<bool> _release =
                new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            private bool _sent;

            public override bool CanSeek => false;
            public void Complete() => _release.TrySetResult(true);

            public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken token)
            {
                if (!_sent)
                {
                    _sent = true;
                    count = Math.Min(7, count);
                    for (int i = 0; i < count; ++i)
                        buffer[offset + i] = (byte)'x';
                    return count;
                }
                using (token.Register(() => _release.TrySetCanceled()))
                    await _release.Task;
                return 0;
            }
        }

        private sealed class Peer : IDisposable
        {
            private readonly TcpListener _listener = new TcpListener(IPAddress.Loopback, 0);
            private TcpClient _connection;
            private NetworkStream _stream;
            private BufferedStream _input;

            public Peer() => _listener.Start(1);

            public HttpClient CreateClient()
            {
                var handler = new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false };
                return new HttpClient(handler)
                {
                    BaseAddress = new Uri("http://" + _listener.LocalEndpoint + "/"),
                    Timeout = TimeSpan.FromSeconds(8)
                };
            }

            public async Task AcceptAsync()
            {
                _connection = await Within(_listener.AcceptTcpClientAsync());
                _stream = _connection.GetStream();
                _input = new BufferedStream(_stream);
                var request = await ReadThroughAsync("\r\n\r\n", 8192);
                if (request.IndexOf("100-continue", StringComparison.OrdinalIgnoreCase) >= 0)
                    await WriteAsync("HTTP/1.1 100 Continue\r\n\r\n");
            }

            public Task WriteAsync(string text)
            {
                var bytes = Encoding.ASCII.GetBytes(text);
                return Within(_stream.WriteAsync(bytes, 0, bytes.Length));
            }

            public Task<string> ReadThroughAsync(string marker, int maximum)
                => Within(ReadUntilAsync(marker, maximum));

            private async Task<string> ReadUntilAsync(string marker, int maximum)
            {
                var result = new StringBuilder();
                var buffer = new byte[1];
                for (int i = 0; i < maximum; ++i)
                {
                    if (await _input.ReadAsync(buffer, 0, 1) == 0)
                        throw new EndOfStreamException();
                    result.Append((char)buffer[0]);
                    if (result.Length >= marker.Length &&
                        result.ToString(result.Length - marker.Length, marker.Length) == marker)
                        return result.ToString();
                }
                throw new InvalidDataException("Expected delimiter missing.");
            }

            public async Task ExpectDisconnectAsync()
            {
                try
                {
                    var buffer = new byte[4096];
                    await Within(DrainAsync(buffer));
                }
                catch (IOException ex) when (ex.InnerException is SocketException socket &&
                    (socket.SocketErrorCode == SocketError.ConnectionReset ||
                     socket.SocketErrorCode == SocketError.ConnectionAborted))
                {
                    // A TCP reset also proves the peer connection was released.
                }
            }

            private async Task DrainAsync(byte[] buffer)
            {
                int total = 0;
                int count;
                while ((count = await _input.ReadAsync(buffer, 0, buffer.Length)) > 0)
                {
                    total += count;
                    Assert.InRange(total, 1, 70000);
                }
            }

            public void Dispose()
            {
                _connection?.Dispose();
                _listener.Stop();
            }
        }
    }
}
