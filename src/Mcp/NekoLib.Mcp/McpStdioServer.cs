using System.Reflection;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace NekoLib.Mcp;

/// <summary>Hosts typed tools on the current process's standard streams.</summary>
public sealed class McpStdioServer
{
    private readonly McpServerOptions options;
    private readonly McpTrace? trace;
    private McpToolRegistry? registry;
    private McpToolExecutor? executor;
    private bool started;

    /// <summary>Creates a single-use server. Reserve stdout for the protocol.</summary>
    /// <param name="name">Server name for initialization.</param>
    /// <param name="version">Server version for initialization.</param>
    /// <param name="observe">Optional synchronous timing observer.</param>
    public McpStdioServer(string name, string version, Action<McpObservation>? observe = null)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("A server name is required.", nameof(name));
        if (string.IsNullOrWhiteSpace(version)) throw new ArgumentException("A version is required.", nameof(version));
        trace = observe == null ? null : new McpTrace(observe);
        options = new McpServerOptions
        {
            ServerInfo = new Implementation { Name = name, Version = version },
            ToolCollection = []
        };
    }

    /// <summary>Registers a tool before startup. Calls to the same tool execute serially.</summary>
    /// <param name="tool">Contract shared with the client.</param>
    /// <param name="handler">Handler that observes caller cancellation and the execution deadline.</param>
    /// <param name="timeout">Positive cooperative execution budget, excluding queue time.</param>
    /// <param name="description">Optional public description for discovery.</param>
    /// <returns>This server for chaining.</returns>
    public McpStdioServer AddTool<TRequest, TReply>(McpTool<TRequest, TReply> tool,
        Func<TRequest, CancellationToken, Task<TReply>> handler, TimeSpan timeout, string? description = null)
        where TRequest : class where TReply : class
    {
        Registration().AddTool(tool, handler, timeout, description);
        return this;
    }

    /// <summary>Queues an assembly for marked tool discovery before the server starts.</summary>
    public McpStdioServer RegisterToolsFromAssembly(Assembly assembly)
    {
        Registration().RegisterToolsFromAssembly(assembly);
        return this;
    }

    /// <summary>Queues the marker type's assembly for marked tool discovery.</summary>
    public McpStdioServer RegisterToolsFromAssembly<TMarker>() =>
        RegisterToolsFromAssembly(typeof(TMarker).Assembly);

    /// <summary>Includes catalogs, overrides metadata and supplies consumer-owned targets.</summary>
    public McpStdioServer ConfigureTools(Action<McpToolConfigurator> configure)
    {
        Registration().ConfigureTools(configure);
        return this;
    }

    /// <summary>
    /// Shares a built executor and its per-tool concurrency limits. Choose this once,
    /// before startup, as an alternative to registrations on this server.
    /// </summary>
    public McpStdioServer UseExecutor(McpToolExecutor executor)
    {
        EnsureConfigurable();
        if (registry != null || this.executor != null)
            throw new InvalidOperationException("Choose one executor or configure tools on this server.");
        this.executor = executor ?? throw new ArgumentNullException(nameof(executor));
        return this;
    }

    private McpToolRegistry Registration()
    {
        EnsureConfigurable();
        if (executor != null)
            throw new InvalidOperationException("Cannot configure tools alongside a supplied executor.");
        return registry ??= new McpToolRegistry();
    }

    private void EnsureConfigurable()
    {
        if (started) throw new InvalidOperationException("Configure tools before starting the server.");
    }

    /// <summary>Serves until EOF or cancellation. Configure and start from one thread.</summary>
    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        if (started) throw new InvalidOperationException("This server has already started.");
        var active = executor ?? Registration().Build();
        foreach (var tool in active.BindTools(trace))
            options.ToolCollection!.Add(tool);
        started = true;
        await using var server = McpServer.Create(new StdioServerTransport(options), options);
        trace?.Record("transport_open");
        try
        {
            await server.RunAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            trace?.Record("transport_closed");
        }
    }
}
