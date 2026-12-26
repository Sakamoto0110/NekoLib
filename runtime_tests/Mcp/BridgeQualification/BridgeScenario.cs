using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace NekoLib.RuntimeTests.Mcp;

internal sealed class BridgeScenario
{
    private static readonly JsonSerializerOptions TraceJson = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private readonly ConcurrentQueue<TraceEvent> events = new();

    internal async Task RunAsync(bool observe, CancellationToken bound)
    {
        await WithServerAsync(false, async (client, _, session, trace) =>
        {
            await AssertToolAsync(client, bound);
            await AssertAcceptedAsync(client, trace, NewId(), 7, 0, bound);
            Require(!events.Any(e => e.Session == session), "A disabled observer received an event.");
        }, bound);
        Console.WriteLine("PASS tool discovery and typed call with observation disabled");

        if (!observe)
            return;

        string faultedSession = "";
        await WithServerAsync(true, async (client, process, session, trace) =>
        {
            faultedSession = session;
            await ExerciseQueueAsync(client, session, trace!, bound);
            await ExerciseTimeoutAsync(client, session, trace!, bound);
            await AssertAcceptedAsync(client, trace, NewId(), 31, 0, bound);
            await ExerciseTransportLossAsync(client, process, session, trace!, bound);
        }, bound, expectKilled: true);

        await WithServerAsync(true, async (client, _, session, trace) =>
        {
            Require(session != faultedSession, "Recovery reused the faulted transport generation.");
            await AssertToolAsync(client, bound);
            var recovered = NewId();
            await AssertAcceptedAsync(client, trace, recovered, 97, 0, bound);
            await WaitForAsync(session, recovered, "execution_completed", bound);
        }, bound);
        Console.WriteLine("PASS reconnect, rediscovery and typed call in a fresh child");

        foreach (var entry in events)
            Console.WriteLine(JsonSerializer.Serialize(entry));
    }

    private async Task ExerciseQueueAsync(McpClient client, string session, BridgeTrace trace, CancellationToken bound)
    {
        var occupyingId = NewId();
        var queuedId = NewId();
        using var cancelOccupying = CancellationTokenSource.CreateLinkedTokenSource(bound);
        var occupying = CallAsync(client, trace, occupyingId, 13, 10_000, cancelOccupying.Token);
        Task queued;
        try
        {
            await WaitForAsync(session, occupyingId, "execution_started", bound);
            queued = AssertAcceptedAsync(client, trace, queuedId, 19, 25, bound);
            await WaitForAsync(session, queuedId, "queued", bound);
            // Keep the lane occupied long enough to distinguish queue and execution intervals.
            await Task.Delay(75, bound);
            Require(!queued.IsCompleted, "The follower finished while the lane was occupied.");
        }
        finally
        {
            cancelOccupying.Cancel();
            try
            {
                await occupying;
                throw new QualificationException("The cancelled caller received a reply.");
            }
            catch (OperationCanceledException) when (!bound.IsCancellationRequested)
            {
            }
        }

        var cancelled = await WaitForAsync(session, occupyingId, "execution_cancelled", bound);
        await queued;
        var started = await WaitForAsync(session, queuedId, "execution_started", bound);
        var completed = await WaitForAsync(session, queuedId, "execution_completed", bound);
        Require(cancelled.ElapsedMs <= started.ElapsedMs &&
                started.ElapsedMs <= completed.ElapsedMs &&
                started.DurationMs >= 60 && completed.DurationMs > 0,
            "Queue and execution timings did not describe the two correlated requests.");
        Require(events.Any(e => e.Session == session && e.Endpoint == "client" &&
                                e.Request == occupyingId && e.Stage == "caller_cancelled"),
            "The client cancellation was not correlated.");
        Console.WriteLine("PASS caller and server cancellation, correlated queued follower and execution timing");
    }

    private async Task ExerciseTimeoutAsync(McpClient client, string session, BridgeTrace trace, CancellationToken bound)
    {
        var id = NewId();
        var result = await CallAsync(client, trace, id, 23, 10_000, bound);
        Require(result.IsError == true && result.Content.OfType<TextContentBlock>()
            .Any(content => content.Text.EndsWith(QueueTool.DeadlineError, StringComparison.Ordinal)),
            "The tool deadline did not return its error response.");
        var timedOut = await WaitForAsync(session, id, "tool_timeout", bound);
        Require(timedOut.DurationMs >= 1_500, "The tool timeout was reported before the execution budget elapsed.");
        Console.WriteLine("PASS server execution timeout returned as a tool error");
    }

    private async Task ExerciseTransportLossAsync(
        McpClient client, Process process, string session, BridgeTrace trace, CancellationToken bound)
    {
        var id = NewId();
        var pending = CallAsync(client, trace, id, 41, 10_000, bound);
        await WaitForAsync(session, id, "execution_started", bound);
        process.Kill();
        try
        {
            await pending;
            throw new QualificationException("The pending call returned after the child was killed.");
        }
        catch (Exception failure) when (failure is ClientTransportClosedException or IOException)
        {
            Require(await Task.WhenAny(client.Completion, Task.Delay(3_000, bound)) == client.Completion,
                "The client did not observe transport completion.");
            Require(events.Any(e => e.Session == session && e.Endpoint == "client" &&
                                    e.Request == id && e.Stage == "transport_lost_unknown_cause"),
                "The client did not correlate the lost reply.");
        }
        Require(!events.Any(e => e.Session == session && e.Request == id && e.Endpoint == "server" &&
                                 e.Stage != "queued" && e.Stage != "execution_started"),
            "The killed server was reported as having completed the request.");
        Console.WriteLine("PASS in-flight transport loss surfaced at the client with unknown peer cause");
    }

