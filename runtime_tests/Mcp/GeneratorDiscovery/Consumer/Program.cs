using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using CatalogLibrary;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using NekoLib.Mcp;
using NekoLib.Mcp.Generated;

internal static class Program
{
    private static readonly McpTool<Request, Reply> Manual = new("manual");

    public static async Task Main(string[] args)
    {
        using var bound = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        CheckRuntime();
        if (args is ["--server", var scenario])
        {
            await CreateServer(scenario).RunAsync(bound.Token);
            CheckRuntime();
            return;
        }

        CheckRegistration();
        var baseline = await ExerciseAsync("reflection", bound.Token);
        foreach (var mode in new[] { "generated", "mixed", "split" })
        {
            var snapshot = await ExerciseAsync(mode, bound.Token);
            Check(baseline.SequenceEqual(snapshot), $"Protocol metadata differs in {mode}.");
        }
        CheckRuntime();
        Console.WriteLine("PASS generated, reflection, mixed and split STDIO catalogs, binding, overrides, collisions and runtime isolation");
    }

    private static void CheckRuntime()
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            var name = assembly.GetName().Name!;
            Check(name != "NekoLib.Mcp.Generators" && !name.StartsWith("Microsoft.CodeAnalysis", StringComparison.Ordinal),
                $"Unexpected compiler dependency loaded at runtime: {name}.");
        }
    }

    private static MethodInfo Overload(Type request) =>
        typeof(ProductService).GetMethod(nameof(ProductService.Get), [request, typeof(CancellationToken)])!;

    private static void Configure(McpToolConfigurator tools)
    {
        tools.UseInstance(new ProductService(100));
        tools.Tool(Overload(typeof(Request))).WithTimeout(TimeSpan.FromMilliseconds(100));
        tools.Tool(Overload(typeof(Lookup))).WithName("lookup").WithDescription("Lookup by code.");
        tools.Tool(typeof(Utilities).GetMethod(nameof(Utilities.@event))!).WithDescription(null);
    }

    private static Task<Reply> ManualHandler(Request request, CancellationToken token) =>
        Task.FromResult(new Reply { Value = request.Value });

    private static McpStdioServer CreateServer(string mode)
    {
        var server = new McpStdioServer("Catalog checks", "1.0");
        if (mode == "generated")
            return server.ConfigureTools(AppTools.Register).ConfigureTools(LibraryTools.Register)
                .ConfigureTools(Configure)
                .AddTool(Manual, ManualHandler, TimeSpan.FromSeconds(1), "Manual tool.");

        // Apply the same overrides before discovery and build a shared executor.
        var registry = new McpToolRegistry().ConfigureTools(Configure)
            .AddTool(Manual, ManualHandler, TimeSpan.FromSeconds(1), "Manual tool.")
            .RegisterToolsFromAssembly(typeof(LibraryTools).Assembly);
        if (mode != "split") registry.RegisterToolsFromAssembly<ProductService>();
        if (mode != "reflection") registry.ConfigureTools(AppTools.Register);
        if (mode == "mixed")
            registry.ConfigureTools(LibraryTools.Register).ConfigureTools(AppTools.Register);
        return server.UseExecutor(registry.Build());
    }

    private static void CheckRegistration()
    {
        // A catalog only includes its own assembly. Neither package auto-registers tools.
        new McpToolRegistry().ConfigureTools(LibraryTools.Register).Build();
        new McpToolRegistry().ConfigureTools(AppTools.Register).ConfigureTools(Configure)
            .AddTool(new McpTool<Request, Reply>("First"), ManualHandler, TimeSpan.FromSeconds(1)).Build();
        Reject(() => new McpToolRegistry().ConfigureTools(Configure).Build(), "was not discovered");
        Reject(() => new McpToolRegistry().ConfigureTools(AppTools.Register).Build(), "needs an instance");
        Reject(() => new McpToolRegistry().ConfigureTools(tools =>
            tools.Tool<ProductService>(nameof(ProductService.Get))), "Select a marked overload");
        Reject(() => new McpToolRegistry().ConfigureTools(AppTools.Register).ConfigureTools(Configure)
            .AddTool(new McpTool<Request, Reply>("lookup"), ManualHandler, TimeSpan.FromSeconds(1)).Build(),
            "Duplicate MCP tool name 'lookup'");

        var registry = new McpToolRegistry().ConfigureTools(AppTools.Register).ConfigureTools(LibraryTools.Register)
            .ConfigureTools(Configure).ConfigureTools(tools => tools.Tool(Overload(typeof(Lookup))).WithName("next"));
        Reject(() => registry.Build(), "Duplicate MCP tool name 'next'");
        registry.ConfigureTools(tools => tools.Tool(Overload(typeof(Lookup))).WithName("Next")).Build();

        static void Reject(Action action, string message)
        {
            try { action(); }
            catch (InvalidOperationException error) when (error.Message.Contains(message)) { return; }
            throw new InvalidOperationException($"Expected registry error containing '{message}'.");
        }
    }

    private static async Task<string[]> ExerciseAsync(string mode, CancellationToken token)
    {
        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = Path.ChangeExtension(Assembly.GetExecutingAssembly().Location, ".exe"),
            Arguments = "--server " + mode,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        }) ?? throw new InvalidOperationException("Cannot start the STDIO server.");
        var stderr = process.StandardError.ReadToEndAsync();
        var input = process.StandardInput.BaseStream;
        try
        {
            await using var client = await McpClient.CreateAsync(
                new StreamClientTransport(input, process.StandardOutput.BaseStream), cancellationToken: token);
            try
            {
                var tools = (await client.ListToolsAsync(cancellationToken: token)).ToDictionary(t => t.Name);
                Check(tools.Count == 6 && tools["get_product"].Description == "Find a synthetic product." &&
                      tools["lookup"].Description == "Lookup by code." && tools["manual"].Description == "Manual tool." &&
                      string.IsNullOrEmpty(tools["event"].Description) && string.IsNullOrEmpty(tools["First"].Description) &&
                      tools.ContainsKey("next"), $"Incorrect advertised names or descriptions in {mode}.");
                Check(tools["lookup"].JsonSchema.GetProperty("properties").TryGetProperty("request", out _) &&
                      tools["lookup"].JsonSchema.GetRawText() != tools["get_product"].JsonSchema.GetRawText(),
                    "Overloads must have distinct request schemas.");

                await ExpectReply("get_product", new Request { Value = 7 }, 107);
                await ExpectReply("lookup", new Lookup { Code = "ABC" }, 103);
                await ExpectReply("event", new Request { Value = 4 }, -4);
                await ExpectReply("First", new Request { Value = 10 }, 11);
                await ExpectReply("next", new Request { Value = 10 }, 12);
                await ExpectReply("manual", new Request { Value = 9 }, 9);
                await ExpectTimeout("get_product", new Request { Wait = true });
                await ExpectTimeout("lookup", new Lookup { Wait = true });

                return tools.Values.OrderBy(t => t.Name, StringComparer.Ordinal)
                    .Select(t => JsonSerializer.Serialize(t.ProtocolTool, McpJsonUtilities.DefaultOptions)).ToArray();

                ValueTask<CallToolResult> Invoke(string name, object request) =>
                    client.CallToolAsync(name, new Dictionary<string, object?> { ["request"] = request },
                        cancellationToken: token);

                async Task ExpectReply(string name, object request, int value)
                {
                    var result = await Invoke(name, request);
                    var reply = result.StructuredContent?.Deserialize<Reply>(McpJsonUtilities.DefaultOptions);
                    Check(result.IsError != true && reply?.Value == value, $"Incorrect {name} reply in {mode}.");
                }

                async Task ExpectTimeout(string name, object request)
                {
                    var result = await Invoke(name, request);
                    Check(result.IsError == true && result.Content.OfType<TextContentBlock>().Any(block =>
                        block.Text.EndsWith("Tool execution deadline exceeded.", StringComparison.Ordinal)),
                        $"Incorrect {name} deadline in {mode}.");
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
                throw new TimeoutException($"STDIO server did not exit after EOF in {mode}.");
            }
            var error = await stderr;
            Check(process.ExitCode == 0 && error.Length == 0, $"Child failed in {mode}: {error}");
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
