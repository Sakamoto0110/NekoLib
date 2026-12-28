using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace NekoLib.Mcp;

/// <summary>A single MCP session over a server's redirected standard streams.</summary>
public sealed class McpStdioClient : IAsyncDisposable
{
    private readonly McpClientSession session;

    private McpStdioClient(McpClient client, Action<McpObservation>? observe) =>
        session = new McpClientSession(client, observe);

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
    public Task<IReadOnlyList<string>> ListToolsAsync(CancellationToken cancellationToken = default) =>
        session.ListToolsAsync(cancellationToken);

    /// <summary>
    /// Invokes a tool once and decodes its structured reply. Cancellation is
    /// forwarded to the peer. A lost reply leaves the remote outcome unknown.
    /// </summary>
    /// <exception cref="McpException">The tool returned an error or no structured reply.</exception>
    public Task<TReply> CallAsync<TRequest, TReply>(McpTool<TRequest, TReply> tool,
        TRequest request, CancellationToken cancellationToken = default)
        where TRequest : class where TReply : class =>
        session.CallAsync(tool, request, cancellationToken);

    /// <summary>Ends the session. The caller owns process shutdown and stream cleanup.</summary>
    public ValueTask DisposeAsync() => session.DisposeAsync();
}
