namespace NekoLib.Mcp;

/// <summary>Marks a method for tool discovery by catalog or assembly scan.</summary>
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class McpToolAttribute : Attribute
{
    /// <summary>Uses the method name as the tool's default wire name.</summary>
    public McpToolAttribute()
    {
    }

    /// <summary>Specifies the tool's wire name.</summary>
    public McpToolAttribute(string name)
    {
        Name = name ?? throw new ArgumentNullException(nameof(name));
    }

    /// <summary>Gets the declared wire name, if specified.</summary>
    public string? Name { get; }
}

/// <summary>Declares a tool's cooperative execution budget in milliseconds.</summary>
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class McpTimeoutAttribute : Attribute
{
    /// <summary>Specifies an execution budget, excluding time spent in the queue.</summary>
    public McpTimeoutAttribute(int milliseconds)
    {
        Milliseconds = milliseconds;
    }

    /// <summary>Gets the declared execution budget in milliseconds.</summary>
    public int Milliseconds { get; }
}

/// <summary>Declares the description advertised for an MCP tool.</summary>
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class McpDescriptionAttribute : Attribute
{
    /// <summary>Specifies the tool's public discovery description.</summary>
    public McpDescriptionAttribute(string description)
    {
        Description = description ?? throw new ArgumentNullException(nameof(description));
    }

    /// <summary>Gets the declared discovery description.</summary>
    public string Description { get; }
}
