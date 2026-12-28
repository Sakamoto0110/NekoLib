using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Server;

namespace NekoLib.Mcp.AspNetCore;

internal sealed class McpHttpEndpoint
{
    private readonly HashSet<string> origins = new(StringComparer.Ordinal);
    private readonly McpTrace? trace;
    private readonly IReadOnlyList<McpServerTool> tools;
    private readonly object admission = new();
    private readonly string challenge = "Bearer";
    private int mapped;
    private int active;

    internal McpHttpServer Server { get; }

    internal McpHttpEndpoint(McpHttpServer server, McpToolExecutor executor, Action<McpObservation>? observe)
    {
        Server = server;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(server.MaxRequestBodyBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(server.MaxConcurrentRequests);
        ArgumentNullException.ThrowIfNull(server.AllowedOrigins);
        foreach (var origin in server.AllowedOrigins)
        {
            if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
                uri.UserInfo.Length != 0 || uri.GetLeftPart(UriPartial.Authority) != origin)
                throw new ArgumentException("Expected an exact HTTP or HTTPS origin.", nameof(server.AllowedOrigins));
            origins.Add(origin);
        }

        if (server.HttpsResource is { } resource)
        {
            if (!resource.IsAbsoluteUri || resource.Scheme != Uri.UriSchemeHttps || resource.UserInfo.Length != 0 ||
                resource.AbsolutePath != "/mcp" || resource.Query.Length != 0 || resource.Fragment.Length != 0 ||
                string.IsNullOrWhiteSpace(server.AuthenticationScheme) || server.AuthenticateBearer != null)
                throw new ArgumentException("Use a canonical HTTPS /mcp resource and a named bearer scheme only.");
            var metadata = new Uri(resource, "/.well-known/oauth-protected-resource/mcp");
            challenge = $"Bearer resource_metadata=\"{metadata.AbsoluteUri}\"";
        }
        else if (server.AuthenticationScheme != null)
        {
            throw new ArgumentException("A remote authentication scheme requires an explicit HTTPS resource.");
        }

        trace = observe == null ? null : new McpTrace(observe);
        tools = executor.BindTools(trace);
    }

    internal IEndpointConventionBuilder Map(IEndpointRouteBuilder routes)
    {
        var transport = routes.ServiceProvider.GetRequiredService<IOptions<HttpServerTransportOptions>>().Value;
        if (transport.SessionMode != HttpServerSessionMode.Stateless ||
            transport.ConfigureSessionOptions != ConfigureRequestAsync)
            throw new InvalidOperationException("The protected MCP endpoint requires its own stateless HTTP configuration.");
        if (Server.AuthenticationScheme is { } scheme &&
            !routes.ServiceProvider.GetRequiredService<IOptions<AuthenticationOptions>>().Value.SchemeMap.ContainsKey(scheme))
            throw new InvalidOperationException("Register the named bearer scheme before mapping the MCP endpoint.");
        if (Interlocked.Exchange(ref mapped, 1) != 0)
            throw new InvalidOperationException("The MCP endpoint is already mapped.");
        var lifetime = routes.ServiceProvider.GetRequiredService<IHostApplicationLifetime>();
        var group = routes.MapMcp("/mcp");
        group.Add(endpoint =>
        {
            var next = endpoint.RequestDelegate ?? throw new InvalidOperationException("Missing MCP request handler.");
            endpoint.RequestDelegate = context => HandleAsync(context, next, lifetime.ApplicationStopping);
        });
        lifetime.ApplicationStarted.Register(() => trace?.Record("transport_open"));
        lifetime.ApplicationStopped.Register(() => trace?.Record("transport_closed"));
        return group;
    }

    // Stateless SDK 2.4.1 creates fresh options for every POST. Supply only permitted
    // wrappers to its dispatcher, including for direct calls that never listed tools.
    internal Task ConfigureRequestAsync(HttpContext context, McpServerOptions options, CancellationToken cancellation)
    {
        if (!context.Items.TryGetValue(admission, out var approved) || !ReferenceEquals(approved, context.User))
            throw new InvalidOperationException("Use the protected MCP route.");
        options.ToolCollection = [];
        foreach (var tool in tools)
        {
            cancellation.ThrowIfCancellationRequested();
            if (Server.AllowTool?.Invoke(context.User, tool.ProtocolTool.Name) == true)
                options.ToolCollection.Add(tool);
        }
        return Task.CompletedTask;
    }

