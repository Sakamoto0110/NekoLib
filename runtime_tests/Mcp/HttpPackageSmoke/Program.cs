using System.Collections.Concurrent;
using System.Net.Http;
using System.Net.Http.Headers;
using ModelContextProtocol;
using NekoLib.Mcp;

internal sealed class Input
{
    public int Value { get; set; }
}

internal sealed class Output
{
    public int Sum { get; set; }
}

internal static partial class Program
{
    private static readonly McpTool<Input, Output> Echo = new("echo");
    private static readonly McpTool<Input, Output> Restricted = new("restricted");

    public static async Task<int> Main(string[] args)
    {
        using var bound = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        try
        {
#if !NET10_0_OR_GREATER
            var endpoint = new Uri(args.Single());
            Check(endpoint.Host == "127.0.0.1", "Loopback driver");
            await ClientAsync(endpoint, bound.Token);
            Console.WriteLine($"PASS {AppContext.TargetFrameworkName} HTTP client");
#else
            await ServerAsync(bound.Token).WaitAsync(bound.Token);
            Console.WriteLine("PASS net10.0 HTTP client and server");
#endif
            return 0;
        }
        catch (Exception failure)
        {
            // Transport exceptions may contain remote bodies or header values.
            Console.Error.WriteLine($"HTTP qualification failed ({failure.GetType().Name}).");
            Console.Error.WriteLine(failure.StackTrace);
            return 1;
        }
    }

    private static HttpClient CreateHttp(string? token)
    {
        var http = new HttpClient(new HttpClientHandler
        {
            UseProxy = false, AllowAutoRedirect = false, UseCookies = false
        }) { Timeout = TimeSpan.FromSeconds(8) };
        if (token != null)
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return http;
    }

    private static async Task ClientAsync(Uri endpoint, CancellationToken bound)
    {
        using var http = CreateHttp("reader");
        var observations = new ConcurrentQueue<McpObservation>();
        McpHttpClient? current = null;
        Task? nested = null;
        await using var client = await McpHttpClient.ConnectAsync(endpoint, http, entry =>
        {
            observations.Enqueue(entry);
            if (entry.Stage == "transport_closed") nested = current!.DisposeAsync().AsTask();
        }, bound);
        current = client;
        await ExpectAsync<McpException>(() => client.CallAsync(Restricted, new Input(), bound));
        Check((await client.ListToolsAsync(bound)).SequenceEqual(new[] { "echo" }), "Filtered discovery");
        Check((await client.CallAsync(Echo, new Input { Value = 7 }, bound)).Sum == 8, "Typed reply");
        var closing = client.DisposeAsync().AsTask();
        await Task.WhenAll(closing, client.DisposeAsync().AsTask());
        Check(ReferenceEquals(nested, closing), "Reentrant client close observer");
        int closed = observations.Count;
        await ExpectAsync<ObjectDisposedException>(() => client.CallAsync(Echo, new Input(), bound));
        await ExpectAsync<ObjectDisposedException>(() => client.ListToolsAsync(bound));
        Check(observations.Count == closed && observations.Last().Stage == "transport_closed" &&
            observations.Count(e => e.Stage == "transport_closed") == 1, "Disposal ends client observations");
        await using var fresh = await McpHttpClient.ConnectAsync(endpoint, http, cancellationToken: bound);
        Check((await fresh.ListToolsAsync(bound)).Count == 1, "Caller-owned HTTP client");
    }

    private static async Task ExpectAsync<T>(Func<Task> operation) where T : Exception
    {
        try { await operation(); }
        catch (T) { return; }
        throw new InvalidOperationException("Expected " + typeof(T).Name);
    }

    private static void Check(bool passed, string name)
    {
        if (!passed) throw new InvalidOperationException("Check failed: " + name);
    }
}
