using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NekoLib.Http.AspNetCore;
using NekoLib.Http.Contracts;
using NekoLib.Mcp;
using NekoLib.Mcp.AspNetCore;
using NekoLib.Mcp.Generated;

namespace TransportComposition;

internal sealed class ProductRequest
{
    public int Id { get; set; }
    public bool Hold { get; set; }
    public bool Delay { get; set; }
}

internal sealed class ProductReply
{
    public int Id { get; set; }
    public int Calls { get; set; }
}

internal sealed class ProductService
{
    private readonly TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int active;
    private int calls;

    [McpTool("get_product")]
    [McpDescription("Read a synthetic product.")]
    [McpTimeout(1200)]
    public async Task<ProductReply> GetProductAsync(ProductRequest request, CancellationToken token)
    {
        if (Interlocked.Increment(ref active) != 1)
            throw new InvalidOperationException("An executor admitted two concurrent calls to one tool.");
        try
        {
            int number = Interlocked.Increment(ref calls);
            if (request.Hold)
            {
                // Force the execution budget to elapse while the handler still owns the slot.
                using var registration = token.Register(() => Console.Error.WriteLine("hold-expired"));
                await release.Task.WaitAsync(TimeSpan.FromSeconds(12));
            }
            if (request.Delay) await Task.Delay(Timeout.Infinite, token);
            return new ProductReply { Id = request.Id, Calls = number };
        }
        finally
        {
            Interlocked.Decrement(ref active);
        }
    }

    [McpTool("release_product")]
    public Task<ProductReply> ReleaseAsync(ProductRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        int number = Volatile.Read(ref calls);
        release.TrySetResult();
        return Task.FromResult(new ProductReply { Id = request.Id, Calls = number });
    }
}

internal static partial class Program
{
    private const string IdentityVariable = "NEKOLIB_COMPOSITION_FIXTURE";
    private static readonly McpTool<ProductRequest, ProductReply> Product = new("get_product");
    private static readonly McpTool<ProductRequest, ProductReply> Release = new("release_product");

    private sealed class RouteInput
    {
        public int Id { get; set; }
    }

    private static readonly HttpContract<RouteInput, ProductReply> Route =
        new("product", HttpMethod.Get, "/products/{id}", HttpBinding.Route(nameof(RouteInput.Id), "id"));

    private static McpToolExecutor CreateExecutor(bool mixed)
    {
        var registry = new McpToolRegistry().ConfigureTools(AppTools.Register);
        if (mixed) registry.RegisterToolsFromAssembly<ProductService>();
        return registry.Build();
    }

    private static McpHttpServer HttpServer(McpToolExecutor executor, string identity) =>
        new("Composition", "1.0", executor, entry =>
            Console.Error.WriteLine($"http {entry.Stage} {entry.RequestId:N}"))
        {
            AuthenticateBearer = value => value == identity
                ? new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "fixture")], "test"))
                : null,
            AllowEndpoint = principal => principal.Identity?.Name == "fixture",
            AllowTool = (_, name) => name is "get_product" or "release_product"
        };

    private static async Task ServeAsync(CancellationToken token)
    {
        string identity = Environment.GetEnvironmentVariable(IdentityVariable)
            ?? throw new InvalidOperationException("Missing local test identity.");
        var executor = CreateExecutor(mixed: true);
        var server = HttpServer(executor, identity);
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseKestrelCore().UseSockets()
            .ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        builder.Services.AddRouting();
        server.AddTo(builder.Services);
        await using var app = builder.Build();
        server.Map(app);
        // Public synthetic routes share the listener. They never enter the tool registry.
        app.MapContract(Route, (_, input, _) => Task.FromResult(new ProductReply { Id = input.Id }));
        app.MapEventStream("/events", async (_, writer, cancel) =>
        {
            await writer.WriteAsync("first", "status", "1");
            try { await Task.Delay(Timeout.Infinite, cancel); }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested)
            {
                Console.Error.WriteLine("events-closed");
            }
        });
        await app.StartAsync(token);
        try
        {
            await using var independent = await HttpServer(CreateExecutor(mixed: false), identity).StartAsync(token);
            Console.Error.WriteLine($"ready {app.Urls.Single()}/mcp {independent.Endpoint}");
            await new McpStdioServer("Composition", "1.0", entry =>
                Console.Error.WriteLine($"stdio {entry.Stage} {entry.RequestId:N}"))
                .UseExecutor(executor).RunAsync(token);
        }
        finally
        {
            await app.StopAsync(token);
        }
    }
}
