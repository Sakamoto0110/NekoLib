using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace NekoLib.Mcp;

// The transport adapter owns connection setup. Both clients use the same wire contract.
internal sealed class McpClientSession : IAsyncDisposable
{
    private readonly McpClient client;
    private readonly McpTrace? trace;
    private readonly IAsyncDisposable? transport;
    private readonly TaskCompletionSource<Task> shutdown = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Task closed;
    private int disposed;

    internal McpClientSession(McpClient client, Action<McpObservation>? observe, IAsyncDisposable? transport = null)
    {
        this.client = client;
        trace = observe == null ? null : new McpTrace(observe);
        this.transport = transport;
        closed = shutdown.Task.Unwrap();
        trace?.Record("transport_open");
    }

    /// <summary>Lists the tool names advertised by the connected server.</summary>
    public async Task<IReadOnlyList<string>> ListToolsAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        var tools = await client.ListToolsAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        return tools.Select(tool => tool.Name).ToArray();
    }

    /// <summary>
    /// Invokes a tool once and decodes its structured reply. Cancellation is
    /// forwarded to the peer. A lost reply leaves the remote outcome unknown.
    /// </summary>
    /// <exception cref="McpException">The tool returned an error or no structured reply.</exception>
    public async Task<TReply> CallAsync<TRequest, TReply>(McpTool<TRequest, TReply> tool,
        TRequest request, CancellationToken cancellationToken = default)
        where TRequest : class where TReply : class
    {
        ThrowIfDisposed();
        if (tool == null) throw new ArgumentNullException(nameof(tool));
        if (request == null) throw new ArgumentNullException(nameof(request));
        var id = trace == null ? (Guid?)null : Guid.NewGuid();
        var started = trace?.Record("request_sent", id);
        try
        {
            var result = await client.CallToolAsync(tool.Name,
                new Dictionary<string, object?> { ["request"] = request },
                options: id.HasValue ? new RequestOptions
                {
                    Meta = new JsonObject { [McpTrace.Key] = id.Value.ToString("N") }
                } : null, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (result.IsError == true)
                throw new McpException("The remote tool reported an error.");
            var reply = result.StructuredContent?.Deserialize<TReply>(McpJsonUtilities.DefaultOptions)
                ?? throw new McpException("Missing structured tool reply.");
            trace?.Record("reply_received", id, started);
            return reply;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            trace?.Record("caller_cancelled", id, started);
            throw;
        }
        catch (Exception error) when (error is ClientTransportClosedException or IOException)
        {
            trace?.Record("transport_lost_unknown_cause", id, started);
            throw;
        }
        catch
        {
            trace?.Record("request_failed", id, started);
            throw;
        }
    }

    /// <summary>Ends the protocol session.</summary>
    public ValueTask DisposeAsync()
    {
        // An inline close observer may call DisposeAsync again, even when the
        // transport completes synchronously. Publish one shared task up front.
        if (Interlocked.Exchange(ref disposed, 1) == 0)
            shutdown.SetResult(CloseAsync());
        return new ValueTask(closed);
    }

    private void ThrowIfDisposed()
    {
        if (Volatile.Read(ref disposed) != 0)
            throw new ObjectDisposedException(nameof(McpClientSession));
    }

    private async Task CloseAsync()
    {
        try
        {
            await client.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            if (transport != null) await transport.DisposeAsync().ConfigureAwait(false);
        }
        trace?.Record("transport_closed");
    }
}
