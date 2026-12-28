using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using ModelContextProtocol;
using NekoLib.Mcp;

internal sealed class PreviewRequest
{
    public int Count { get; set; }
    public bool Wait { get; set; }
}

internal sealed class PreviewReply
{
    public int Accepted { get; set; }
}

internal static class Program
{
    private static readonly McpTool<PreviewRequest, PreviewReply> Tool = new("queue_preview");

    public static async Task<int> Main(string[] args)
    {
        using var bound = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        if (args is ["--server", var mode])
        {
            Action<McpObservation>? observe = mode == "observed"
                ? entry => Console.Error.WriteLine($"{entry.Stage} {entry.RequestId:N}")
                : null;
            await new McpStdioServer("Package smoke", "1.0", observe)
                .AddTool(Tool, async (request, token) =>
                {
                    if (request.Wait) await Task.Delay(5000, token);
                    return new PreviewReply { Accepted = request.Count };
                }, TimeSpan.FromSeconds(1))
                .RunAsync(bound.Token);
            return 0;
        }

        await ExerciseAsync(true, bound.Token);
        await ExerciseAsync(false, bound.Token);
        Console.WriteLine("PASS typed discovery and call, correlated timeout and cancellation, fresh unobserved connection");
        return 0;
    }

    private static async Task ExerciseAsync(bool observe, CancellationToken bound)
    {
        var start = new ProcessStartInfo
        {
            FileName = Path.ChangeExtension(Assembly.GetExecutingAssembly().Location, ".exe"),
            Arguments = observe ? "--server observed" : "--server silent",
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Server startup failed.");
        var server = new ConcurrentQueue<string>();
        var clientEvents = new ConcurrentQueue<McpObservation>();
        process.ErrorDataReceived += (_, args) => { if (args.Data != null) server.Enqueue(args.Data); };
        process.BeginErrorReadLine();
        var input = process.StandardInput.BaseStream;
        try
        {
            await using var client = await McpStdioClient.ConnectAsync(input, process.StandardOutput.BaseStream,
                observe ? clientEvents.Enqueue : null, bound);
            try
            {
                Check((await client.ListToolsAsync(bound)).Single() == Tool.Name, "Discovery");
                int count = observe ? 7 : 31;
                var reply = await client.CallAsync(Tool, new PreviewRequest { Count = count }, bound);
                Check(reply.Accepted == count, "Typed reply");
                if (observe)
                {
                    var pending = new PreviewRequest { Wait = true };
                    using var cancel = CancellationTokenSource.CreateLinkedTokenSource(bound);
                    var call = client.CallAsync(Tool, pending, cancel.Token);
                    var id = clientEvents.Last(e => e.Stage == "request_sent").RequestId;
                    Check(id.HasValue, "No request ID");
                    await WaitAsync($"execution_started {id:N}");
                    cancel.Cancel();
                    try
                    {
                        await call;
                        throw new InvalidOperationException("Cancellation ignored.");
                    }
                    catch (OperationCanceledException) when (!bound.IsCancellationRequested) { }
                    await WaitAsync($"execution_cancelled {id:N}");
                    Check(clientEvents.Any(e => e.Stage == "caller_cancelled" && e.RequestId == id), "Cancellation");
                    try
                    {
                        await client.CallAsync(Tool, pending, bound);
                        throw new InvalidOperationException("Deadline ignored.");
                    }
                    catch (McpException)
                    {
                        var failure = clientEvents.Single(e => e.Stage == "request_failed");
                        Check(failure.RequestId.HasValue && failure.RequestId != id, "Timeout ID");
                        await WaitAsync($"tool_timeout {failure.RequestId:N}");
                    }

                    // The application owns the child process and signals EOF before session disposal.
                    input.Dispose();
                    await Task.WhenAll(client.DisposeAsync().AsTask(), client.DisposeAsync().AsTask());
                    int closed = clientEvents.Count;
                    try
                    {
                        await client.CallAsync(Tool, new PreviewRequest(), bound);
                        throw new InvalidOperationException("Call accepted after disposal.");
                    }
                    catch (ObjectDisposedException) { }
                    try
                    {
                        await client.ListToolsAsync(bound);
                        throw new InvalidOperationException("Discovery accepted after disposal.");
                    }
                    catch (ObjectDisposedException) { }
                    Check(clientEvents.Count == closed && clientEvents.Last().Stage == "transport_closed" &&
                        clientEvents.Count(item => item.Stage == "transport_closed") == 1,
                        "No calls or observations after client disposal");
                }
            }
            finally { input.Dispose(); }
        }
        finally
        {
            input.Dispose();
            if (!process.WaitForExit(3000))
            {
                process.Kill();
                process.WaitForExit(3000);
                throw new TimeoutException("The run-owned child did not exit after EOF.");
            }
            process.WaitForExit();
            if (process.ExitCode != 0)
                throw new InvalidOperationException("Child failed. " + string.Join(Environment.NewLine, server));
        }
        if (!observe) Check(server.IsEmpty && clientEvents.IsEmpty, "Unexpected observation");
        else
        {
            var completed = clientEvents.Single(e => e.Stage == "reply_received");
            Check(completed.Duration.HasValue && completed.RequestId.HasValue &&
                server.Contains($"execution_completed {completed.RequestId:N}"), "Completion correlation");
        }

        async Task WaitAsync(string value)
        {
            while (!server.Contains(value))
                await Task.Delay(10, bound);
        }
    }

    private static void Check(bool passed, string check)
    {
        if (!passed) throw new InvalidOperationException(check + " failed.");
    }
}
