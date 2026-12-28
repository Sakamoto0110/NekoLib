using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using NekoLib.Mcp;

internal static class Program
{
    private static readonly McpTool<PreviewRequest, PreviewReply> Tool = new("queue_preview");

    public static async Task<int> Main(string[] args)
    {
        using var bound = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        if (args is ["--discovery-server", var childMode])
        {
            await ServeDiscoveryAsync(childMode, bound.Token);
            return 0;
        }

        await ExerciseInvalidRegistrationsAsync();
        ExerciseRegistryGuards();
        ExerciseInheritedRegistration();
        ExerciseBindingValidation();
        foreach (var mode in new[] { "reflection", "catalog", "mixed" })
            await ExerciseDiscoveryAsync(mode, bound.Token);
        return 0;
    }

    private static void ExerciseInheritedRegistration()
    {
        var inherited = typeof(InheritedService).GetMethod(nameof(InheritedService.DefaultName))!;
        new McpToolRegistry().ConfigureTools(tools =>
        {
            tools.Include<PreviewRequest, PreviewReply>(typeof(AutomaticallyCreatedService), inherited.Name);
            var first = tools.Tool(inherited).WithDescription("Inherited reflection handle");
            Check(ReferenceEquals(first, tools.Tool<AutomaticallyCreatedService>(inherited.Name)),
                "One metadata builder for an inherited MethodInfo and its declaration");
        }).Build();
        Console.WriteLine("PASS inherited reflection handles use the declared method");
    }

    private static void Check(bool passed, string check)
    {
        if (!passed) throw new InvalidOperationException(check + " failed.");
    }
    private static McpStdioServer CreateDiscoveryServer() =>
        new McpStdioServer("Discovery smoke", "1.0")
            .ConfigureTools(tools =>
            {
                tools.UseInstance(new ProductService(100));
                tools.Tool<ProductService>(nameof(ProductService.ManualDeadline))
                    .WithTimeout(TimeSpan.FromMilliseconds(100));
                tools.Tool<ProductService>(nameof(ProductService.AttributeDeadline))
                    .WithName("renamed_deadline").WithDescription("Manual discovery description.");
            })
            .RegisterToolsFromAssembly<ProductService>()
            .RegisterToolsFromAssembly(typeof(Program).Assembly)
            .RegisterToolsFromAssembly<AutomaticallyCreatedService>()
            .AddTool(Tool, (request, _) => Task.FromResult(new PreviewReply { Accepted = request.Count }),
                TimeSpan.FromSeconds(1), "Manual registration.");

    // The same shape as a generated catalog. This fixture requires no analyzer.
    private static void RegisterCatalog(McpToolConfigurator tools) => tools
        .Include<PreviewRequest, PreviewReply>(typeof(ProductService), nameof(ProductService.GetProduct))
        .Include<PreviewRequest, PreviewReply>(typeof(ProductService), nameof(ProductService.ManualDeadline))
        .Include<PreviewRequest, PreviewReply>(typeof(ProductService), nameof(ProductService.AttributeDeadline))
        .Include<PreviewRequest, PreviewReply>(typeof(AutomaticallyCreatedService), nameof(AutomaticallyCreatedService.DefaultName));