    private async Task HandleAsync(HttpContext context, RequestDelegate next, CancellationToken stopping)
    {
        var request = context.Request;
        var response = context.Response;
        // The SDK sets streaming headers after admission. Keep personalized responses out of caches.
        response.OnStarting(static state =>
        {
            ((HttpResponse)state).Headers.CacheControl = "private, no-store";
            return Task.CompletedTask;
        }, response);
        var origin = request.Headers.Origin;
        if (!AcceptAddress(context) || (origin.Count != 0 && (origin.Count != 1 || !origins.Contains(origin[0]!))))
        {
            response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
        if (!ApplyBodyLimit(context))
        {
            response.StatusCode = StatusCodes.Status413PayloadTooLarge;
            return;
        }
        if (Interlocked.Increment(ref active) > Server.MaxConcurrentRequests)
        {
            Interlocked.Decrement(ref active);
            response.StatusCode = StatusCodes.Status429TooManyRequests;
            return;
        }

        var previousUser = context.User;
        var aborted = context.RequestAborted;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(aborted, stopping);
        try
        {
            context.RequestAborted = linked.Token;
            var user = await AuthenticateAsync(context).ConfigureAwait(false);
            if (user?.Identity?.IsAuthenticated != true)
            {
                response.Headers.WWWAuthenticate = challenge;
                response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }
            linked.Token.ThrowIfCancellationRequested();
            if (Server.AllowEndpoint?.Invoke(user) != true)
            {
                response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
            context.User = user;
            context.Items[admission] = user;
            await next(context).ConfigureAwait(false);
        }
        finally
        {
            context.Items.Remove(admission);
            context.User = previousUser;
            context.RequestAborted = aborted;
            Interlocked.Decrement(ref active);
        }
    }

    private async ValueTask<ClaimsPrincipal?> AuthenticateAsync(HttpContext context)
    {
        var headers = context.Request.Headers.Authorization;
        if (headers.Count != 1 || !AuthenticationHeaderValue.TryParse(headers[0], out var header) ||
            !header.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(header.Parameter))
            return null;

        if (Server.AuthenticationScheme is not { } scheme)
            return Server.AuthenticateBearer?.Invoke(header.Parameter);

        var result = await context.AuthenticateAsync(scheme).ConfigureAwait(false);
        return result.Succeeded ? result.Principal : null;
    }

    private bool AcceptAddress(HttpContext context)
    {
        var request = context.Request;
        var host = request.Host;
        if (!host.HasValue || request.QueryString.HasValue || request.PathBase.HasValue ||
            !string.Equals(request.Path.Value, "/mcp", StringComparison.Ordinal))
            return false;
        if (Server.HttpsResource is { } resource)
            return request.IsHttps && context.Features.Get<ITlsConnectionFeature>() != null &&
                string.Equals(host.Host, resource.Host, StringComparison.OrdinalIgnoreCase) &&
                (host.Port ?? 443) == resource.Port;

        var connection = context.Connection;
        return connection.LocalIpAddress is { } local && IPAddress.IsLoopback(local) &&
            connection.RemoteIpAddress is { } peer && IPAddress.IsLoopback(peer) &&
            (host.Port ?? (request.IsHttps ? 443 : 80)) == connection.LocalPort &&
            (host.Host is "127.0.0.1" or "[::1]" || host.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase));
    }

    private bool ApplyBodyLimit(HttpContext context)
    {
        if (context.Request.ContentLength > Server.MaxRequestBodyBytes)
            return false;
        var limit = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (limit is { IsReadOnly: false })
        {
            limit.MaxRequestBodySize = Math.Min(limit.MaxRequestBodySize ?? long.MaxValue, Server.MaxRequestBodyBytes);
            return true;
        }
        // Unknown-length uploads require a server-enforced limit even on a custom host.
        return context.Request.ContentLength != null || limit?.MaxRequestBodySize <= Server.MaxRequestBodyBytes;
    }
}
