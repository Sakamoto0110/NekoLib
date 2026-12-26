using System.Runtime.InteropServices;
using System.Text.Json;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace NekoLib.RuntimeTests.Mcp;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        try
        {
            if (args is ["--server", var session, var observation] &&
                Guid.TryParseExact(session, "N", out _) && observation is "on" or "off")
            {
                await RunServerAsync(session, observation == "on").ConfigureAwait(false);
                return 0;
            }

            if (args.Length != 0 && args is not ["--observe"])
                throw new QualificationException("Usage: BridgeQualification [--observe]");

            Console.WriteLine(RuntimeInformation.FrameworkDescription);
            using var bound = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await new BridgeScenario().RunAsync(args.Length == 1, bound.Token).ConfigureAwait(false);
            return 0;
        }
        catch (QualificationException failure)
        {
            Console.Error.WriteLine(failure.Message);
            return 1;
        }
        catch (Exception failure)
        {
            // SDK exceptions can contain wire data. Keep the qualification output payload-free.
            Console.Error.WriteLine($"Unexpected qualification failure ({failure.GetType().Name}).");
            return 1;
        }
    }

    private static async Task RunServerAsync(string session, bool observe)
    {
        BridgeTrace? trace = observe
            ? new BridgeTrace("server", session, entry => Console.Error.WriteLine(JsonSerializer.Serialize(entry)))
            : null;
        using var queue = new QueueTool(trace);
        var tool = McpServerTool.Create(queue.PreviewAsync, new McpServerToolCreateOptions
        {
            Name = QueueTool.Name,
            Description = "Preview the number of synthetic queue entries that would be accepted.",
            UseStructuredContent = true
        });
        var options = new McpServerOptions
        {
            ServerInfo = new Implementation { Name = "NekoLib Bridge Qualification", Version = "1.0" },
            ToolCollection = [tool]
        };

        await using var server = McpServer.Create(new StdioServerTransport(options), options);
        trace?.Record("transport_open");
        try
        {
            await server.RunAsync().ConfigureAwait(false);
        }
        finally
        {
            trace?.Record("transport_closed");
        }
    }
}

internal sealed class QualificationException(string message) : Exception(message);