    private static void ExerciseRegistryGuards()
    {
        McpToolConfigurator? captured = null;
        McpToolMetadataBuilder? metadata = null;
        var registry = new McpToolRegistry().ConfigureTools(tools =>
        {
            captured = tools;
            metadata = tools.Tool<ProductService>(nameof(ProductService.GetProduct));
        });

        ExpectFailure(() => registry.Build(), "was not discovered");
        ExpectFailure(() => registry.ConfigureTools(tools =>
            tools.Include<PreviewRequest, PreviewReply>(typeof(ProductService), nameof(ProductService.Unmarked))), "Expected one");
        ExpectFailure(() => registry.ConfigureTools(tools =>
            tools.Include<PreviewReply, PreviewRequest>(typeof(ProductService), nameof(ProductService.GetProduct))), "Expected one");
        registry.ConfigureTools(RegisterCatalog);
        ExpectFailure(() => registry.Build(), "needs an instance");
        registry.ConfigureTools(tools => tools.UseInstance(new ProductService(7)));
        metadata!.WithName("DefaultName");
        ExpectFailure(() => registry.Build(), "Duplicate MCP tool name");
        metadata.WithName("defaultname"); // Final names are ordinal.
        var executor = registry.Build();
        ExpectFailure(() => registry.Build(), "before building");
        ExpectFailure(() => captured!.UseInstance(new ProductService(0)), "before building");
        ExpectFailure(() => metadata.WithName("changed"), "before building");
        ExpectFailure(() => registry.ConfigureTools(RegisterCatalog), "before building");
        ExpectFailure(() => registry.RegisterToolsFromAssembly<ProductService>(), "before building");
        var server = new McpStdioServer("Explicit", "1.0").UseExecutor(executor);
        ExpectFailure(() => server.UseExecutor(executor), "one executor");
        ExpectFailure(() => server.RegisterToolsFromAssembly<ProductService>(), "supplied executor");
        ExpectFailure(() => server.ConfigureTools(RegisterCatalog), "supplied executor");
        ExpectFailure(() => server.AddTool(Tool, (_, _) => Task.FromResult(new PreviewReply()),
            TimeSpan.FromSeconds(2)), "supplied executor");
        ExpectFailure(() => CreateDiscoveryServer().UseExecutor(executor), "one executor");
        Console.WriteLine("PASS exact inclusion, retry after validation failure, frozen registry and exclusive executor");
    }

    private static void ExerciseBindingValidation()
    {
        // A failed validation must not acquire an unrelated service on a discarded build.
        int before = AutomaticallyCreatedService.Created;
        var registry = new McpToolRegistry().ConfigureTools(tools => tools
            .Include<PreviewRequest, PreviewReply>(typeof(AutomaticallyCreatedService), nameof(AutomaticallyCreatedService.DefaultName))
            .Include<PreviewRequest, PreviewReply>(typeof(ProductService), nameof(ProductService.GetProduct)));
        ExpectFailure(() => registry.Build(), "needs an instance");
        Check(AutomaticallyCreatedService.Created == before, "No activation before validating all instance requirements");
        registry.ConfigureTools(tools => tools.UseInstance(new ProductService(1))).Build();
        Check(AutomaticallyCreatedService.Created == before + 1, "Single activation after fixing the registry");
        Console.WriteLine("PASS instance requirements checked before service activation");
    }

    private static McpStdioServer CreateCatalogServer(bool scan)
    {
        var registry = new McpToolRegistry().ConfigureTools(tools =>
        {
            tools.UseInstance(new ProductService(100));
            tools.Tool<ProductService>(nameof(ProductService.ManualDeadline))
                .WithTimeout(TimeSpan.FromMilliseconds(100));
        });
        if (scan) registry.RegisterToolsFromAssembly<ProductService>();
        registry.ConfigureTools(RegisterCatalog).ConfigureTools(RegisterCatalog)
            .ConfigureTools(tools => tools.Tool<ProductService>(nameof(ProductService.AttributeDeadline))
                .WithName("renamed_deadline").WithDescription("Manual discovery description."))
            .AddTool(Tool, (request, _) => Task.FromResult(new PreviewReply { Accepted = request.Count }),
                TimeSpan.FromSeconds(1), "Manual registration.");
        return new McpStdioServer("Catalog smoke", "1.0").UseExecutor(registry.Build());
    }

    private static async Task ServeDiscoveryAsync(string mode, CancellationToken bound)
    {
        var server = mode == "reflection" ? CreateDiscoveryServer() : CreateCatalogServer(mode == "mixed");
        var running = server.RunAsync(bound);
        ExpectFailure(() => server.ConfigureTools(_ => { }), "before starting");
        ExpectFailure(() => server.RegisterToolsFromAssembly<ProductService>(), "before starting");
        ExpectFailure(() => server.AddTool(Tool, (_, _) => Task.FromResult(new PreviewReply()),
            TimeSpan.FromSeconds(1)), "before starting");
        await running;
    }

