using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using NekoLib.Http.Serialization;
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace NekoLib.Http.RuntimeTests.Hosting;

public sealed class Http2UploadTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task Http2ReplyCanStartWhileUploadIsInProgress(bool reject, bool finishResponseEarly)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var source = new GatedUploadSource();
        var responseFlushed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requestDrained = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var codec = new ReplyCodec();
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseKestrelCore().ConfigureKestrel(server =>
            server.Listen(IPAddress.Loopback, 0, listener => listener.Protocols = HttpProtocols.Http2));

        await using var app = builder.Build();
        app.Run(async context =>
        {
            var prefix = new byte[1];
            await context.Request.Body.ReadExactlyAsync(prefix, deadline.Token);
            Assert.Equal((byte)1, prefix[0]);
            await source.TailReadStarted.Task.WaitAsync(deadline.Token);

            context.Response.StatusCode = reject ? StatusCodes.Status409Conflict : StatusCodes.Status200OK;
            context.Response.ContentType = "text/plain";
            var body = reject ? "conflict" : finishResponseEarly ? "accepted" : "accepted:";
            await context.Response.WriteAsync(body, deadline.Token);
            if (finishResponseEarly)
                await context.Response.CompleteAsync();
            else
                await context.Response.Body.FlushAsync(deadline.Token);
            responseFlushed.TrySetResult();

            if (reject)
                return;

            var tail = new byte[1];
            await context.Request.Body.ReadExactlyAsync(tail, deadline.Token);
            Assert.Equal((byte)2, tail[0]);
            Assert.Equal(0, await context.Request.Body.ReadAsync(tail, deadline.Token));
            requestDrained.TrySetResult();
            if (!finishResponseEarly)
                await context.Response.WriteAsync("2", deadline.Token);
        });

        await app.StartAsync(deadline.Token);
        using var transport = new HttpClient(new SocketsHttpHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false
        }) { BaseAddress = new Uri(app.Urls.Single()) };
        var endpoint = HttpEndpoint.Create<int, UploadReply>("upload", HttpMethod.Post,
            _ => RelativeUri.FromPathSegments("upload"), configureRequest: (request, _) =>
            {
                request.Version = HttpVersion.Version20;
                request.VersionPolicy = HttpVersionPolicy.RequestVersionExact;
            });
        var api = new HttpApiClient(transport, HttpApiCatalog.Create(catalog => catalog.Register(endpoint)),
            new HttpApiClientOptions { BodySerializer = codec });

        try
        {
            var upload = api.UploadAsync(endpoint, 1, source, maximumBytes: 2,
                cancellationToken: deadline.Token);
            await responseFlushed.Task.WaitAsync(deadline.Token);
            if (!reject)
            {
                if (finishResponseEarly)
                    Assert.Equal("accepted", await codec.Decoded.Task.WaitAsync(deadline.Token));
                Assert.False(upload.IsCompleted);
                source.ReleaseTail.TrySetResult();
            }

            var reply = await upload.WaitAsync(deadline.Token);
            Assert.Equal(HttpVersion.Version20, reply.HttpVersion);
            Assert.Equal(reject ? HttpStatusCode.Conflict : HttpStatusCode.OK, reply.StatusCode);
            Assert.Equal(reject ? "conflict" : finishResponseEarly ? "accepted" : "accepted:2", reply.Body);
            Assert.True(source.CanRead);
            if (reject)
            {
                Assert.True(source.TailReadCancelled);
                Assert.False(source.ReleaseTail.Task.IsCompleted);
            }
            else
            {
                await requestDrained.Task.WaitAsync(deadline.Token);
                Assert.False(source.TailReadCancelled);
                Assert.Equal(reply.Body, reply.RequireValue().Body);
            }
        }
        finally
        {
            source.ReleaseTail.TrySetResult();
            using var stopDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await app.StopAsync(stopDeadline.Token);
        }
    }

    private sealed record UploadReply(string Body);

    private sealed class ReplyCodec : IHttpBodySerializer
    {
        public TaskCompletionSource<string> Decoded { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public string MediaType => "text/plain";

        public string Serialize(object value, Type declaredType) =>
            throw new InvalidOperationException("The upload must stream its source.");

        public object Deserialize(string content, Type declaredType)
        {
            Decoded.TrySetResult(content);
            return new UploadReply(content);
        }
    }

    private sealed class GatedUploadSource : MemoryStream
    {
        private int _readCount;

        public override bool CanSeek => false;
        public TaskCompletionSource TailReadStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseTail { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool TailReadCancelled { get; private set; }

        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            switch (++_readCount)
            {
                case 1:
                    buffer[offset] = 1;
                    return 1;
                case 2:
                    TailReadStarted.TrySetResult();
                    try
                    {
                        await ReleaseTail.Task.WaitAsync(cancellationToken);
                    }
                    catch (OperationCanceledException)
                    {
                        TailReadCancelled = true;
                        throw;
                    }
                    buffer[offset] = 2;
                    return 1;
                default:
                    return 0;
            }
        }
    }
}
