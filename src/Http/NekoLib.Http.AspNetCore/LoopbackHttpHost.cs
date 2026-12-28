using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

namespace NekoLib.Http.AspNetCore;

/// <summary>
/// Optional single-instance Kestrel host with a private ephemeral IPv4 loopback
/// listener. All routes pass through a required consumer authorization callback.
/// </summary>
public sealed class LoopbackHttpHost : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly SemaphoreSlim _slots;
    private readonly object _gate = new();
    private Task? _shutdown;

    private LoopbackHttpHost(WebApplication app, SemaphoreSlim slots)
    {
        _app = app;
        _slots = slots;
        BaseAddress = new Uri(app.Urls.Single());
        if (BaseAddress.Host != IPAddress.Loopback.ToString() || BaseAddress.Port == 0)
            throw new InvalidOperationException("Unexpected listener address.");
    }

    /// <summary>Gets the address assigned by Kestrel after successful startup.</summary>
    public Uri BaseAddress { get; }

    /// <summary>
    /// Starts a fresh loopback HTTP/1.1 host. All routes share the instance's
    /// request size and concurrency limits. The token controls startup only.
    /// Always await disposal, including on application shutdown.
    /// </summary>
    public static async Task<LoopbackHttpHost> StartAsync(
        Func<HttpContext, CancellationToken, ValueTask<bool>> authorize,
        Action<IEndpointRouteBuilder> map,
        int maximumRequestBytes = 1024 * 1024,
        int maximumConcurrentRequests = 16,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(authorize);
        ArgumentNullException.ThrowIfNull(map);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumRequestBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumConcurrentRequests);
        cancellationToken.ThrowIfCancellationRequested();

        // Avoid ambient appsettings, port overrides and Kestrel endpoint configuration.
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.Logging.ClearProviders();
        builder.Services.AddRouting();
        builder.WebHost.UseKestrelCore().ConfigureKestrel(server =>
        {
            server.AddServerHeader = false;
            server.Limits.MaxRequestBodySize = maximumRequestBytes;
            server.Limits.MaxConcurrentConnections = 2L * maximumConcurrentRequests + 8;
            server.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(10);
            server.Limits.KeepAliveTimeout = TimeSpan.FromSeconds(30);
            server.Listen(IPAddress.Loopback, 0, endpoint =>
                endpoint.Protocols = Microsoft.AspNetCore.Server.Kestrel.Core.HttpProtocols.Http1);
        });

        var app = builder.Build();
        var slots = new SemaphoreSlim(maximumConcurrentRequests, maximumConcurrentRequests);
        try
        {
            app.Use(async (context, next) =>
            {
                var host = context.Request.Host;
                if (!IPAddress.Loopback.Equals(context.Connection.RemoteIpAddress) ||
                    host.Host != IPAddress.Loopback.ToString() || host.Port != context.Connection.LocalPort)
                {
                    context.Response.StatusCode = StatusCodes.Status400BadRequest;
                    return;
                }
                if (!slots.Wait(0))
                {
                    context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                    return;
                }

                var aborted = context.RequestAborted;
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(
                    aborted, app.Lifetime.ApplicationStopping);
                context.RequestAborted = linked.Token;
                try
                {
                    if (!await authorize(context, linked.Token).ConfigureAwait(false))
                    {
                        context.Response.StatusCode = StatusCodes.Status403Forbidden;
                        return;
                    }

                    linked.Token.ThrowIfCancellationRequested();
                    if (context.Request.ContentLength > maximumRequestBytes)
                    {
                        context.Response.Headers.Connection = "close";
                        context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
                        return;
                    }

                    await next(context).ConfigureAwait(false);
                }
                catch (BadHttpRequestException error) when (!context.Response.HasStarted)
                {
                    // A rejected body cannot be drained safely for connection reuse.
                    context.Response.Headers.Connection = "close";
                    context.Response.StatusCode = error.StatusCode;
                }
                catch (OperationCanceledException) when (linked.IsCancellationRequested)
                {
                    context.Abort();
                }
                finally
                {
                    context.RequestAborted = aborted;
                    slots.Release();
                }
            });

            map(app);
            await app.StartAsync(cancellationToken).ConfigureAwait(false);
            return new LoopbackHttpHost(app, slots);
        }
        catch
        {
            try { await app.DisposeAsync().ConfigureAwait(false); }
            finally { slots.Dispose(); }
            throw;
        }
    }

    /// <summary>
    /// Signals all handlers, stops accepting requests and disposes the application.
    /// Repeated callers observe the same completion or failure.
    /// </summary>
    public ValueTask DisposeAsync()
    {
        lock (_gate)
            return new ValueTask(_shutdown ??= ShutdownAsync());
    }

    private async Task ShutdownAsync()
    {
        // Publish the shared task under the gate before StopAsync can synchronously
        // invoke a request callback that calls DisposeAsync again.
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            await _app.StopAsync(deadline.Token).ConfigureAwait(false);
            deadline.Token.ThrowIfCancellationRequested();
        }
        finally
        {
            try { await _app.DisposeAsync().ConfigureAwait(false); }
            finally { _slots.Dispose(); }
        }
    }
}
