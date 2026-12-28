using System.Reflection;
using System.Runtime.ExceptionServices;
using Binding = NekoLib.Mcp.McpToolExecutor.Binding;

namespace NekoLib.Mcp;

/// <summary>
/// Collects manual and discovered tools on one thread. Build once to bind the tools
/// to an executor before attaching any transport.
/// </summary>
public sealed class McpToolRegistry
{
    private static readonly MethodInfo BindTool = typeof(McpToolRegistry)
        .GetMethod(nameof(CreateDiscoveredTool), BindingFlags.Static | BindingFlags.NonPublic)!;

    private readonly Dictionary<string, Binding> manual = new(StringComparer.Ordinal);
    private readonly HashSet<Assembly> toolAssemblies = new();
    private readonly McpToolConfigurator toolConfiguration = new();

    /// <summary>Queues an assembly for marked tool discovery before the server starts.</summary>
    public McpToolRegistry RegisterToolsFromAssembly(Assembly assembly)
    {
        toolConfiguration.EnsureMutable();
        if (assembly == null) throw new ArgumentNullException(nameof(assembly));
        toolAssemblies.Add(assembly);
        return this;
    }

    /// <summary>Queues the marker type's assembly for marked tool discovery.</summary>
    public McpToolRegistry RegisterToolsFromAssembly<TMarker>() =>
        RegisterToolsFromAssembly(typeof(TMarker).Assembly);

    /// <summary>Overrides discovered tool metadata and supplies consumer-owned instance targets.</summary>
    public McpToolRegistry ConfigureTools(Action<McpToolConfigurator> configure)
    {
        toolConfiguration.EnsureMutable();
        if (configure == null) throw new ArgumentNullException(nameof(configure));
        configure(toolConfiguration);
        return this;
    }

    /// <summary>Registers a tool before startup. Calls to the same tool execute serially.</summary>
    /// <param name="tool">Contract shared with the client.</param>
    /// <param name="handler">Handler that observes caller cancellation and the execution deadline.</param>
    /// <param name="timeout">Positive cooperative execution budget, excluding queue time.</param>
    /// <param name="description">Optional public description for discovery.</param>
    /// <returns>This registry for chaining.</returns>
    public McpToolRegistry AddTool<TRequest, TReply>(McpTool<TRequest, TReply> tool,
        Func<TRequest, CancellationToken, Task<TReply>> handler, TimeSpan timeout, string? description = null)
        where TRequest : class where TReply : class
    {
        toolConfiguration.EnsureMutable();
        if (tool == null) throw new ArgumentNullException(nameof(tool));
        if (handler == null) throw new ArgumentNullException(nameof(handler));
        if (!IsValidTimeout(timeout))
            throw new ArgumentOutOfRangeException(nameof(timeout));

        if (manual.ContainsKey(tool.Name))
            throw new InvalidOperationException($"Duplicate MCP tool name '{tool.Name}'.");

        manual.Add(tool.Name, McpToolExecutor.CreateBinding(tool, handler, timeout, description));
        return this;
    }

    private static bool IsValidTimeout(TimeSpan timeout) =>
        timeout.TotalMilliseconds >= 1 && timeout.TotalMilliseconds <= int.MaxValue;

    /// <summary>
    /// Validates names, signatures, metadata and service bindings. A successful build
    /// freezes this registry and its configuration. The caller owns supplied instances.
    /// </summary>
    public McpToolExecutor Build()
    {
        toolConfiguration.EnsureMutable();
        toolConfiguration.IsFrozen = true;
        try
        {
            return new McpToolExecutor(manual.Values.Concat(BuildDiscoveredTools()));
        }
        catch
        {
            toolConfiguration.IsFrozen = false;
            throw;
        }
    }

    private IReadOnlyList<Binding> BuildDiscoveredTools()
    {
        var methods = new HashSet<MethodInfo>(toolConfiguration.IncludedMethods);
        foreach (var assembly in toolAssemblies)
        {
            foreach (var type in ReadAssemblyTypes(assembly))
                methods.UnionWith(type.GetMethods(McpToolConfigurator.DeclaredMethods).Where(McpToolConfigurator.IsMarked));
        }

        foreach (var method in toolConfiguration.ConfiguredMethods)
        {
            if (!methods.Contains(method))
                throw new InvalidOperationException($"Configured MCP tool '{MethodLabel(method)}' was not discovered.");
        }

        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in manual.Keys)
            names.Add(name, "an AddTool registration");

