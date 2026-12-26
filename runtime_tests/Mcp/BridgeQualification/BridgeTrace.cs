using System.Diagnostics;
using System.Text.Json.Nodes;

namespace NekoLib.RuntimeTests.Mcp;

// This type is instantiated only when a local consumer is supplied.
internal sealed class BridgeTrace(string endpoint, string session, Action<TraceEvent> consumer)
{
    private readonly long origin = Stopwatch.GetTimestamp();

    internal long Record(string stage, string? request = null, long? since = null)
    {
        var now = Stopwatch.GetTimestamp();
        try
        {
            consumer(new TraceEvent
            {
                Endpoint = endpoint,
                Session = session,
                Request = request,
                Stage = stage,
                ElapsedMs = Milliseconds(now - origin),
                DurationMs = since.HasValue ? Milliseconds(now - since.Value) : null
            });
        }
        catch (Exception)
        {
            // Observation failure cannot change a tool outcome.
        }

        return now;
    }

    internal static string? ReadCorrelation(JsonObject? meta)
    {
        return meta?[QueueTool.CorrelationKey] is JsonValue value &&
               value.TryGetValue<string>(out var id) &&
               Guid.TryParseExact(id, "N", out var parsed)
            ? parsed.ToString("N")
            : null;
    }

    private static double Milliseconds(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
}

internal sealed class TraceEvent
{
    public string Endpoint { get; set; } = "";
    public string Session { get; set; } = "";
    public string? Request { get; set; }
    public string Stage { get; set; } = "";
    public double ElapsedMs { get; set; }
    public double? DurationMs { get; set; }
}
