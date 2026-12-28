using System.Reflection;

namespace NekoLib.Mcp;

/// <summary>Configures tool metadata and supplies instance targets before server startup.</summary>
public sealed class McpToolConfigurator
{
    internal const BindingFlags DeclaredMethods =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private readonly HashSet<MethodInfo> included = new();
    private readonly Dictionary<MethodInfo, McpToolMetadataBuilder> tools = new();
    private readonly Dictionary<Type, object> instances = new();

    internal McpToolConfigurator()
    {
    }

    internal bool IsFrozen { get; set; }

    internal void EnsureMutable()
    {
        if (IsFrozen) throw new InvalidOperationException("Configure tools before building the MCP registry.");
    }

    internal IEnumerable<MethodInfo> IncludedMethods => included;

    /// <summary>
    /// Includes a declared, marked method in discovery without scanning its assembly.
    /// Generated catalogs and assembly scans can include the same method safely.
    /// </summary>
    /// <typeparam name="TRequest">Exact CLR request type.</typeparam>
    /// <typeparam name="TReply">Exact CLR reply type inside the returned task.</typeparam>
    /// <param name="declaringType">Type declaring the method, including static classes.</param>
    /// <param name="methodName">CLR method name before wire-name overrides.</param>
    public McpToolConfigurator Include<TRequest, TReply>(Type declaringType, string methodName)
        where TRequest : class where TReply : class
    {
        EnsureMutable();
        if (declaringType == null) throw new ArgumentNullException(nameof(declaringType));
        if (string.IsNullOrWhiteSpace(methodName))
            throw new ArgumentException("A method name is required.", nameof(methodName));

        var matches = declaringType.GetMember(methodName, MemberTypes.Method, DeclaredMethods)
            .OfType<MethodInfo>()
            .Where(method => method.Name == methodName && !method.ContainsGenericParameters &&
                method.ReturnType == typeof(Task<TReply>) && IsMarked(method) &&
                method.GetParameters() is [var request, var cancellation] &&
                request.ParameterType == typeof(TRequest) && cancellation.ParameterType == typeof(CancellationToken))
            .ToArray();
        if (matches.Length != 1)
            throw new InvalidOperationException(
                $"Expected one marked MCP tool '{declaringType.FullName}.{methodName}' with the supplied signature.");
        included.Add(matches[0]);
        return this;
    }

    /// <summary>Overrides a marked method declared by the specified type.</summary>
    /// <exception cref="InvalidOperationException">The name does not identify exactly one marked method.</exception>
    public McpToolMetadataBuilder Tool<TService>(string methodName)
    {
        EnsureMutable();
        if (string.IsNullOrWhiteSpace(methodName))
            throw new ArgumentException("A method name is required.", nameof(methodName));

        var matches = typeof(TService).GetMethods(DeclaredMethods)
            .Where(method => method.Name == methodName && IsMarked(method)).ToArray();
        if (matches.Length != 1)
            throw new InvalidOperationException(
                $"Expected one marked method named '{methodName}' on '{typeof(TService).FullName}'. " +
                "Select a marked overload with Tool(MethodInfo).");

        return Tool(matches[0]);
    }

    /// <summary>Overrides an exact marked method, including a selected overload.</summary>
    public McpToolMetadataBuilder Tool(MethodInfo method)
    {
        EnsureMutable();
        if (method == null) throw new ArgumentNullException(nameof(method));
        if (!IsMarked(method))
            throw new ArgumentException($"Method '{method}' requires [McpTool].", nameof(method));

        // Reflection through a derived type produces a different ReflectedType.
        // Scans and generated catalogs both use the handle on the declaring type.
        if (method.DeclaringType is { } declaring && method.ReflectedType != declaring)
            method = (MethodInfo)MethodBase.GetMethodFromHandle(method.MethodHandle, declaring.TypeHandle)!;

        if (!tools.TryGetValue(method, out var builder))
        {
            builder = new McpToolMetadataBuilder(this, method);
            tools.Add(method, builder);
        }

        return builder;
    }

    /// <summary>Supplies a consumer-owned target for all discovered instance methods declared by this type.</summary>
    /// <returns>This configurator for chaining.</returns>
    public McpToolConfigurator UseInstance<TService>(TService instance) where TService : class
    {
        EnsureMutable();
        instances[typeof(TService)] = instance ?? throw new ArgumentNullException(nameof(instance));
        return this;
    }

    internal IEnumerable<MethodInfo> ConfiguredMethods => tools.Keys;

    internal McpToolMetadataBuilder GetMetadata(MethodInfo method) =>
        tools.TryGetValue(method, out var builder) ? builder : new McpToolMetadataBuilder(this, method);

    internal bool TryGetInstance(Type type, out object instance) => instances.TryGetValue(type, out instance!);

    internal static bool IsMarked(MethodInfo method) => method.IsDefined(typeof(McpToolAttribute), inherit: false);
}

/// <summary>Overrides individual discovery metadata properties after attribute defaults.</summary>
public sealed class McpToolMetadataBuilder
{
    private readonly McpToolConfigurator owner;

    internal McpToolMetadataBuilder(McpToolConfigurator owner, MethodInfo method)
    {
        this.owner = owner;
        Name = method.GetCustomAttribute<McpToolAttribute>(inherit: false)!.Name ?? method.Name;
        Description = method.GetCustomAttribute<McpDescriptionAttribute>(inherit: false)?.Description;
        var deadline = method.GetCustomAttribute<McpTimeoutAttribute>(inherit: false);
        Timeout = deadline == null ? TimeSpan.FromSeconds(30) : TimeSpan.FromMilliseconds(deadline.Milliseconds);
    }

    internal string Name { get; private set; }

    internal string? Description { get; private set; }

    internal TimeSpan Timeout { get; private set; }

    /// <summary>Overrides the tool's wire name.</summary>
    public McpToolMetadataBuilder WithName(string name)
    {
        owner.EnsureMutable();
        Name = name ?? throw new ArgumentNullException(nameof(name));
        return this;
    }

    /// <summary>Overrides the tool's discovery description. Null clears an attributed description.</summary>
    public McpToolMetadataBuilder WithDescription(string? description)
    {
        owner.EnsureMutable();
        Description = description;
        return this;
    }

    /// <summary>Overrides the cooperative execution budget, excluding queue time.</summary>
    public McpToolMetadataBuilder WithTimeout(TimeSpan timeout)
    {
        owner.EnsureMutable();
        Timeout = timeout;
        return this;
    }
}
