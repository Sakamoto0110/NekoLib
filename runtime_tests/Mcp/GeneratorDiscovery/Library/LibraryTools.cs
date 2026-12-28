using System.ComponentModel;
using NekoLib.Mcp;
using NekoLib.Mcp.Generated;

namespace CatalogLibrary;

public static class LibraryTools
{
    public static void Register(McpToolConfigurator tools) => AppTools.Register(tools);

    internal sealed class Counter
    {
        private int count;

        [McpTool]
        [Description("Standard descriptions must not leak into MCP metadata.")]
        public Task<Reply> First(Request request, CancellationToken token) =>
            Task.FromResult(new Reply { Value = request.Value + ++count });

        [McpTool("next")]
        public Task<Reply> Next(Request request, CancellationToken token) =>
            Task.FromResult(new Reply { Value = request.Value + ++count });
    }
}

public sealed class Request
{
    public int Value { get; set; }
    public bool Wait { get; set; }
}

public sealed class Reply
{
    public int Value { get; set; }
}
