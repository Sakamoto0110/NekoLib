using System.ComponentModel;
using CatalogLibrary;
using NekoLib.Mcp;

internal sealed class Lookup
{
    public string? Code { get; set; }
    public bool Wait { get; set; }
}

internal sealed class ProductService(int offset)
{
    [McpTool("get_product")]
    [McpDescription("Find a synthetic product.")]
    [Description("Ignored component metadata.")]
    [McpTimeout(5000)]
    public async Task<Reply> Get(Request request, CancellationToken token)
    {
        if (request.Wait) await Task.Delay(1500, token);
        return new Reply { Value = offset + request.Value };
    }

    [McpTool("original_lookup")]
    [McpDescription("Overridden by the application.")]
    [McpTimeout(100)]
    public async Task<Reply> Get(Lookup request, CancellationToken token)
    {
        if (request.Wait) await Task.Delay(1500, token);
        return new Reply { Value = offset + (request.Code?.Length ?? 0) };
    }

    public Task<Reply> Unmarked(Request request, CancellationToken token) =>
        throw new InvalidOperationException("Unmarked method was called.");
}

internal static class Utilities
{
    [McpTool]
    [McpDescription("Cleared in the bootstrap.")]
    public static Task<Reply> @event(Request request, CancellationToken token) =>
        Task.FromResult(new Reply { Value = -request.Value });
}
