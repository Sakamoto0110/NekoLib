using NekoLib.Data.Query;

namespace NekoLib.RuntimeTests.Data;

internal sealed class QueryObservation
{
    private readonly Action<DbQueryEventArgs>? dispatchConsumer;
    private readonly Action<DbQuerySuccessEventArgs>? successConsumer;
    private bool payloadExposed;

    internal QueryObservation(QueryExecutionContext context, ObservationMode mode)
    {
        if (mode == ObservationMode.Disabled)
            return;

        if (mode == ObservationMode.Active)
        {
            dispatchConsumer = entry =>
            {
                Dispatches++;
                payloadExposed |= entry.RawSqlQuery != "[SQL redacted]";
            };
            successConsumer = entry =>
            {
                Successes++;
                payloadExposed |= entry.RawSqlQuery != "[SQL redacted]" || entry.Result is not null;
            };
        }

        context.OnSqlDispatch += ForwardDispatch;
        context.OnSuccess += ForwardSuccess;
    }

    internal int Dispatches { get; private set; }
    internal int Successes { get; private set; }

    internal void Reset()
    {
        Dispatches = 0;
        Successes = 0;
        payloadExposed = false;
    }

    internal void Verify(int expected)
    {
        if (Dispatches != expected || Successes != expected || payloadExposed)
            throw new InvalidOperationException("Diagnostic delivery or default redaction did not match the workload.");
    }

    private void ForwardDispatch(DbQueryEventArgs entry) => dispatchConsumer?.Invoke(entry);

    private void ForwardSuccess(DbQuerySuccessEventArgs entry) => successConsumer?.Invoke(entry);
}
