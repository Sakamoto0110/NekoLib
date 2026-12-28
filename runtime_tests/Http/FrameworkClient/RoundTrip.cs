using NekoLib.Http.Contracts;
using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace NekoLib.Http.RuntimeTests.Hosting;

// Compiled into both clients. The Framework executable has no server reference.
internal static class RoundTrip
{
    internal sealed class Lookup
    {
        public int Id { get; set; }
        public string Label { get; set; }
    }

    internal sealed class Scalars
    {
        public string Name { get; set; }
        public long Number { get; set; }
        public bool Enabled { get; set; }
        public Guid Key { get; set; }
        public string Filter { get; set; }
    }

    internal sealed class Edit
    {
        public int Id { get; set; }
        public Changes Body { get; set; }
    }

    internal sealed class Changes
    {
        public string Name { get; set; }
    }

    internal sealed class Product
    {
        public int Id { get; set; }
        public string Name { get; set; }
    }

    internal static readonly HttpContract<Lookup, Product> Get = new(
        "products.get", HttpMethod.Get, "/products/{id}",
        HttpBinding.Route(nameof(Lookup.Id), "id"),
        HttpBinding.Query(nameof(Lookup.Label), "label"));

    internal static readonly HttpContract<Scalars, Scalars> Echo = new(
        "scalars.echo", HttpMethod.Get, "/echo/{name}/{number}",
        HttpBinding.Route(nameof(Scalars.Name), "name"),
        HttpBinding.Route(nameof(Scalars.Number), "number"),
        HttpBinding.Query(nameof(Scalars.Enabled), "enabled"),
        HttpBinding.Query(nameof(Scalars.Key), "key"),
        HttpBinding.Query(nameof(Scalars.Filter), "filter"));

    internal static readonly HttpContract<Edit, Product> Post = new(
        "products.edit", HttpMethod.Post, "/products/{id}",
        HttpBinding.Route(nameof(Edit.Id), "id"),
        HttpBinding.Body(nameof(Edit.Body)));

    private static readonly HttpEndpoint<string> Feed =
        HttpEndpoint.Get<string>("events", RelativeUri.FromPathSegments("events"));

    internal static HttpClient CreateClient(int port, bool authorized = true)
    {
        var client = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
        {
            BaseAddress = new Uri($"http://127.0.0.1:{port}/"),
            Timeout = TimeSpan.FromSeconds(6)
        };
        if (authorized)
            client.DefaultRequestHeaders.Add("X-Test-Access", "allowed");
        return client;
    }

    internal static async Task RunAsync(int port)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var token = deadline.Token;
        using var transport = CreateClient(port);
        var catalog = HttpApiCatalog.Create(b => b.Register(Get.Endpoint).Register(Post.Endpoint)
            .Register(Echo.Endpoint).Register(Feed));
        var api = new HttpApiClient(transport, catalog);
        const string label = "a+b & ç/雪";
        var found = await api.SendAsync(Get.Endpoint, new Lookup { Id = 42, Label = label }, token);
        if (found.StatusCode != HttpStatusCode.OK || found.RequireValue().Id != 42 ||
            found.RequireValue().Name != label)
            throw new InvalidOperationException("GET round trip failed.");

        var input = new Scalars { Name = "tea #雪 +?", Number = long.MinValue, Enabled = true, Key = Guid.NewGuid(), Filter = "" };
        var echo = (await api.SendAsync(Echo.Endpoint, input, token)).RequireValue();
        if (echo.Name != input.Name || echo.Number != input.Number || echo.Enabled != input.Enabled ||
            echo.Key != input.Key || echo.Filter != input.Filter)
            throw new InvalidOperationException("Scalar round trip failed.");

        var edited = await api.SendAsync(Post.Endpoint, new Edit
        {
            Id = 73,
            Body = new Changes { Name = "Chá" }
        }, token);
        if (edited.StatusCode != HttpStatusCode.OK || edited.RequireValue().Id != 73 ||
            edited.RequireValue().Name != "Chá")
            throw new InvalidOperationException("POST round trip failed.");

        if (await transport.GetStringAsync("ordinary") != "plain")
            throw new InvalidOperationException("Consumer route failed.");

        using var response = await api.OpenStreamAsync(Feed, cancellationToken: token);
        using var reader = response.OpenEventStream();
        var first = await reader.ReadAsync();
        if (first == null || first.LastEventId != "7" || first.Type != "product" ||
            first.Data != "line one\n line two\n" || reader.RetryMilliseconds != 123)
            throw new InvalidOperationException("Incremental event round trip failed.");

        var pending = reader.ReadAsync();
        if (pending.IsCompleted)
            throw new InvalidOperationException("Publisher did not stay open.");
        deadline.Cancel();
        try
        {
            await pending;
            throw new InvalidOperationException("Pending event read ignored cancellation.");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }
}
