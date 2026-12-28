using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Security.Claims;
using ModelContextProtocol;
using NekoLib.Mcp;
using NekoLib.Mcp.AspNetCore;

internal static partial class Program
{
    private static readonly McpTool<Input, Output> Hold = new("hold");
    private static readonly McpTool<Input, Output> Deadline = new("deadline");

    private static ClaimsPrincipal? Authenticate(string token) =>
        token is "reader" or "writer" or "blocked"
            ? new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, token)], "Synthetic"))
            : null;

    private static McpHttpServer Local(McpToolExecutor executor, TraceLog log, int limit = 8) =>
        new("Synthetic", "1", executor, log.Record)
        {
            AuthenticateBearer = Authenticate,
            AllowEndpoint = user => user.Identity?.Name is "reader" or "writer",
            AllowTool = (user, name) => name == "echo" || user.Identity?.Name == "writer",
            MaxRequestBodyBytes = 4096,
            MaxConcurrentRequests = limit,
            AllowedOrigins = ["https://allowed.example"]
        };

    private sealed class TraceLog
    {
        private readonly ConcurrentDictionary<string, TaskCompletionSource> watches = new();
        internal readonly ConcurrentQueue<McpObservation> Events = new();

        internal Task Watch(string stage)
        {
            var signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Check(watches.TryAdd(stage, signal), "Unique trace watch");
            return signal.Task;
        }

        internal void Record(McpObservation item)
        {
            Events.Enqueue(item);
            if (watches.TryRemove(item.Stage, out var signal)) signal.TrySetResult();
            if (item.Stage == "execution_completed") throw new InvalidOperationException("Isolated observer");
        }
    }

    private sealed class Fixture
    {
        internal readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource SawCancellation = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource AllowReturn = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int RestrictedCalls;
        internal int HoldCalls;

        [McpTool("initial_name"), McpDescription("Increment a synthetic value."), McpTimeout(1000)]
        public Task<Output> IncrementAsync(Input input, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult(new Output { Sum = input.Value + 1 });
        }

        internal McpToolExecutor Build() => new McpToolRegistry()
            .ConfigureTools(tools =>
            {
                tools.UseInstance(this).Include<Input, Output>(typeof(Fixture), nameof(IncrementAsync));
                tools.Tool<Fixture>(nameof(IncrementAsync)).WithName(Echo.Name);
            })
            .AddTool(Restricted, (_, _) => Task.FromResult(new Output { Sum = Interlocked.Increment(ref RestrictedCalls) }),
                TimeSpan.FromSeconds(1))
            .AddTool(Hold, HoldAsync, TimeSpan.FromSeconds(7))
            .AddTool(Deadline, async (_, token) =>
            {
                await Task.Delay(Timeout.Infinite, token);
                return new Output();
            }, TimeSpan.FromMilliseconds(120))
            .Build();

        private async Task<Output> HoldAsync(Input input, CancellationToken token)
        {
            Interlocked.Increment(ref HoldCalls);
            if (input.Value == 1) await Release.Task.WaitAsync(token);
            if (input.Value == 3) await Task.Delay(Timeout.Infinite, token);
            if (input.Value == 5)
            {
                // A slow handler can observe cancellation and still take time to finish.
                using var registration = token.Register(() => SawCancellation.TrySetResult());
                await AllowReturn.Task.WaitAsync(TimeSpan.FromSeconds(5));
            }
            return new Output { Sum = input.Value };
        }
    }

    private static async Task ServerAsync(CancellationToken bound)
    {
        var fixture = new Fixture();
        var executor = fixture.Build();
        var log = new TraceLog();
        await using var host = await Local(executor, log).StartAsync(bound);
        Check(host.Endpoint.Host == "127.0.0.1" && host.Endpoint.Port > 0 &&
            host.Endpoint.AbsolutePath == "/mcp", "Bound loopback endpoint");
        await BoundaryAsync(host.Endpoint, executor, bound);
        foreach (string target in new[] { "net10.0", "net481", "net9.0" })
        {
            int before = log.Events.Count(e => e.Stage == "queued");
            if (target == "net10.0") await ClientAsync(host.Endpoint, bound);
            else await RunClientAsync(host.Endpoint, target, bound);
            Check(fixture.RestrictedCalls == 0 && log.Events.Count(e => e.Stage == "queued") == before + 1,
                $"Only the allowed call from {target} entered the queue");
        }
        await ConcurrencyAsync(host, executor, fixture, log, bound);
        await CompositionAsync(executor, bound);
        await HttpsAsync(executor, bound);
        await CheckParallelClientsAsync(bound);
        await CheckReentrantShutdownAsync(bound);
        await ShutdownAsync(host, fixture, log, bound);
    }

    private static async Task ConcurrencyAsync(McpHttpHost host, McpToolExecutor executor, Fixture fixture,
        TraceLog log, CancellationToken bound)
    {
        var otherLog = new TraceLog();
        await using var other = await Local(executor, otherLog, 2).StartAsync(bound);
        using var httpA = CreateHttp("writer");
        using var httpB = CreateHttp("writer");
        using var httpC = CreateHttp("reader");
        var clientLog = new TraceLog();
        await using var a = await McpHttpClient.ConnectAsync(host.Endpoint, httpA, clientLog.Record, bound);
        await using var b = await McpHttpClient.ConnectAsync(other.Endpoint, httpB, cancellationToken: bound);
        await using var c = await McpHttpClient.ConnectAsync(host.Endpoint, httpC, cancellationToken: bound);

        var lists = await Task.WhenAll(a.ListToolsAsync(bound), c.ListToolsAsync(bound));
        Check(lists[0].Count == 4 && lists[1].SequenceEqual(["echo"]), "Per-identity discovery");
        Check((await a.CallAsync(Restricted, new Input(), bound)).Sum == 1, "Writer grant");
        await ExpectAsync<McpException>(() => c.CallAsync(Restricted, new Input(), bound));
        Check(fixture.RestrictedCalls == 1, "Reader cannot reuse writer access");
        httpA.DefaultRequestHeaders.Authorization = new("Bearer", "reader");
        Check((await a.ListToolsAsync(bound)).SequenceEqual(["echo"]), "Fresh identity for each request");
        await ExpectAsync<McpException>(() => a.CallAsync(Restricted, new Input(), bound));
        httpA.DefaultRequestHeaders.Authorization = new("Bearer", "writer");

        var started = log.Watch("execution_started");
        var first = a.CallAsync(Hold, new Input { Value = 1 }, bound);
        await started.WaitAsync(bound);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(bound);
        var queued = otherLog.Watch("queued");
        var cancelled = otherLog.Watch("queue_cancelled");
        var waiting = b.CallAsync(Hold, new Input(), cancel.Token);
        await queued.WaitAsync(bound);
        var secondQueued = otherLog.Watch("queued");
        var next = b.CallAsync(Hold, new Input { Value = 2 }, bound);
        await secondQueued.WaitAsync(bound);
        Check(await StatusAsync(other.Endpoint, "reader", bound) == HttpStatusCode.TooManyRequests, "Admission limit");
        Check((await c.CallAsync(Echo, new Input { Value = 12 }, bound)).Sum == 13,
            "Independent tool runs during blocked calls");
        Check(fixture.HoldCalls == 1 && !next.IsCompleted, "Shared slot across hosts");
        cancel.Cancel();
        await ExpectAsync<OperationCanceledException>(() => waiting);
        await cancelled.WaitAsync(bound);
        fixture.Release.TrySetResult();
        Check((await first).Sum == 1 && (await next).Sum == 2 && fixture.HoldCalls == 2, "Queue resumes");
        Check(!log.Events.Any(e => e.Stage == "queue_cancelled"), "Endpoint-local observation");

        var timedOut = log.Watch("tool_timeout");
        await ExpectAsync<McpException>(() => a.CallAsync(Deadline, new Input(), bound));
        await timedOut.WaitAsync(bound);
        var lostStarted = log.Watch("execution_started");
        var lostCancelled = log.Watch("execution_cancelled");
        var lost = a.CallAsync(Hold, new Input { Value = 3 }, bound);
        await lostStarted.WaitAsync(bound);
        httpA.CancelPendingRequests();
        await InterruptedAsync(lost, bound);
        await lostCancelled.WaitAsync(bound);
        Check((await b.CallAsync(Hold, new Input { Value = 4 }, bound)).Sum == 4 &&
            fixture.HoldCalls == 4, "Disconnect cancels only its own call without replay");

        using var executing = CancellationTokenSource.CreateLinkedTokenSource(bound);
        var slowStarted = log.Watch("execution_started");
        var slowCancelled = log.Watch("execution_cancelled");
        var slow = a.CallAsync(Hold, new Input { Value = 5 }, executing.Token);
        await slowStarted.WaitAsync(bound);
        executing.Cancel();
        await ExpectAsync<OperationCanceledException>(() => slow);
        await fixture.SawCancellation.Task.WaitAsync(bound);
        var stillQueued = otherLog.Watch("queued");
        var afterSlow = b.CallAsync(Hold, new Input { Value = 6 }, bound);
        await stillQueued.WaitAsync(bound);
        Check(!afterSlow.IsCompleted && fixture.HoldCalls == 5, "Cancellation preserves the occupied slot");
        fixture.AllowReturn.TrySetResult();
        await slowCancelled.WaitAsync(bound);
        Check((await afterSlow).Sum == 6 && fixture.HoldCalls == 6, "Slot released after handler returns");

        var ids = clientLog.Events.Where(e => e.Stage == "request_sent").Select(e => e.RequestId).ToArray();
        Check(ids.All(id => id.HasValue) && ids.Distinct().Count() == ids.Length &&
            log.Events.Any(e => e.Stage == "execution_completed" && ids.Contains(e.RequestId)),
            "Per-call correlation");
        Check(typeof(McpObservation).GetProperties().Select(p => p.Name).Order()
            .SequenceEqual(["Duration", "RequestId", "Stage"]) &&
            clientLog.Events.Concat(log.Events).All(e => e.Stage is "transport_open" or "transport_closed" or
                "request_sent" or "reply_received" or "caller_cancelled" or "request_failed" or "transport_lost_unknown_cause" or
                "queued" or "execution_started" or "execution_completed" or "execution_cancelled" or "tool_timeout"),
            "Payload-free observations");
        Console.WriteLine("PASS per-request identity, shared slots, parallel tools, cancellation, timeout, disconnect, traces");
    }

    private static async Task InterruptedAsync(Task call, CancellationToken bound)
    {
        try { await call.WaitAsync(bound); }
        catch (Exception ex) when (!bound.IsCancellationRequested &&
            ex is OperationCanceledException or HttpRequestException or IOException or McpException) { return; }
        throw new InvalidOperationException("Unexpected reply to interrupted request.");
    }

    private static async Task ShutdownAsync(McpHttpHost host, Fixture fixture, TraceLog log, CancellationToken bound)
    {
        using var http = CreateHttp("writer");
        await using var client = await McpHttpClient.ConnectAsync(host.Endpoint, http, cancellationToken: bound);
        var started = log.Watch("execution_started");
        var cancelled = log.Watch("execution_cancelled");
        var pending = client.CallAsync(Hold, new Input { Value = 3 }, bound);
        await started.WaitAsync(bound);
        await Task.WhenAll(host.DisposeAsync().AsTask(), host.DisposeAsync().AsTask()).WaitAsync(bound);
        await InterruptedAsync(pending, bound);
        await cancelled.WaitAsync(bound);
        Check(fixture.HoldCalls == 7 && log.Events.Count(e => e.Stage == "transport_open") == 1 &&
            log.Events.Count(e => e.Stage == "transport_closed") == 1, "Single shutdown");
        await ExpectAsync<HttpRequestException>(() => http.GetAsync(host.Endpoint, bound));
        Console.WriteLine("PASS host shutdown during invocation and idempotent disposal");
    }

    private static async Task RunClientAsync(Uri endpoint, string target, CancellationToken bound)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "..", target, "HttpPackageSmoke.exe");
        using var process = Process.Start(new ProcessStartInfo(Path.GetFullPath(path))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            ArgumentList = { endpoint.AbsoluteUri }
        })!;
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(bound);
            var error = process.StandardError.ReadToEndAsync(bound);
            await process.WaitForExitAsync(bound);
            Console.Write(await output);
            Console.Error.Write(await error);
            Check(process.ExitCode == 0, $"{target} child");
        }
        finally
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
    }
}