    private static async Task ExerciseDiscoveryAsync(string mode, CancellationToken bound)
    {
        using var process = StartChild("--discovery-server " + mode);
        var stderr = process.StandardError.ReadToEndAsync();
        var input = process.StandardInput.BaseStream;
        try
        {
            await using var client = await McpClient.CreateAsync(
                new StreamClientTransport(input, process.StandardOutput.BaseStream), cancellationToken: bound);
            try
            {
                var tools = (await client.ListToolsAsync(cancellationToken: bound)).ToDictionary(tool => tool.Name);
                Check(tools.Count == 5 && tools.ContainsKey("get_product") && tools.ContainsKey("manual_deadline") &&
                      tools.ContainsKey("renamed_deadline") && tools.ContainsKey("DefaultName") &&
                      tools.ContainsKey("queue_preview"), "Marked tools, overlapping scans and manual registration");
                Check(tools["get_product"].Description == "Find a synthetic product." &&
                      tools["manual_deadline"].Description == "Deadline overridden by the host." &&
                      tools["renamed_deadline"].Description == "Manual discovery description." &&
                      tools["queue_preview"].Description == "Manual registration." &&
                      string.IsNullOrEmpty(tools["DefaultName"].Description), "MCP-only description and precedence");
                Check(tools["get_product"].JsonSchema.GetProperty("properties").TryGetProperty("request", out _),
                    "Typed request schema");

                await CheckReplyAsync("get_product", 7, 107);
                await CheckReplyAsync("queue_preview", 9, 9);
                await CheckReplyAsync("DefaultName", 10, 11);
                await CheckReplyAsync("DefaultName", 10, 12);
                await CheckDeadlineAsync("manual_deadline");
                await CheckDeadlineAsync("renamed_deadline");

                ValueTask<CallToolResult> InvokeAsync(string name, PreviewRequest request) =>
                    client.CallToolAsync(name, new Dictionary<string, object?> { ["request"] = request },
                        cancellationToken: bound);

                async Task CheckReplyAsync(string name, int count, int accepted)
                {
                    var result = await InvokeAsync(name, new PreviewRequest { Count = count });
                    var reply = result.StructuredContent?.Deserialize<PreviewReply>(McpJsonUtilities.DefaultOptions);
                    Check(result.IsError != true && reply?.Accepted == accepted, $"Typed reply from {name}");
                }

                async Task CheckDeadlineAsync(string name)
                {
                    var result = await InvokeAsync(name, new PreviewRequest { Wait = true });
                    Check(result.IsError == true && result.Content.OfType<TextContentBlock>()
                        .Any(block => block.Text.EndsWith("Tool execution deadline exceeded.", StringComparison.Ordinal)),
                        $"Cooperative deadline for {name}");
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
                throw new TimeoutException("The discovery child did not exit after EOF.");
            }

            var error = await stderr;
            Check(process.ExitCode == 0 && error.Length == 0, "Discovery child clean exit");
        }

        Console.WriteLine("PASS reflection discovery and stdio calls, static and instance targets, property precedence, " +
                          $"MCP-only description, overlapping scans, manual composition and startup guards ({mode})");
    }

    private static async Task ExerciseInvalidRegistrationsAsync()
    {
        await RejectBeforeTransportAsync(server => server.RegisterToolsFromAssembly<ProductService>(), "needs an instance");
        await RejectBeforeTransportAsync(server => server.ConfigureTools(tools =>
            tools.Tool<ProductService>(nameof(ProductService.GetProduct)).WithName("unscanned")), "was not discovered");
        await RejectBeforeTransportAsync(server => server.RegisterToolsFromAssembly<ProductService>()
            .ConfigureTools(tools => tools.Tool<ProductService>(nameof(ProductService.GetProduct))
                .WithTimeout(TimeSpan.Zero)), "requires an execution timeout");
        await RejectBeforeTransportAsync(server => server.RegisterToolsFromAssembly<ProductService>()
            .AddTool(new McpTool<PreviewRequest, PreviewReply>("get_product"), (_, _) => Task.FromResult(new PreviewReply()),
                TimeSpan.FromSeconds(1)), "Duplicate MCP tool name 'get_product'");
        await RejectBeforeTransportAsync(server => server.RegisterToolsFromAssembly(
            EmitTools(typeof(Task<int>), "invalid_reply")), "Invalid MCP tool signature");
        await RejectBeforeTransportAsync(server => server.RegisterToolsFromAssembly(
            EmitTools(typeof(Task<PreviewReply>), "duplicate", "duplicate")), "Duplicate MCP tool name 'duplicate'");

        var manual = new McpStdioServer("Duplicate manual registration", "1.0")
            .AddTool(Tool, (_, _) => Task.FromResult(new PreviewReply()), TimeSpan.FromSeconds(1));
        ExpectFailure(() => manual.AddTool(Tool, (_, _) => Task.FromResult(new PreviewReply()), TimeSpan.FromSeconds(1)),
            "Duplicate MCP tool name 'queue_preview'");
        Console.WriteLine("PASS pre-transport validation for invalid signatures, timeout, missing instance, " +
                          "unscanned override and name conflicts");
    }

    private static async Task RejectBeforeTransportAsync(Action<McpStdioServer> configure, string message)
    {
        var observed = new List<McpObservation>();
        var server = new McpStdioServer("Invalid discovery smoke", "1.0", observed.Add);
        configure(server);
        using var stopped = new CancellationTokenSource();
        stopped.Cancel();
        try
        {
            await server.RunAsync(stopped.Token);
        }
        catch (InvalidOperationException error) when (error.Message.Contains(message))
        {
            Check(observed.Count == 0, "Registry failure before transport");
            return;
        }

        throw new InvalidOperationException($"Expected pre-transport failure containing '{message}'.");
    }

    private static Assembly EmitTools(Type returnType, params string[] names)
    {
        var assembly = AssemblyBuilder.DefineDynamicAssembly(
            new AssemblyName("McpInvalidFixtures" + Guid.NewGuid().ToString("N")), AssemblyBuilderAccess.Run);
        var type = assembly.DefineDynamicModule("Fixtures").DefineType("MarkedMethods", TypeAttributes.Public);
        var marker = typeof(McpToolAttribute).GetConstructor([typeof(string)])!;
        for (int index = 0; index < names.Length; index++)
        {
            var method = type.DefineMethod($"Tool{index}", MethodAttributes.Public | MethodAttributes.Static,
                returnType, [typeof(PreviewRequest), typeof(CancellationToken)]);
            method.SetCustomAttribute(new CustomAttributeBuilder(marker, [names[index]]));
            var il = method.GetILGenerator();
            il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Ret);
        }

        return type.CreateType()!.Assembly;
    }

