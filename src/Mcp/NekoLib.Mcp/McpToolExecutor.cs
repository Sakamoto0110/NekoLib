using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace NekoLib.Mcp;

/// <summary>
/// A fixed set of bound tools. Reusing this executor across endpoints shares service
/// instances and serializes calls to each tool, while observers stay endpoint-local.
/// </summary>
public sealed class McpToolExecutor
{
    internal delegate McpServerTool Binding(McpTrace? trace);
    private readonly Binding[] bindings;

    internal McpToolExecutor(IEnumerable<Binding> bindings) => this.bindings = bindings.ToArray();

    // Each endpoint gets a fresh SDK wrapper. Only the execution slot and handler are shared.
    internal IReadOnlyList<McpServerTool> BindTools(McpTrace? trace) =>
        Array.ConvertAll(bindings, bind => bind(trace));

    internal static Binding CreateBinding<TRequest, TReply>(McpTool<TRequest, TReply> tool,
        Func<TRequest, CancellationToken, Task<TReply>> handler, TimeSpan timeout, string? description)
        where TRequest : class where TReply : class
    {
        var slot = new ToolSlot<TRequest, TReply>(handler, timeout);
        return trace =>
        {
            Task<TReply> InvokeAsync(TRequest request, RequestContext<CallToolRequestParams> context,
                CancellationToken cancellation) =>
                slot.ExecuteAsync(request, cancellation, trace, trace == null ? null : McpTrace.ReadId(context.Params?.Meta));

            return McpServerTool.Create(InvokeAsync, new McpServerToolCreateOptions
            {
                Name = tool.Name,
                Description = description,
                UseStructuredContent = true
            });
        };
    }

    private sealed class ToolSlot<TRequest, TReply>(
        Func<TRequest, CancellationToken, Task<TReply>> handler, TimeSpan timeout)
    {
        private readonly SemaphoreSlim lane = new(1, 1);

        internal async Task<TReply> ExecuteAsync(TRequest request, CancellationToken cancellation,
            McpTrace? trace, Guid? id)
        {
            var queued = trace?.Record("queued", id);
            try
            {
                await lane.WaitAsync(cancellation).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                trace?.Record("queue_cancelled", id, queued);
                throw;
            }

            try
            {
                var start = trace?.Record("execution_started", id, queued);
                using var execution = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                execution.CancelAfter(timeout);
                try
                {
                    execution.Token.ThrowIfCancellationRequested();
                    var reply = await handler(request, execution.Token).ConfigureAwait(false);
                    execution.Token.ThrowIfCancellationRequested();
                    trace?.Record("execution_completed", id, start);
                    return reply;
                }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
                {
                    trace?.Record("execution_cancelled", id, start);
                    throw;
                }
                catch (OperationCanceledException) when (execution.IsCancellationRequested)
                {
                    trace?.Record("tool_timeout", id, start);
                    throw new McpException("Tool execution deadline exceeded.");
                }
                catch
                {
                    trace?.Record("execution_failed", id, start);
                    throw;
                }
            }
            finally
            {
                lane.Release();
            }
        }
    }
}
