using System.Diagnostics;
using System.Text.Json.Nodes;

namespace NekoLib.Mcp;

/// <summary>A local timing observation without arguments, replies or exception details.</summary>
public sealed class McpObservation
{
    internal McpObservation(string stage, Guid? requestId, TimeSpan? duration)
    {
        Stage = stage;
        RequestId = requestId;
        Duration = duration;
    }

    /// <summary>Gets the lifecycle stage recorded by this endpoint.</summary>
    public string Stage { get; }

    /// <summary>Gets the optional cross-endpoint request identifier.</summary>
    public Guid? RequestId { get; }

    /// <summary>Gets elapsed time since the preceding measured stage on this endpoint.</summary>
    public TimeSpan? Duration { get; }
}

internal sealed class McpTrace(Action<McpObservation> observer)
{
    internal const string Key = "org.nekolib/correlation";

    internal static Guid? ReadId(JsonObject? meta) =>
        meta?[Key] is JsonValue value && value.TryGetValue<string>(out var text) &&
        Guid.TryParseExact(text, "N", out var id) ? id : null;

    internal long Record(string stage, Guid? id = null, long? since = null)
    {
        var now = Stopwatch.GetTimestamp();
        try
        {
            observer(new McpObservation(stage, id, since.HasValue
                ? TimeSpan.FromSeconds((now - since.Value) / (double)Stopwatch.Frequency)
                : null));
        }
        catch (Exception)
        {
            // Observers cannot turn a completed tool call into a failure.
        }
        return now;
    }
}