        var registrations = new List<(MethodInfo Method, McpToolMetadataBuilder Metadata)>();
        foreach (var method in methods)
        {
            ValidateSignature(method);
            var metadata = toolConfiguration.GetMetadata(method);
            if (string.IsNullOrWhiteSpace(metadata.Name))
                throw new InvalidOperationException($"MCP tool '{MethodLabel(method)}' requires a wire name.");
            if (names.TryGetValue(metadata.Name, out var existing))
                throw new InvalidOperationException(
                    $"Duplicate MCP tool name '{metadata.Name}' on '{MethodLabel(method)}' and {existing}.");
            names.Add(metadata.Name, $"'{MethodLabel(method)}'");
            if (!IsValidTimeout(metadata.Timeout))
                throw new InvalidOperationException(
                    $"MCP tool '{MethodLabel(method)}' requires an execution timeout of 1 to {int.MaxValue} milliseconds.");

            registrations.Add((method, metadata));
        }

        // Validate all required targets before running any consumer constructor.
        // A missing instance can then be supplied and the same registry retried.
        foreach (var (method, _) in registrations)
        {
            var type = method.DeclaringType!;
            if (!method.IsStatic && !toolConfiguration.TryGetInstance(type, out _) &&
                (type.IsAbstract || type.GetConstructor(Type.EmptyTypes) == null))
                throw new InvalidOperationException(
                    $"MCP tool '{MethodLabel(method)}' needs an instance. Supply one with ConfigureTools(tools => tools.UseInstance(instance)).");
        }

        var instances = new Dictionary<Type, object>();
        var discovered = new List<Binding>(registrations.Count);
        foreach (var (method, metadata) in registrations)
        {
            var type = method.DeclaringType!;
            object? target = null;
            if (!method.IsStatic && !toolConfiguration.TryGetInstance(type, out target) &&
                !instances.TryGetValue(type, out target))
            {
                target = Activator.CreateInstance(type)!;
                instances.Add(type, target);
            }

            var request = method.GetParameters()[0].ParameterType;
            var reply = method.ReturnType.GetGenericArguments()[0];
            try
            {
                discovered.Add((Binding)BindTool.MakeGenericMethod(request, reply)
                    .Invoke(null, [method, target, metadata])!);
            }
            catch (TargetInvocationException error) when (error.InnerException != null)
            {
                ExceptionDispatchInfo.Capture(error.InnerException).Throw();
                throw;
            }
        }

        return discovered;
    }

    private static Binding CreateDiscoveredTool<TRequest, TReply>(
        MethodInfo method, object? target, McpToolMetadataBuilder metadata)
        where TRequest : class where TReply : class
    {
        var signature = typeof(Func<TRequest, CancellationToken, Task<TReply>>);
        var handler = (Func<TRequest, CancellationToken, Task<TReply>>)(method.IsStatic
            ? method.CreateDelegate(signature)
            : method.CreateDelegate(signature, target));
        return McpToolExecutor.CreateBinding(new McpTool<TRequest, TReply>(metadata.Name), handler, metadata.Timeout, metadata.Description);
    }

    private static void ValidateSignature(MethodInfo method)
    {
        var parameters = method.GetParameters();
        var result = method.ReturnType;
        if (!method.IsPublic || method.IsAbstract || method.ContainsGenericParameters ||
            (method.CallingConvention & CallingConventions.VarArgs) != 0 ||
            parameters.Length != 2 || !IsDtoType(parameters[0].ParameterType) ||
            parameters[1].ParameterType != typeof(CancellationToken) ||
            !result.IsGenericType || result.GetGenericTypeDefinition() != typeof(Task<>) ||
            !IsDtoType(result.GetGenericArguments()[0]))
        {
            throw new InvalidOperationException(
                $"Invalid MCP tool signature '{MethodLabel(method)}'. " +
                "Use a public, closed method returning Task<TReply> with (TRequest, CancellationToken) parameters and reference-type DTOs.");
        }
    }

    private static bool IsDtoType(Type type) => type.IsClass && !type.IsAbstract &&
        type != typeof(string) && !type.IsArray && !typeof(Delegate).IsAssignableFrom(type) &&
        !typeof(Task).IsAssignableFrom(type);

    private static Type[] ReadAssemblyTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException error)
        {
            throw new InvalidOperationException($"Could not discover MCP tools in assembly '{assembly.FullName}'.", error);
        }
    }

    private static string MethodLabel(MethodInfo method) => $"{method.DeclaringType?.FullName}.{method.Name}";
}