    private async Task WithServerAsync(
        bool observe, Func<McpClient, Process, string, BridgeTrace?, Task> exercise, CancellationToken bound,
        bool expectKilled = false)
    {
        var session = NewId();
        var start = new ProcessStartInfo
        {
            FileName = Path.ChangeExtension(Assembly.GetExecutingAssembly().Location, ".exe"),
            Arguments = $"--server {session} {(observe ? "on" : "off")}",
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        using var process = Process.Start(start) ?? throw new QualificationException("Could not launch the local child.");
        var input = process.StandardInput.BaseStream;
        var stderr = ReadServerTraceAsync(process.StandardError, session, observe);
        var trace = observe ? new BridgeTrace("client", session, events.Enqueue) : null;
        try
        {
            await using var client = await McpClient.CreateAsync(
                new StreamClientTransport(input, process.StandardOutput.BaseStream),
                cancellationToken: bound);
            trace?.Record("transport_open");
            try
            {
                await exercise(client, process, session, trace);
            }
            finally
            {
                // Finishing the input stream allows the server to leave its read loop.
                input.Dispose();
            }
        }
        finally
        {
            input.Dispose();
            trace?.Record("transport_closed");
            if (!process.WaitForExit(3_000))
            {
                process.Kill();
                Require(process.WaitForExit(3_000), "The run-owned child did not exit after cleanup.");
                throw new QualificationException("The run-owned child required forced cleanup.");
            }

            await stderr;
        }
        Require((process.ExitCode != 0) == expectKilled, "The child exit status did not match the test.");
        if (observe)
        {
            Require(events.Any(e => e.Session == session && e.Endpoint == "server" && e.Stage == "transport_open"),
                "The server open was not correlated.");
            Require(events.Any(e => e.Session == session && e.Endpoint == "server" &&
                                    e.Stage == "transport_closed") == !expectKilled,
                "The server close did not match the process lifetime.");
        }
    }

    private async Task ReadServerTraceAsync(StreamReader reader, string session, bool observe)
    {
        while (await reader.ReadLineAsync() is { } line)
        {
            Require(observe, "The unobserved child wrote to stderr.");
            var entry = JsonSerializer.Deserialize<TraceEvent>(line, TraceJson);
            if (entry is null || entry.Session != session || entry.Endpoint != "server")
                throw new QualificationException("The child emitted an invalid trace envelope.");

            events.Enqueue(entry);
        }
    }

    private async Task<TraceEvent> WaitForAsync(string session, string request, string stage, CancellationToken bound)
    {
        try
        {
            while (true)
            {
                var entry = events.FirstOrDefault(e => e.Session == session && e.Request == request &&
                                                       e.Endpoint == "server" && e.Stage == stage);
                if (entry is not null)
                    return entry;

                await Task.Delay(10, bound);
            }
        }
        catch (OperationCanceledException) when (bound.IsCancellationRequested)
        {
            throw new QualificationException($"Timed out waiting for the server's {stage} stage.");
        }
    }

    private static async Task AssertToolAsync(McpClient client, CancellationToken bound)
    {
        var tools = await client.ListToolsAsync(cancellationToken: bound);
        Require(tools.Count == 1 && tools[0].Name == QueueTool.Name &&
                tools[0].JsonSchema.GetProperty("properties").TryGetProperty("request", out _),
            "Discovery did not return the expected typed tool schema.");
    }

    private static async Task AssertAcceptedAsync(
        McpClient client, BridgeTrace? trace, string id, int count, int delayMs, CancellationToken bound)
    {
        var result = await CallAsync(client, trace, id, count, delayMs, bound);
        var reply = result.StructuredContent?.Deserialize<QueueReply>(McpJsonUtilities.DefaultOptions);
        Require(result.IsError != true && reply?.Accepted == count, "The typed queue reply was incorrect.");
    }

    private static async Task<CallToolResult> CallAsync(
        McpClient client, BridgeTrace? trace, string id, int count, int delayMs, CancellationToken bound)
    {
        var started = trace?.Record("request_sent", id) ?? 0;
        try
        {
            var result = await client.CallToolAsync(
                QueueTool.Name,
                new Dictionary<string, object?> { ["request"] = new QueueRequest { Count = count, DelayMs = delayMs } },
                options: trace is null ? null : new RequestOptions
                {
                    Meta = new JsonObject { [QueueTool.CorrelationKey] = id }
                },
                cancellationToken: bound);
            trace?.Record(result.IsError == true ? "tool_error_reply" : "reply_received", id, started);
            return result;
        }
        catch (OperationCanceledException) when (bound.IsCancellationRequested)
        {
            trace?.Record("caller_cancelled", id, started);
            throw;
        }
        catch (Exception failure) when (failure is ClientTransportClosedException or IOException)
        {
            trace?.Record("transport_lost_unknown_cause", id, started);
            throw;
        }
    }

    private static string NewId() => Guid.NewGuid().ToString("N");

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new QualificationException(message);
    }
}
