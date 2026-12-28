using System.Net;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Client;
using NekoLib.Mcp;
using NekoLib.Mcp.AspNetCore;

internal static partial class Program
{
    private static async Task<HttpStatusCode> StatusAsync(Uri url, string? token, CancellationToken bound,
        string? origin = null, string? host = null, int padding = 0)
    {
        using var http = CreateHttp(token);
        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""" +
                new string(' ', padding), Encoding.UTF8, "application/json")
        };
        request.Headers.TryAddWithoutValidation("Accept", "application/json, text/event-stream");
        request.Headers.Add("MCP-Protocol-Version", "2025-11-25");
        if (origin != null) request.Headers.TryAddWithoutValidation("Origin", origin);
        if (host != null) request.Headers.Host = host;
        using var response = await http.SendAsync(request, bound);
        Check(response.Headers.CacheControl?.NoStore == true && response.Headers.CacheControl.Private, "Private response");
        return response.StatusCode;
    }

    private static async Task BoundaryAsync(Uri url, McpToolExecutor executor, CancellationToken bound)
    {
        await ExpectAsync<ArgumentException>(() => new McpHttpServer("Invalid", "1", executor)
        {
            AllowedOrigins = ["*"]
        }.StartAsync(bound));
        await ExpectAsync<ArgumentOutOfRangeException>(() => new McpHttpServer("Invalid", "1", executor)
        {
            MaxConcurrentRequests = 0
        }.StartAsync(bound));
        Check(await StatusAsync(url, null, bound) == HttpStatusCode.Unauthorized &&
            await StatusAsync(url, "invalid", bound) == HttpStatusCode.Unauthorized, "Missing or invalid credential");
        Check(await StatusAsync(url, "blocked", bound) == HttpStatusCode.Forbidden, "Endpoint policy");
        Check(await StatusAsync(url, "reader", bound, "https://allowed.example.invalid") == HttpStatusCode.Forbidden &&
            await StatusAsync(url, "reader", bound, "null") == HttpStatusCode.Forbidden &&
            await StatusAsync(url, "reader", bound, "https://allowed.example") == HttpStatusCode.OK, "Exact origins");
        Check(await StatusAsync(url, "reader", bound, host: $"unknown.invalid:{url.Port}") == HttpStatusCode.Forbidden,
            "Host allowlist");
        Check(await StatusAsync(url, "reader", bound, padding: 5000) == HttpStatusCode.RequestEntityTooLarge, "Body limit");
        using var http = CreateHttp("reader");
        foreach (var rejected in new[] { "http://remote.invalid/mcp", "http://127.0.0.1/mcp?secret=x",
                     "https://user@example.invalid/mcp", "https://example.invalid/mcp#fragment" })
            await ExpectAsync<ArgumentException>(() => McpHttpClient.ConnectAsync(new Uri(rejected), http, cancellationToken: bound));

        await using var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = url, TransportMode = HttpTransportMode.StreamableHttp, EnableStandaloneGetStream = false
        }, http);
        await using var sdk = await McpClient.CreateAsync(transport, cancellationToken: bound);
        var discovered = (await sdk.ListToolsAsync(cancellationToken: bound)).Single();
        Check(discovered.Name == "echo" && discovered.Description == "Increment a synthetic value." &&
            discovered.JsonSchema.GetProperty("properties").TryGetProperty("request", out _),
            "Configured name, attributed description and request schema");

        await using var closed = await new McpHttpServer("Closed", "1", executor).StartAsync(bound);
        Check(await StatusAsync(closed.Endpoint, "reader", bound) == HttpStatusCode.Unauthorized, "Closed by default");
        await using var noGrant = await new McpHttpServer("No grant", "1", executor)
        {
            AuthenticateBearer = Authenticate
        }.StartAsync(bound);
        Check(await StatusAsync(noGrant.Endpoint, "reader", bound) == HttpStatusCode.Forbidden, "No endpoint grant");
        await using var noTools = await new McpHttpServer("No tools", "1", executor)
        {
            AuthenticateBearer = Authenticate, AllowEndpoint = _ => true
        }.StartAsync(bound);
        await using var client = await McpHttpClient.ConnectAsync(noTools.Endpoint, http, cancellationToken: bound);
        Check((await client.ListToolsAsync(bound)).Count == 0, "No default tool grant");
        await ExpectAsync<McpException>(() => client.CallAsync(Restricted, new Input(), bound));
        Console.WriteLine("PASS loopback, Host, Origin, limits and default denial");
    }

    private static async Task RejectUnsafeMappingAsync(McpHttpServer server, bool replaceGuard)
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseKestrelCore().UseSockets().ConfigureKestrel(o => o.Listen(IPAddress.Loopback, 0));
        builder.Services.AddRouting();
        server.AddTo(builder.Services);
        if (replaceGuard)
            builder.Services.PostConfigure<HttpServerTransportOptions>(options => options.ConfigureSessionOptions = null);
        await using var app = builder.Build();
        try { server.Map(app); }
        catch (InvalidOperationException) { return; }
        throw new InvalidOperationException("Unexpectedly mapped a misconfigured endpoint.");
    }

    private static async Task CompositionAsync(McpToolExecutor executor, CancellationToken bound)
    {
        await RejectUnsafeMappingAsync(Local(executor, new TraceLog()), replaceGuard: true);
        await RejectUnsafeMappingAsync(new McpHttpServer("Missing scheme", "1", executor)
        {
            HttpsResource = new Uri("https://127.0.0.1/mcp"), AuthenticationScheme = "Missing"
        }, replaceGuard: false);

        var server = Local(executor, new TraceLog());
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseKestrelCore().UseSockets().ConfigureKestrel(o => o.Listen(IPAddress.Loopback, 0));
        builder.Services.AddRouting();
        server.AddTo(builder.Services);
        await using var app = builder.Build();
        app.MapGet("/health", () => "alive");
        server.Map(app);
        await app.StartAsync(bound);
        try
        {
            using var http = CreateHttp(null);
            var root = new Uri(app.Urls.Single());
            Check(await http.GetStringAsync(new Uri(root, "/health"), bound) == "alive", "Ordinary route");
            Check(await StatusAsync(new Uri(root, "/mcp"), null, bound) == HttpStatusCode.Unauthorized, "Protected route");
            await ClientAsync(new Uri(root, "/mcp"), bound);
        }
        finally
        {
            await app.StopAsync(bound);
        }
        Console.WriteLine("PASS application-owned host with independent route");
    }
}
