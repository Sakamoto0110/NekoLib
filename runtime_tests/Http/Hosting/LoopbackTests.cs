using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using NekoLib.Http.AspNetCore;
using NekoLib.Http.Contracts;
using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using static NekoLib.Http.RuntimeTests.Hosting.RoundTrip;

namespace NekoLib.Http.RuntimeTests.Hosting;

public sealed class LoopbackTests
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(10);

    private static ValueTask<bool> Allowed(HttpContext context, CancellationToken token)
        => ValueTask.FromResult(context.Request.Headers["X-Test-Access"] == "allowed");

    private static void MapProducts(IEndpointRouteBuilder routes)
    {
        routes.MapGet("/ordinary", () => "plain");
        routes.MapContract(Echo, (_, input, _) => Task.FromResult(input));
        routes.MapContract(Get, (context, input, token) =>
            Task.FromResult(new Product { Id = input.Id, Name = input.Label }));
        routes.MapContract(Post, (context, input, token) =>
            Task.FromResult(new Product { Id = input.Id, Name = input.Body.Name }), maximumRequestBytes: 64);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ContractsAndFirstEventRoundTripAndCancellationReleasesPublisher(bool frameworkClient)
    {
        var disconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var host = await LoopbackHttpHost.StartAsync(Allowed, routes =>
        {
            MapProducts(routes);
            routes.MapEventStream("/events", async (context, writer, token) =>
            {
                await writer.WriteAsync("line one\r\n line two\r", "product", "7", 123);
                try { await Task.Delay(Deadline, token); }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    disconnected.TrySetResult();
                }
            });
        });

        Assert.Equal("127.0.0.1", host.BaseAddress.Host);
        Assert.True(host.BaseAddress.Port > 0);
        if (frameworkClient)
            await RunFrameworkClientAsync(host.BaseAddress.Port);
        else
            await RunAsync(host.BaseAddress.Port).WaitAsync(Deadline);
        await disconnected.Task.WaitAsync(Deadline);
    }

    private static async Task RunFrameworkClientAsync(int port)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "framework",
            "NekoLib.Http.RuntimeTests.FrameworkClient.exe");
        using var process = Process.Start(new ProcessStartInfo(path, port.ToString())
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true
        });
        Assert.NotNull(process);
        try
        {
            await process.WaitForExitAsync().WaitAsync(Deadline);
            var error = await process.StandardError.ReadToEndAsync();
            Assert.True(process.ExitCode == 0, $"Framework probe exit {process.ExitCode}. {error}");
        }
        finally
        {
            if (!process.HasExited)
                process.Kill();
        }
    }

    [Fact]
    public async Task EveryRouteRequiresConsumerAuthorizationAndLoopbackAuthority()
    {
        int calls = 0;
        await using var host = await LoopbackHttpHost.StartAsync(Allowed, routes =>
        {
            MapProducts(routes);
            routes.MapEventStream("/events", (_, _, _) =>
            {
                Interlocked.Increment(ref calls);
                return Task.CompletedTask;
            });
        });
        using var http = CreateClient(host.BaseAddress.Port, false);
        foreach (var path in new[] { "ordinary", "products/42?label=x", "events" })
        {
            using var result = await http.GetAsync(path);
            Assert.Equal(HttpStatusCode.Forbidden, result.StatusCode);
        }
        Assert.Equal(0, calls);
        http.DefaultRequestHeaders.Host = "example.test";
        using var invalid = await http.GetAsync("ordinary");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    [Fact]
    public async Task InvalidBindingWrongMethodAndOversizedBodiesFailBeforeDispatch()
    {
        int calls = 0;
        await using var host = await LoopbackHttpHost.StartAsync(Allowed, routes =>
        {
            routes.MapContract(Post, (_, input, _) =>
            {
                Interlocked.Increment(ref calls);
                return Task.FromResult(new Product());
            }, maximumRequestBytes: 32);
            routes.MapContract(Get, (_, input, _) =>
            {
                Interlocked.Increment(ref calls);
                return Task.FromResult(new Product());
            }, maximumResponseBytes: 1);
        }, maximumRequestBytes: 64);
        using var http = CreateClient(host.BaseAddress.Port);
        foreach (var path in new[] { "products/x?label=q", "products/1", "products/1?label=a&label=b" })
        {
            using var result = await http.GetAsync(path);
            Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
        }
        using var wrongMethod = await http.DeleteAsync("products/42");
        Assert.Equal(HttpStatusCode.MethodNotAllowed, wrongMethod.StatusCode);
        using var wrongType = await http.PostAsync("products/1", new StringContent("plain"));
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, wrongType.StatusCode);
        using var wrongEncoding = await http.PostAsync("products/1",
            new StringContent("{}", Encoding.Unicode, "application/json"));
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, wrongEncoding.StatusCode);
        using var ambiguousType = new StringContent("{}");
        ambiguousType.Headers.Remove("Content-Type");
        ambiguousType.Headers.TryAddWithoutValidation("Content-Type", "application/json; charset=utf-8; charset=utf-16");
        using var duplicateEncoding = await http.PostAsync("products/1", ambiguousType);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, duplicateEncoding.StatusCode);
        foreach (var json in new[] { "null", "{", "[]", "{} {}" })
        {
            using var result = await http.PostAsync("products/1", new StringContent(json, Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
        }
        foreach (bool chunked in new[] { false, true })
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "products/1")
            {
                Content = new StringContent(new string(' ', 33) + "{}", Encoding.UTF8, "application/json")
            };
            request.Headers.TransferEncodingChunked = chunked;
            using var result = await http.SendAsync(request);
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, result.StatusCode);
        }
        using var overHost = new HttpRequestMessage(HttpMethod.Post, "products/1")
        {
            Content = new StringContent(new string(' ', 65) + "{}", Encoding.UTF8, "application/json")
        };
        overHost.Headers.TransferEncodingChunked = true;
        using var overHostResult = await http.SendAsync(overHost);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, overHostResult.StatusCode);
        Assert.Equal(0, calls);
        using var oversized = await http.GetAsync("products/1?label=x");
        Assert.Equal(HttpStatusCode.InternalServerError, oversized.StatusCode);
        Assert.Empty(await oversized.Content.ReadAsByteArrayAsync());
        Assert.Equal(1, calls);
    }

    [Theory]
    [InlineData("{\"Name\":\"a\",\"Name\":\"b\"}")]
    [InlineData("{\"Name\":\"a\",\"name\":\"b\"}")]
    public async Task AmbiguousJsonIsRejectedBeforeDispatch(string json)
    {
        int calls = 0;
        await using var host = await LoopbackHttpHost.StartAsync(Allowed, routes =>
            routes.MapContract(Post, (_, _, _) =>
            {
                Interlocked.Increment(ref calls);
                return Task.FromResult(new Product());
            }));
        using var http = CreateClient(host.BaseAddress.Port);
        using var result = await http.PostAsync("products/1", new StringContent(json, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
        Assert.Equal(0, calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HostLimitsApplyToOrdinaryRoutesAndChunkedRequests(bool chunked)
    {
        await using var host = await LoopbackHttpHost.StartAsync(Allowed, routes =>
            routes.MapPost("/ordinary", async (HttpContext context) =>
            {
                await context.Request.Body.CopyToAsync(Stream.Null, context.RequestAborted);
                return Results.NoContent();
            }), maximumRequestBytes: 5);

        using var http = CreateClient(host.BaseAddress.Port);
        using var exact = await http.PostAsync("ordinary", new StringContent("12345"));
        Assert.Equal(HttpStatusCode.NoContent, exact.StatusCode);
        using var request = new HttpRequestMessage(HttpMethod.Post, "ordinary")
        {
            Content = new StringContent("123456")
        };
        request.Headers.TransferEncodingChunked = chunked;
        using var result = await http.SendAsync(request);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, result.StatusCode);
    }

    [Fact]
    public async Task TextResponseBudgetIncludesEveryUtf8ByteAndEmptyResponsesStayEmpty()
    {
        var text = new HttpContract<Lookup, string>("echo", HttpMethod.Get, "/echo",
            HttpBinding.Query(nameof(Lookup.Label), "q"));
        var empty = new HttpContract<Lookup, HttpNoContent>("empty", HttpMethod.Post, "/empty");
        await using var host = await LoopbackHttpHost.StartAsync(Allowed, routes =>
        {
            routes.MapContract(text, (_, input, _) => Task.FromResult(input.Label), maximumResponseBytes: 2);
            routes.MapContract(empty, (_, _, _) => Task.FromResult(HttpNoContent.Value));
        });

        using var http = CreateClient(host.BaseAddress.Port);
        using var exact = await http.GetAsync("echo?q=λ");
        Assert.Equal(HttpStatusCode.OK, exact.StatusCode);
        Assert.Equal("text/plain", exact.Content.Headers.ContentType.MediaType);
        Assert.Equal("λ", await exact.Content.ReadAsStringAsync());
        using var over = await http.GetAsync("echo?q=λx");
        Assert.Equal(HttpStatusCode.InternalServerError, over.StatusCode);
        Assert.Empty(await over.Content.ReadAsByteArrayAsync());
        using var noContent = await http.PostAsync("empty", null);
        Assert.Equal(HttpStatusCode.NoContent, noContent.StatusCode);
        Assert.Empty(await noContent.Content.ReadAsByteArrayAsync());
        using var unexpected = await http.PostAsync("empty", new StringContent("x"));
        Assert.Equal(HttpStatusCode.BadRequest, unexpected.StatusCode);
    }

    [Fact]
    public async Task WriterValidatesMetadataAndWholeUtf8FrameBeforeSending()
    {
        HttpEventWriter completed = null;
        await using var host = await LoopbackHttpHost.StartAsync(Allowed, routes =>
            routes.MapEventStream("/events", async (_, writer, _) =>
            {
                completed = writer;
                await Assert.ThrowsAsync<ArgumentException>(() => writer.WriteAsync("", "bad\ntype"));
                await Assert.ThrowsAsync<ArgumentException>(() => writer.WriteAsync("", id: "bad\rid"));
                await Assert.ThrowsAsync<ArgumentException>(() => writer.WriteAsync("", id: "\0"));
                await Assert.ThrowsAsync<InvalidDataException>(() => writer.WriteAsync("λ"));
                await writer.WriteAsync("a");
            }, maximumEventBytes: 9));

        using var http = CreateClient(host.BaseAddress.Port);
        Assert.Equal("data: a\n\n", await http.GetStringAsync("events"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => completed.WriteAsync(""));
    }

    [Fact]
    public async Task QuietSubscriptionReturnsHeadersAndShutdownIsSharedEvenFromCancellationCallback()
    {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var callback = new TaskCompletionSource<Task>(TaskCreationOptions.RunContinuationsAsynchronously);
        LoopbackHttpHost current = null;
        await using var host = await LoopbackHttpHost.StartAsync(Allowed, routes =>
            routes.MapEventStream("/events", async (_, _, token) =>
            {
                var wait = Task.Delay(Deadline, token);
                using var subscription = token.Register(() => callback.TrySetResult(current.DisposeAsync().AsTask()));
                ready.SetResult();
                await wait;
            }));
        current = host;
        using var http = CreateClient(host.BaseAddress.Port);
        var request = http.GetAsync("events", HttpCompletionOption.ResponseHeadersRead);
        await ready.Task.WaitAsync(Deadline);
        using var response = await request.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType.MediaType);
        var stop = host.DisposeAsync().AsTask();
        Assert.Same(stop, await callback.Task.WaitAsync(Deadline));
        await stop.WaitAsync(Deadline);
    }

    [Fact]
    public async Task HostsIsolateCapacityRoutesAndShutdownDuringAnActiveSubscription()
    {
        var released = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var first = await LoopbackHttpHost.StartAsync(Allowed, routes =>
        {
            routes.MapGet("/ordinary", () => "first");
            routes.MapEventStream("/events", async (_, writer, token) =>
            {
                await writer.WriteAsync("ready");
                try { await Task.Delay(Deadline, token); }
                finally { released.TrySetResult(); }
            });
        }, maximumConcurrentRequests: 1);
        await using var second = await LoopbackHttpHost.StartAsync(Allowed, routes =>
            routes.MapGet("/ordinary", () => "second"));
        Assert.NotEqual(first.BaseAddress, second.BaseAddress);
        using var one = CreateClient(first.BaseAddress.Port);
        using var two = CreateClient(second.BaseAddress.Port);
        Assert.Equal("first", await one.GetStringAsync("ordinary"));
        using var active = await one.GetAsync("events", HttpCompletionOption.ResponseHeadersRead);
        using var busy = await one.GetAsync("ordinary");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, busy.StatusCode);
        using var missing = await two.GetAsync("events");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        await first.DisposeAsync().AsTask().WaitAsync(Deadline);
        await released.Task.WaitAsync(Deadline);
        await first.DisposeAsync();
        using var socket = new TcpClient();
        await Assert.ThrowsAsync<SocketException>(
            () => socket.ConnectAsync(IPAddress.Loopback, first.BaseAddress.Port).WaitAsync(Deadline));
        Assert.Equal("second", await two.GetStringAsync("ordinary"));
    }
}
