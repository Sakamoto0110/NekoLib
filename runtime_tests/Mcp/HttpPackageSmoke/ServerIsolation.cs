using System.Collections.Concurrent;
using NekoLib.Mcp;
using NekoLib.Mcp.AspNetCore;
using ModelContextProtocol;

internal static partial class Program
{
    private static async Task CheckParallelClientsAsync(CancellationToken bound)
    {
        // Each authenticated client can see and execute exactly one final wire name.
        var lower = new McpTool<Input, Output>("count");
        var upper = new McpTool<Input, Output>("Count");
        int reads = 0, writes = 0;
        var registry = new McpToolRegistry()
            .AddTool(lower, (request, _) =>
            {
                Interlocked.Increment(ref reads);
                return Task.FromResult(new Output { Sum = request.Value + 10 });
            }, TimeSpan.FromSeconds(2))
            .AddTool(upper, (request, _) =>
            {
                Interlocked.Increment(ref writes);
                return Task.FromResult(new Output { Sum = request.Value + 20 });
            }, TimeSpan.FromSeconds(2));
        var observations = new ConcurrentQueue<McpObservation>();
        await using var host = await new McpHttpServer("Parallel identities", "1", registry.Build(), observations.Enqueue)
        {
            AuthenticateBearer = Authenticate,
            AllowEndpoint = user => user.Identity?.Name is "writer" or "reader",
            AllowTool = (user, tool) => tool == (user.Identity?.Name == "reader" ? lower.Name : upper.Name)
        }.StartAsync(bound);

        async Task VerifyAsync(bool reader)
        {
            using var http = CreateHttp(reader ? "reader" : "writer");
            await using var client = await McpHttpClient.ConnectAsync(host.Endpoint, http, cancellationToken: bound);
            var allowed = reader ? lower : upper;
            var denied = reader ? upper : lower;
            for (int i = 0; i < 3; i++)
            {
                Check((await client.ListToolsAsync(bound)).SequenceEqual([allowed.Name]), "Identity-specific names");
                await ExpectAsync<McpException>(() => client.CallAsync(denied, new Input(), bound));
                var output = await client.CallAsync(allowed, new Input { Value = i }, bound);
                Check(output.Sum == i + (reader ? 10 : 20), "Identity-specific result");
            }
        }

        await Task.WhenAll(VerifyAsync(true), VerifyAsync(false), VerifyAsync(true), VerifyAsync(false));
        Check(reads == 6 && writes == 6 && observations.Count(e => e.Stage == "queued") == 12,
            "Only authorized calls enter the executor");
        Console.WriteLine("PASS concurrent identities, case-sensitive grants and exact queue admission");
    }

    private static async Task CheckReentrantShutdownAsync(CancellationToken bound)
    {
        var subscribed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var nested = new TaskCompletionSource<Task>(TaskCreationOptions.RunContinuationsAsynchronously);
        McpHttpHost? current = null;
        var registry = new McpToolRegistry().AddTool(Hold, async (request, token) =>
        {
            var waiting = Task.Delay(TimeSpan.FromSeconds(4), token);
            using var registration = token.Register(() =>
            {
                try { nested.TrySetResult(current!.DisposeAsync().AsTask()); }
                catch (Exception error) { nested.TrySetException(error); }
            });
            subscribed.TrySetResult();
            await waiting;
            return new Output { Sum = request.Value };
        }, TimeSpan.FromSeconds(6));
        await using var host = await Local(registry.Build(), new TraceLog()).StartAsync(bound);
        current = host;
        using var http = CreateHttp("writer");
        await using var client = await McpHttpClient.ConnectAsync(host.Endpoint, http, cancellationToken: bound);
        var call = client.CallAsync(Hold, new Input(), bound);
        await subscribed.Task.WaitAsync(bound);
        var shutdown = host.DisposeAsync().AsTask();
        var repeated = await nested.Task.WaitAsync(TimeSpan.FromSeconds(4), bound);
        Check(ReferenceEquals(repeated, shutdown), "One completion for recursive host disposal");
        await shutdown.WaitAsync(bound);
        await InterruptedAsync(call, bound);
        Console.WriteLine("PASS reentrant disposal from cancellation shares host completion");
    }
}