    private static void ExpectFailure(Action operation, string message)
    {
        try
        {
            operation();
        }
        catch (InvalidOperationException error) when (error.Message.Contains(message))
        {
            return;
        }

        throw new InvalidOperationException($"Expected failure containing '{message}'.");
    }

    private static Process StartChild(string arguments)
    {
        var start = new ProcessStartInfo
        {
            FileName = Path.ChangeExtension(Assembly.GetExecutingAssembly().Location, ".exe"),
            Arguments = arguments,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        return Process.Start(start) ?? throw new InvalidOperationException("Server startup failed.");
    }
}

internal sealed class ProductService(int offset)
{
    [McpTool("get_product")]
    [McpDescription("Find a synthetic product.")]
    [Description("Standard component description.")]
    [McpTimeout(5000)]
    public Task<PreviewReply> GetProduct(PreviewRequest request, CancellationToken token) =>
        Task.FromResult(new PreviewReply { Accepted = offset + request.Count });

    [McpTool("manual_deadline")]
    [McpDescription("Deadline overridden by the host.")]
    [McpTimeout(5000)]
    public static Task<PreviewReply> ManualDeadline(PreviewRequest request, CancellationToken token) =>
        WaitAsync(request, token);

    [McpTool("attribute_deadline")]
    [McpDescription("Attribute discovery description.")]
    [McpTimeout(100)]
    public static Task<PreviewReply> AttributeDeadline(PreviewRequest request, CancellationToken token) =>
        WaitAsync(request, token);

    public Task<PreviewReply> Unmarked(PreviewRequest request, CancellationToken token) =>
        throw new InvalidOperationException("An unmarked method was invoked.");

    private static async Task<PreviewReply> WaitAsync(PreviewRequest request, CancellationToken token)
    {
        if (request.Wait)
            await Task.Delay(TimeSpan.FromSeconds(2), token);
        return new PreviewReply { Accepted = request.Count };
    }
}

internal sealed class InheritedService : AutomaticallyCreatedService { }

internal class AutomaticallyCreatedService
{
    public static int Created { get; private set; }

    public AutomaticallyCreatedService() => Created++;
    private int calls;

    [McpTool]
    [Description("Standard description alone must not appear in MCP discovery.")]
    public Task<PreviewReply> DefaultName(PreviewRequest request, CancellationToken token) =>
        Task.FromResult(new PreviewReply { Accepted = request.Count + ++calls });
}

internal sealed class PreviewRequest
{
    public int Count { get; set; }
    public bool Wait { get; set; }
}

internal sealed class PreviewReply
{
    public int Accepted { get; set; }
}
