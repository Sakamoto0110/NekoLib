using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace NekoLib.Mcp;

/// <summary>A single MCP session over a server's redirected standard streams.</summary>
public sealed class McpStdioClient : IAsyncDisposable
{
    private readonly McpClient client;
    private readonly McpTrace? trace;
    private int disposed;

    private McpStdioClient(McpClient client, Action<McpObservation>? observe)
    {
        this.client = client;
        trace = observe == null ? null : new McpTrace(observe);
        trace?.Record("transport_open");
    }

    /// <summary>
    /// Initializes a fresh session. To reconnect, dispose the old session and
    /// supply fresh streams. An interrupted request is never replayed.
    /// </summary>
    /// <param name="serverInput">Writable standard input of the caller-owned server process.</param>
    /// <param name="serverOutput">Readable standard output reserved for MCP frames.</param>
    /// <param name="observe">Optional synchronous observer. Enables outgoing request IDs.</param>
    /// <param name="cancellationToken">Cancels the connection handshake.</param>
    public static async Task<McpStdioClient> ConnectAsync(Stream serverInput, Stream serverOutput,
        Action<McpObservation>? observe = null, CancellationToken cancellationToken = default)
    {
        if (serverInput == null) throw new ArgumentNullException(nameof(serverInput));
        if (serverOutput == null) throw new ArgumentNullException(nameof(serverOutput));
        var client = await McpClient.CreateAsync(new StreamClientTransport(serverInput, serverOutput),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return new McpStdioClient(client, observe);
    }

    /// <summary>Lists the tool names advertised by the connected server.</summary>
    public async Task<IReadOnlyList<string>> ListToolsAsync(CancellationToken cancellationToken = default)
    {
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

    /// <summary>Ends the session. The caller owns process shutdown and stream cleanup.</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        await client.DisposeAsync().ConfigureAwait(false);
        trace?.Record("transport_closed");
    }
}
