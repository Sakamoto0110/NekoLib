using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using NekoLib.Http;
using NekoLib.Mcp;

namespace TransportComposition;

internal static partial class Program
{
    public static async Task Main(string[] args)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        if (args is ["--serve"])
        {
            await ServeAsync(timeout.Token);
            return;
        }

        string identity = Guid.NewGuid().ToString("N");
        var start = new ProcessStartInfo(Path.ChangeExtension(Assembly.GetExecutingAssembly().Location, ".exe"), "--serve")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true
        };
        start.Environment[IdentityVariable] = identity;
        using var child = Process.Start(start) ?? throw new InvalidOperationException("Could not start fixture.");
        var lines = new ConcurrentQueue<string>();
        var ready = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        child.ErrorDataReceived += (_, e) =>
        {
            if (e.Data == null)
                ready.TrySetException(new InvalidOperationException("Child exited before startup."));
            else if (e.Data.StartsWith("ready ", StringComparison.Ordinal))
                ready.TrySetResult(e.Data);
            else
                lines.Enqueue(e.Data);
        };
        child.BeginErrorReadLine();
        try
        {
            var endpoints = (await ready.Task.WaitAsync(timeout.Token)).Split(' ');
            await ExerciseAsync(child, new Uri(endpoints[1]), new Uri(endpoints[2]), identity, lines, timeout.Token);
        }
        finally
        {
            child.StandardInput.Close();
            if (!child.WaitForExit(5000))
            {
                child.Kill(entireProcessTree: true);
                throw new TimeoutException("Fixture failed to shut down after EOF.");
            }
            child.WaitForExit();
            if (child.ExitCode != 0)
                throw new InvalidOperationException(string.Join(Environment.NewLine, lines).Replace(identity, "[redacted]"));
        }
        Check(lines.All(line => !line.Contains(identity, StringComparison.Ordinal)), "credentials in diagnostics");
        Check(lines.Count(line => line.StartsWith("http transport_closed")) == 2 &&
              lines.Count(line => line.StartsWith("stdio transport_closed")) == 1, "endpoint teardown");
        Console.WriteLine("PASS both HTTP endpoints and STDIO closed");
    }

    private static HttpClient LocalHttp(string? identity = null)
    {
        var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false });
        if (identity != null) http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", identity);
        return http;
    }

    private static async Task ExerciseAsync(Process child, Uri sharedUri, Uri independentUri,
        string identity, ConcurrentQueue<string> lines, CancellationToken token)
    {
        await using var stdio = await McpClient.CreateAsync(new StreamClientTransport(
            child.StandardInput.BaseStream, child.StandardOutput.BaseStream), cancellationToken: token);
        using var http = LocalHttp(identity);
        await using var raw = await McpClient.CreateAsync(new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = sharedUri,
            TransportMode = HttpTransportMode.StreamableHttp,
            EnableStandaloneGetStream = false,
            MaxReconnectionAttempts = 0
        }, http, ownsHttpClient: false), cancellationToken: token);

        var first = (await stdio.ListToolsAsync(cancellationToken: token)).ToDictionary(t => t.Name);
        var second = (await raw.ListToolsAsync(cancellationToken: token)).ToDictionary(t => t.Name);
        Check(first.Count == 2 && first.Keys.ToHashSet().SetEquals([Product.Name, Release.Name]) &&
              first.Keys.ToHashSet().SetEquals(second.Keys), "catalog union");
        foreach (string name in first.Keys)
        {
            var a = first[name].ProtocolTool;
            var b = second[name].ProtocolTool;
            Check(a.Description == b.Description && JsonElement.DeepEquals(a.InputSchema, b.InputSchema)
                && a.OutputSchema is { } output && b.OutputSchema is { } other && JsonElement.DeepEquals(output, other),
                "schema parity " + name);
        }
        Check(first[Product.Name].Description == "Read a synthetic product.", "description");
        Console.WriteLine("PASS names, descriptions and input/output schemas match across transports");

        using var routeClient = LocalHttp();
        routeClient.BaseAddress = new Uri(sharedUri, "/");
        var events = HttpEndpoint.Get<string>("events", RelativeUri.FromPathSegments("events"));
        var api = new HttpApiClient(routeClient, HttpApiCatalog.Create(routes =>
        {
            routes.Register(Route.Endpoint);
            routes.Register(events);
        }));
        var ordinary = await api.SendAsync(Route.Endpoint, new RouteInput { Id = 3 }, token);
        Check(ordinary.RequireValue().Id == 3, "HTTP route on shared host");
        using (var stream = await api.OpenStreamAsync(events, cancellationToken: token))
        using (var reader = stream.OpenEventStream())
        {
            Check(await reader.ReadAsync(token) is { Data: "first", Type: "status", LastEventId: "1" },
                "SSE delivery before the response ends");
        }
        await UntilAsync("events-closed");
        using var request = new StringContent("""{"jsonrpc":"2.0","id":3,"method":"tools/list"}""",
            System.Text.Encoding.UTF8, "application/json");
        using var denied = await routeClient.PostAsync(sharedUri, request, token);
        Check(denied.StatusCode == System.Net.HttpStatusCode.Unauthorized, $"HTTP credentials are endpoint-local ({denied.StatusCode})");
        Console.WriteLine("PASS shared HTTP contract and SSE, protected MCP on the same port");

        var observations = new ConcurrentQueue<McpObservation>();
        await using var shared = await McpHttpClient.ConnectAsync(sharedUri, http, observations.Enqueue, token);
        using var secondHttp = LocalHttp(identity);
        await using var independent = await McpHttpClient.ConnectAsync(independentUri, secondHttp, cancellationToken: token);
        var reply = await StdioCallAsync(new ProductRequest { Id = 7 });
        var value = reply.StructuredContent?.Deserialize<ProductReply>(McpJsonUtilities.DefaultOptions);
        Check(value is { Id: 7, Calls: 1 }, "typed STDIO result");
        var next = await shared.CallAsync(Product, new ProductRequest { Id = 7 }, token);
        Check(next is { Id: 7, Calls: 2 }, "typed HTTP result with the same instance");
        Console.WriteLine("PASS ordinary HTTP and MCP share a host, STDIO and HTTP share an instance");

        // Wait for observable state changes, not arbitrary delays. A non-cooperative
        // handler must retain the slot even when its execution deadline has expired.
        var held = StdioCallAsync(new ProductRequest { Id = 42, Hold = true }).AsTask();
        await UntilAsync("hold-expired");
        var queued = shared.CallAsync(Product, new ProductRequest { Id = 8 }, token);
        var queuedId = observations.Last(o => o.Stage == "request_sent").RequestId;
        Check(queuedId.HasValue, "missing correlation");
        await UntilAsync($"http queued {queuedId:N}");
        var isolated = await independent.CallAsync(Product, new ProductRequest { Id = 9 }, token);
        Check(isolated is { Id: 9, Calls: 1 } && !queued.IsCompleted, "independent executor");
        var release = await shared.CallAsync(Release, new ProductRequest(), token);
        Check(release.Calls == 3 && (await held).IsError == true, "release after timeout");
        var completed = await queued;
        Check(completed is { Id: 8, Calls: 4 }, "admission after the prior handler returns");
        await UntilAsync($"http execution_completed {queuedId:N}");
        Check(!lines.Any(line => line.StartsWith("stdio ") && line.EndsWith(queuedId!.Value.ToString("N"))),
            "cross-endpoint observer leak");
        var delayed = shared.CallAsync(Product, new ProductRequest { Delay = true }, token);
        var delayId = observations.Last(o => o.Stage == "request_sent").RequestId;
        try
        {
            await delayed;
            throw new InvalidOperationException("HTTP deadline did not fire.");
        }
        catch (McpException)
        {
            await UntilAsync($"http tool_timeout {delayId:N}");
        }
        Check(lines.Any(line => line.StartsWith("stdio tool_timeout ")), "STDIO timeout");
        Console.WriteLine("PASS cross-transport exclusion through timeout, separate slots, executors and observers");

        ValueTask<CallToolResult> StdioCallAsync(ProductRequest request) => stdio.CallToolAsync(Product.Name,
            new Dictionary<string, object?> { ["request"] = request }, cancellationToken: token);

        async Task UntilAsync(string marker)
        {
            while (!lines.Contains(marker))
            {
                if (child.HasExited || token.IsCancellationRequested)
                    throw new InvalidOperationException($"Missing fixture signal '{marker}'.");
                await Task.Delay(10, token);
            }
        }
    }

    private static void Check(bool success, string detail)
    {
        if (!success) throw new InvalidOperationException("Failed check: " + detail);
    }
}
