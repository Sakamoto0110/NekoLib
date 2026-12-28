using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NekoLib.Http.AspNetCore;
using System;
using System.Linq;
using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace NekoLib.Http.RuntimeTests.Hosting;

public sealed class ConsumerCompositionTests
{
    [Fact]
    public async Task ConsumerOwnedWebApplicationAppliesNativePolicyToGroupAlongsideOrdinaryRoute()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseKestrelCore().ConfigureKestrel(server => server.Listen(IPAddress.Loopback, 0));
        builder.Services.AddRouting();
        builder.Services.AddAuthentication("test").AddScheme<AuthenticationSchemeOptions, TestAuthentication>(
            "test", _ => { });
        builder.Services.AddAuthorizationBuilder().AddPolicy("products", policy => policy.RequireAuthenticatedUser());

        await using var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapGet("/ordinary", () => "plain");
        var group = app.MapGroup("/v1").RequireAuthorization("products");
        group.MapContract(RoundTrip.Get, (_, request, _) =>
            Task.FromResult(new RoundTrip.Product { Id = request.Id, Name = request.Label }));
        group.MapEventStream("/events", (_, writer, _) => writer.WriteAsync("single"));

        await app.StartAsync(deadline.Token);
        try
        {
            int port = new Uri(app.Urls.Single()).Port;
            using var anonymous = RoundTrip.CreateClient(port, authorized: false);
            Assert.Equal("plain", await anonymous.GetStringAsync("ordinary"));
            foreach (var path in new[] { "v1/products/1?label=a", "v1/events" })
            {
                using var denied = await anonymous.GetAsync(path);
                Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
            }
            using var authorized = RoundTrip.CreateClient(port);
            Assert.Equal("data: single\n\n", await authorized.GetStringAsync("v1/events"));
            using var client = RoundTrip.CreateClient(port);
            client.BaseAddress = new Uri(client.BaseAddress, "v1/");
            var api = new HttpApiClient(client, HttpApiCatalog.Create(b => b.Register(RoundTrip.Get.Endpoint)));
            var result = await api.SendAsync(RoundTrip.Get.Endpoint,
                new RoundTrip.Lookup { Id = 1, Label = "a" }, deadline.Token);
            Assert.Equal("a", result.RequireValue().Name);
        }
        finally
        {
            await app.StopAsync(deadline.Token);
        }
    }

    private sealed class TestAuthentication : AuthenticationHandler<AuthenticationSchemeOptions>
    {
        public TestAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options,
            ILoggerFactory logger, UrlEncoder encoder) : base(options, logger, encoder) { }

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (Request.Headers["X-Test-Access"] != "allowed")
                return Task.FromResult(AuthenticateResult.NoResult());

            var principal = new ClaimsPrincipal(new ClaimsIdentity(Scheme.Name));
            var ticket = new AuthenticationTicket(principal, Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(ticket));
        }
    }
}
