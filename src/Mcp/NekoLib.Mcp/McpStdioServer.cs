using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace NekoLib.Mcp;

/// <summary>Hosts typed tools on the current process's standard streams.</summary>
public sealed partial class McpStdioServer
{
    private readonly McpServerOptions options;
    private readonly McpTrace? trace;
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
        EnsureConfigurable();
        if (tool == null) throw new ArgumentNullException(nameof(tool));
        if (handler == null) throw new ArgumentNullException(nameof(handler));
        if (!IsValidTimeout(timeout))
            throw new ArgumentOutOfRangeException(nameof(timeout));

        var tools = options.ToolCollection!;
        if (tools.Any(item => item.ProtocolTool.Name == tool.Name))
            throw new InvalidOperationException($"Duplicate MCP tool name '{tool.Name}'.");

        tools.Add(CreateTool(tool, handler, timeout, description));
        return this;
    }

    private void EnsureConfigurable()
    {
        if (started) throw new InvalidOperationException("Configure tools before starting the server.");
    }

    private static bool IsValidTimeout(TimeSpan timeout) =>
        timeout.TotalMilliseconds >= 1 && timeout.TotalMilliseconds <= int.MaxValue;

    private McpServerTool CreateTool<TRequest, TReply>(McpTool<TRequest, TReply> tool,
        Func<TRequest, CancellationToken, Task<TReply>> handler, TimeSpan timeout, string? description)
        where TRequest : class where TReply : class
    {
        var lane = new SemaphoreSlim(1, 1);
        async Task<TReply> InvokeAsync(TRequest request, RequestContext<CallToolRequestParams> context,
            CancellationToken cancellation)
        {
            var id = trace == null ? null : McpTrace.ReadId(context.Params?.Meta);
            var queued = trace?.Record("queued", id);
            try
            {
                await lane.WaitAsync(cancellation).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                trace?.Record("queue_cancelled", id, queued);
                throw;
            }

            try
            {
                var start = trace?.Record("execution_started", id, queued);
                using var execution = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                execution.CancelAfter(timeout);
                try
                {
                    execution.Token.ThrowIfCancellationRequested();
                    var reply = await handler(request, execution.Token).ConfigureAwait(false);
                    execution.Token.ThrowIfCancellationRequested();
                    trace?.Record("execution_completed", id, start);
                    return reply;
                }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
                {
                    trace?.Record("execution_cancelled", id, start);
                    throw;
                }
                catch (OperationCanceledException) when (execution.IsCancellationRequested)
                {
                    trace?.Record("tool_timeout", id, start);
                    throw new McpException("Tool execution deadline exceeded.");
                }
                catch
                {
                    trace?.Record("execution_failed", id, start);
                    throw;
                }
            }
            finally
            {
                lane.Release();
            }
        }

        return McpServerTool.Create(InvokeAsync, new McpServerToolCreateOptions
        {
            Name = tool.Name,
            Description = description,
            UseStructuredContent = true
        });
    }

    /// <summary>Serves until EOF or cancellation. Configure and start from one thread.</summary>
    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        if (started) throw new InvalidOperationException("This server has already started.");
        var discovered = BuildDiscoveredTools();
        foreach (var tool in discovered)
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
