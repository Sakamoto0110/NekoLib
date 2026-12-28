using NekoLib.Http.Contracts;
using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace NekoLib.Http.Tests.Contracts;

public sealed class HttpContractTests
{
    private sealed class Edit
    {
        public string Id { get; set; }
        public long Count { get; set; }
        public string Filter { get; set; }
        public Body Payload { get; set; }
        public int ReadOnly => 0;
    }

    private sealed class Body
    {
        public string Title { get; set; }
    }

    private static HttpContract<Edit, HttpNoContent> Contract() =>
        new("edit", HttpMethod.Post, "/products/{id}",
            HttpBinding.Route(nameof(Edit.Id), "id"),
            HttpBinding.Query(nameof(Edit.Filter), "q"),
            HttpBinding.Query(nameof(Edit.Count), "count"),
            HttpBinding.Body(nameof(Edit.Payload)));

    [Fact]
    public async Task OnlyTheBodyProjectionIsSerializedAndScalarsAreEscaped()
    {
        var contract = Contract();
        Assert.Equal(typeof(Body), contract.BodyType);
        var catalog = HttpApiCatalog.Create(b => b.Register(contract.Endpoint));
        Assert.Same(contract.Endpoint, catalog.Get("edit"));
        using var http = new HttpClient(new InspectRequest()) { BaseAddress = new Uri("http://example.test/api/") };
        var api = new HttpApiClient(http, catalog);
        var result = await api.SendAsync(contract.Endpoint, new Edit
        {
            Id = "tea #1",
            Filter = "x & /+",
            Count = -2,
            Payload = new Body { Title = "item" }
        });
        Assert.Same(HttpNoContent.Value, result.RequireValue());
    }

    [Theory]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("%2F")]
    [InlineData(" ")]
    public async Task AmbiguousRouteValueIsRejectedBeforeSendingAndBinding(string id)
    {
        var contract = Contract();
        using var http = new HttpClient(new InspectRequest()) { BaseAddress = new Uri("http://example.test/") };
        var api = new HttpApiClient(http, HttpApiCatalog.Create(b => b.Register(contract.Endpoint)));
        await Assert.ThrowsAsync<FormatException>(() => api.SendAsync(contract.Endpoint,
            new Edit { Id = id, Count = 1, Filter = "x", Payload = new Body() }));
        Assert.Throws<FormatException>(() => contract.Bind(_ => id, _ => "1", new Body()));
    }

    [Fact]
    public void NumericQueryCannotContainANullTerminator()
    {
        Assert.Throws<FormatException>(() => Contract().Bind(_ => "tea",
            name => name == "q" ? "tea" : "123\0", new Body()));
    }

    [Fact]
    public void BindingRejectsMissingOrMalformedValues()
    {
        var contract = Contract();
        var payload = new Body();
        var result = contract.Bind(_ => "42", name => name == "q" ? "a" : "-20", payload);
        Assert.Equal("42", result.Id);
        Assert.Equal(-20, result.Count);
        Assert.Equal("a", result.Filter);
        Assert.Same(payload, result.Payload);
        Assert.Throws<FormatException>(() => contract.Bind(_ => "1", _ => null, payload));
        Assert.Throws<FormatException>(() => contract.Bind(_ => "1", _ => "9223372036854775808", payload));
        Assert.Throws<FormatException>(() => contract.Bind(_ => "1", _ => "1", null));
        Assert.Throws<FormatException>(() => contract.Bind(_ => "1", _ => "1", new object()));
    }

    [Theory]
    [InlineData("https://example.test/products/{id}")]
    [InlineData("//products/{id}")]
    [InlineData("/../{id}")]
    [InlineData("/products/{id?}")]
    [InlineData("/products/{id}/{ID}")]
    [InlineData("/products/{id}?x=y")]
    [InlineData("/products/{id}/{extra}")]
    [InlineData("/products/{other}")]
    public void UnsupportedOrUnmatchedPatternsAreRejected(string path)
    {
        Assert.Throws<ArgumentException>(() => new HttpContract<Edit, string>("invalid", HttpMethod.Get, path,
            HttpBinding.Route(nameof(Edit.Id), "id")));
    }

    [Fact]
    public void DeclarationRejectsAmbiguousSourcesAndUnsupportedProperties()
    {
        void Invalid(params HttpBinding[] bindings) => Assert.Throws<ArgumentException>(
            () => new HttpContract<Edit, string>("invalid", HttpMethod.Post, "/products", bindings));

        Invalid(HttpBinding.Body(nameof(Edit.Id)), HttpBinding.Body(nameof(Edit.Payload)));
        Invalid(HttpBinding.Query(nameof(Edit.Id), "k"), HttpBinding.Query(nameof(Edit.Count), "K"));
        Invalid(HttpBinding.Query(nameof(Edit.Id), "k"), HttpBinding.Body(nameof(Edit.Id)));
        Invalid(HttpBinding.Query(nameof(Edit.Payload), "k"));
        Invalid(HttpBinding.Query(nameof(Edit.ReadOnly), "k"));
        Invalid(HttpBinding.Query("unknown", "k"));
        Assert.Throws<ArgumentException>(() => new HttpContract<Edit, string>("invalid", HttpMethod.Get,
            "/products", HttpBinding.Body(nameof(Edit.Payload))));
    }

    private sealed class InspectRequest : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("/api/products/tea%20%231?q=x%20%26%20%2F%2B&count=-2", request.RequestUri.PathAndQuery);
            Assert.Equal("{\"Title\":\"item\"}", await request.Content.ReadAsStringAsync());
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }
    }
}
