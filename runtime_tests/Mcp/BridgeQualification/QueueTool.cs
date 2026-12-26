using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace NekoLib.RuntimeTests.Mcp;

internal sealed class QueueTool(BridgeTrace? trace) : IDisposable
{
    internal const string Name = "queue_preview";
    internal const string CorrelationKey = "org.nekolib.lab/correlation";
    internal const string DeadlineError = "Tool execution deadline exceeded.";
    private readonly SemaphoreSlim lane = new(1);

    internal async Task<QueueReply> PreviewAsync(
        QueueRequest request, RequestContext<CallToolRequestParams> context, CancellationToken cancellation)
    {
        if (request.Count < 0 || request.DelayMs is < 0 or > 10_000)
            throw new McpException("Invalid synthetic request.");

        var id = trace is null ? null : BridgeTrace.ReadCorrelation(context.Params?.Meta);
        var queuedAt = trace?.Record("queued", id) ?? 0;
        try
        {
            await lane.WaitAsync(cancellation).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            trace?.Record("queue_cancelled", id, queuedAt);
            throw;
        }

        try
        {
            var startedAt = trace?.Record("execution_started", id, queuedAt) ?? 0;
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            using var execution = CancellationTokenSource.CreateLinkedTokenSource(cancellation, deadline.Token);
            try
            {
                await Task.Delay(request.DelayMs, execution.Token).ConfigureAwait(false);
                trace?.Record("execution_completed", id, startedAt);
                return new QueueReply { Accepted = request.Count };
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                trace?.Record("execution_cancelled", id, startedAt);
                throw;
            }
            catch (OperationCanceledException) when (deadline.IsCancellationRequested)
            {
                trace?.Record("tool_timeout", id, startedAt);
                throw new McpException(DeadlineError);
            }
            catch
            {
                trace?.Record("execution_failed", id, startedAt);
                throw;
            }
        }
        finally
        {
            lane.Release();
        }
    }

    public void Dispose() => lane.Dispose();
}

internal sealed class QueueRequest
{
    public int Count { get; set; }
    public int DelayMs { get; set; }
}

internal sealed class QueueReply
{
    public int Accepted { get; set; }
}
