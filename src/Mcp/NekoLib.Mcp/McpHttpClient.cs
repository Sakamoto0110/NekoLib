using System.Net;
using System.Net.Http;
using ModelContextProtocol;
using ModelContextProtocol.Client;

namespace NekoLib.Mcp;

/// <summary>A typed Streamable HTTP client for a running MCP server.</summary>
public sealed class McpHttpClient : IAsyncDisposable
{
    private readonly McpClientSession session;
    private readonly HttpClientTransport transport;

    private McpHttpClient(McpClient client, HttpClientTransport transport, Action<McpObservation>? observe)
    {
        this.transport = transport;
        session = new McpClientSession(client, observe);
    }

    /// <summary>Connects without legacy SSE fallback, a standalone GET stream or automatic stream resumption.</summary>
    /// <param name="endpoint">Absolute HTTPS URL, or HTTP on a literal loopback address. No credentials, query or fragment.</param>
    /// <param name="httpClient">Caller-owned client dedicated to this identity. Disable redirects and retries.
    /// Supply credentials on each request and disable proxies for local connections.</param>
    /// <param name="observe">Optional synchronous observer. Enables outgoing request IDs.</param>
    /// <param name="cancellationToken">Cancels protocol discovery.</param>
    public static async Task<McpHttpClient> ConnectAsync(Uri endpoint, HttpClient httpClient,
        Action<McpObservation>? observe = null, CancellationToken cancellationToken = default)
    {
        if (endpoint == null) throw new ArgumentNullException(nameof(endpoint));
        if (httpClient == null) throw new ArgumentNullException(nameof(httpClient));
        if (!endpoint.IsAbsoluteUri || endpoint.UserInfo.Length != 0 || endpoint.Query.Length != 0 ||
            endpoint.Fragment.Length != 0 || (endpoint.Scheme != Uri.UriSchemeHttps &&
            !(endpoint.Scheme == Uri.UriSchemeHttp && IPAddress.TryParse(endpoint.DnsSafeHost, out var address)
                && IPAddress.IsLoopback(address))))
            throw new ArgumentException("Use HTTPS or a literal HTTP loopback address without credentials, query or fragment.", nameof(endpoint));

        var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = endpoint,
            TransportMode = HttpTransportMode.StreamableHttp,
            EnableStandaloneGetStream = false,
            MaxReconnectionAttempts = 0
        }, httpClient, ownsHttpClient: false);
        try
        {
            var client = await McpClient.CreateAsync(transport, cancellationToken: cancellationToken).ConfigureAwait(false);
            return new McpHttpClient(client, transport, observe);
        }
        catch
        {
            await transport.DisposeAsync().ConfigureAwait(false);
            throw;
        }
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

    /// <summary>Ends the protocol session and leaves the supplied HTTP client open.</summary>
    public async ValueTask DisposeAsync()
    {
        try
        {
            await session.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            await transport.DisposeAsync().ConfigureAwait(false);
        }
    }
}
