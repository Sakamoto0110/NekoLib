using System.Net;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NekoLib.Mcp;
using NekoLib.Mcp.AspNetCore;

internal static partial class Program
{
    // No authorization server, real token, persistent key or trust-store change.
    private sealed class SyntheticScheme(IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger, UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var principal = Request.Headers.Authorization.ToString() switch
            {
                "Bearer reader" => Authenticate("reader"),
                "Bearer blocked" => Authenticate("blocked"),
                _ => null
            };
            return Task.FromResult(principal == null ? AuthenticateResult.Fail("Invalid synthetic identity.") :
                AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
        }
    }

    private static async Task HttpsAsync(McpToolExecutor executor, CancellationToken bound)
    {
        var server = new McpHttpServer("Synthetic TLS", "1", executor)
        {
            HttpsResource = new Uri("https://127.0.0.1/mcp"),
            AuthenticationScheme = "Synthetic",
            AllowEndpoint = user => user.Identity?.Name == "reader",
            AllowTool = (_, name) => name == Echo.Name
        };
        await ExpectAsync<InvalidOperationException>(() => server.StartAsync(bound));

        // Use a predictable TLS test certificate across Windows runtimes.
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var csr = new CertificateRequest("CN=127.0.0.1", key, HashAlgorithmName.SHA256);
        var san = new SubjectAlternativeNameBuilder();
        san.AddIpAddress(IPAddress.Loopback);
        csr.CertificateExtensions.Add(san.Build());
        using var generated = csr.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(10));

        // Schannel needs a key handle from the platform's PKCS#12 loader. Dispose it after this host.
        using var cert = X509CertificateLoader.LoadPkcs12(generated.Export(X509ContentType.Pkcs12), null);
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseKestrel().ConfigureKestrel(options =>
        {
            options.Listen(IPAddress.Loopback, 0, listen => listen.UseHttps(cert));
            options.Listen(IPAddress.Loopback, 0);
        });
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddWebEncoders();
        builder.Services.AddRouting();
        builder.Services.AddAuthenticationCore();
        new AuthenticationBuilder(builder.Services)
            .AddScheme<AuthenticationSchemeOptions, SyntheticScheme>("Synthetic", _ => { });
        server.AddTo(builder.Services);
        await using var app = builder.Build();
        app.MapGet("/.well-known/oauth-protected-resource/mcp", () => new
        {
            resource = server.HttpsResource.AbsoluteUri,
            authorization_servers = new[] { "https://issuer.example" }
        });
        server.Map(app);
        await app.StartAsync(bound);
        try
        {
            var root = new Uri(app.Urls.Single(url => url.StartsWith("https:", StringComparison.Ordinal)));
            var plain = new Uri(app.Urls.Single(url => url.StartsWith("http:", StringComparison.Ordinal)));
            var endpoint = new Uri(root, "/mcp");
            Check(await StatusAsync(new Uri(plain, "/mcp"), "reader", bound, host: "127.0.0.1") ==
                HttpStatusCode.Forbidden, "No plaintext for the HTTPS resource");

            using var http = new HttpClient(new HttpClientHandler
            {
                AllowAutoRedirect = false,
                UseProxy = false,
                UseCookies = false,
                ServerCertificateCustomValidationCallback = (_, peer, _, errors) =>
                    peer != null && (errors & ~SslPolicyErrors.RemoteCertificateChainErrors) == 0 &&
                    peer.RawData.AsSpan().SequenceEqual(cert.RawData)
            });
            // The public authority is fixed while the test socket uses an ephemeral port.
            http.DefaultRequestHeaders.Host = "127.0.0.1";
            using var denied = await http.PostAsync(endpoint, null, bound);
            Check(denied.StatusCode == HttpStatusCode.Unauthorized &&
                denied.Headers.WwwAuthenticate.Single().Parameter ==
                "resource_metadata=\"https://127.0.0.1/.well-known/oauth-protected-resource/mcp\"",
                "Canonical resource metadata challenge");
            Check((await http.GetStringAsync(new Uri(root, "/.well-known/oauth-protected-resource/mcp"), bound))
                .Contains(server.HttpsResource.AbsoluteUri, StringComparison.Ordinal), "Consumer metadata route");
            http.DefaultRequestHeaders.Authorization = new("Bearer", "invalid");
            using var invalid = await http.PostAsync(endpoint, null, bound);
            Check(invalid.StatusCode == HttpStatusCode.Unauthorized, "Consumer authentication rejection");
            http.DefaultRequestHeaders.Authorization = new("Bearer", "blocked");
            using var blocked = await http.PostAsync(endpoint, null, bound);
            Check(blocked.StatusCode == HttpStatusCode.Forbidden, "Consumer authorization rejection");
            http.DefaultRequestHeaders.Authorization = new("Bearer", "reader");
            await using var client = await McpHttpClient.ConnectAsync(endpoint, http, cancellationToken: bound);
            Check((await client.ListToolsAsync(bound)).SequenceEqual(["echo"]) &&
                (await client.CallAsync(Echo, new Input { Value = 4 }, bound)).Sum == 5, "TLS typed request");
        }
        finally
        {
            await app.StopAsync(bound);
        }
        Console.WriteLine("PASS direct TLS, named synthetic scheme, protected resource metadata challenge");
    }
}
