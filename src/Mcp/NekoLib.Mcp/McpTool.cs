namespace NekoLib.Mcp;

/// <summary>Shares the wire name and JSON object types of a tool between client and server.</summary>
/// <typeparam name="TRequest">The object sent under the request argument.</typeparam>
/// <typeparam name="TReply">The structured reply object.</typeparam>
public sealed class McpTool<TRequest, TReply> where TRequest : class where TReply : class
{
    /// <summary>Creates a tool contract with a nonempty protocol name.</summary>
    public McpTool(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("A tool name is required.", nameof(name));
        Name = name;
    }

    /// <summary>Gets the protocol name used for discovery and invocation.</summary>
    public string Name { get; }
}
