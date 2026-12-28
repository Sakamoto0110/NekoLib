using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Protocol;

namespace NekoLib.Mcp.AspNetCore;

/// <summary>Hosts one stateless Streamable HTTP endpoint at /mcp. All access is denied by default.</summary>
/// <remarks>Callbacks can run concurrently. Keep identity and request state off shared services.</remarks>
public sealed class McpHttpServer
{
    private readonly string name;
    private readonly string version;
    private readonly McpToolExecutor executor;
    private readonly Action<McpObservation>? observe;

    /// <summary>Uses a frozen executor. Sharing it across hosts also shares each tool's execution slot.</summary>
    public McpHttpServer(string name, string version, McpToolExecutor executor, Action<McpObservation>? observe = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        ArgumentNullException.ThrowIfNull(executor);
        this.name = name;
        this.version = version;
        this.executor = executor;
        this.observe = observe;
    }

    /// <summary>Validates a local bearer credential on every request. Return an authenticated principal or null.</summary>
    public Func<string, ClaimsPrincipal?>? AuthenticateBearer { get; init; }

    /// <summary>Grants access to the endpoint for this authenticated request.</summary>
    public Func<ClaimsPrincipal, bool>? AllowEndpoint { get; init; }

    /// <summary>Grants discovery and invocation by exact wire name for this authenticated request.</summary>
    public Func<ClaimsPrincipal, string, bool>? AllowTool { get; init; }

    /// <summary>Exact serialized browser origins. An absent Origin is allowed. The default rejects every supplied Origin.</summary>
    public IReadOnlyCollection<string> AllowedOrigins { get; init; } = [];

    /// <summary>Maximum size of an incoming request body in bytes. The host may enforce a smaller limit.</summary>
    public int MaxRequestBodyBytes { get; init; } = 1024 * 1024;

    /// <summary>Maximum concurrent HTTP requests at this endpoint, including calls awaiting a tool slot.</summary>
    public int MaxConcurrentRequests { get; init; } = 32;

    /// <summary>Explicit opt-in to a consumer-hosted HTTPS resource, for example https://api.example.test/mcp.</summary>
    /// <remarks>Requires direct TLS, a named bearer authentication scheme and consumer-hosted RFC 9728 metadata.</remarks>
    public Uri? HttpsResource { get; init; }

    /// <summary>The consumer's access-token validation scheme for <see cref="HttpsResource"/>.</summary>
    public string? AuthenticationScheme { get; init; }

    /// <summary>Registers the stateless SDK and binds the executor once. Call before building the consumer host.</summary>
    public void AddTo(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (services.Any(s => s.ServiceType == typeof(McpHttpEndpoint)))
            throw new InvalidOperationException("Only one NekoLib MCP endpoint is supported per host.");

        var endpoint = new McpHttpEndpoint(this, executor, observe);
        services.AddSingleton(endpoint);
        services.AddMcpServer(options =>
        {
            options.ServerInfo = new Implementation { Name = name, Version = version };
        }).WithHttpTransport(options =>
        {
            options.SessionMode = HttpServerSessionMode.Stateless;
            options.ConfigureSessionOptions = endpoint.ConfigureRequestAsync;
        });
    }

    /// <summary>Maps the protected /mcp route in the consumer's application. The application owns its lifetime.</summary>
    public IEndpointConventionBuilder Map(IEndpointRouteBuilder routes)
    {
        ArgumentNullException.ThrowIfNull(routes);
        var endpoint = routes.ServiceProvider.GetRequiredService<McpHttpEndpoint>();
        if (!ReferenceEquals(endpoint.Server, this))
            throw new InvalidOperationException("Map the same MCP server that was registered with AddTo.");
        return endpoint.Map(routes);
    }

    /// <summary>Starts an isolated Kestrel host on an ephemeral IPv4 loopback port. Dispose the returned host to stop it.</summary>
    public async Task<McpHttpHost> StartAsync(CancellationToken cancellationToken = default)
    {
        if (HttpsResource != null)
            throw new InvalidOperationException("Use a consumer-owned TLS host for an HTTPS resource.");
        cancellationToken.ThrowIfCancellationRequested();
        // Ignore ambient URL, Kestrel and logging configuration. Do not take over process signals.
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseKestrelCore().UseSockets()
            .ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        builder.Services.AddRouting();
        builder.Services.AddSingleton<IHostLifetime, EmbeddedLifetime>();
        AddTo(builder.Services);
        var app = builder.Build();
        try
        {
            Map(app);
            await app.StartAsync(cancellationToken).ConfigureAwait(false);
            return new McpHttpHost(app, new Uri(new Uri(app.Urls.Single()), "/mcp"));
        }
        catch
        {
            await app.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private sealed class EmbeddedLifetime : IHostLifetime
    {
        public Task WaitForStartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}

/// <summary>An embedded server lifetime. Disposing it does not dispose the executor or consumer services.</summary>
public sealed class McpHttpHost : IAsyncDisposable
{
    private readonly Lazy<Task> shutdown;

    internal McpHttpHost(WebApplication app, Uri endpoint)
    {
        Endpoint = endpoint;
        shutdown = new Lazy<Task>(() => StopAsync(app));
    }

    /// <summary>Gets the bound /mcp URL after successful startup.</summary>
    public Uri Endpoint { get; }

    /// <summary>Stops accepting requests and signals cancellation to the active handlers.</summary>
    public ValueTask DisposeAsync() => new(shutdown.Value);

    private static async Task StopAsync(WebApplication app)
    {
        // Publish the lazy completion before stopping can invoke user callbacks.
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        try
        {
            await app.StopAsync().ConfigureAwait(false);
        }
        finally
        {
            await app.DisposeAsync().ConfigureAwait(false);
        }
    }
}
