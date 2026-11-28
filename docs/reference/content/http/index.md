# NekoLib.Http for {{target}}

**Kind:** guide

**Lifecycle:** current

**Subject:** getting-started article that DocFX renders for each NekoLib.Http target in the HTML reference

NekoLib.Http gives an application one place to declare HTTP methods, relative routes, and request and response types. Declare endpoints as static readonly fields, register them in an immutable [HttpApiCatalog](xref:NekoLib.Http.HttpApiCatalog), and send them through an [HttpApiClient](xref:NekoLib.Http.HttpApiClient) wrapped around an `HttpClient` the application constructs and owns.

## Declare and send one endpoint

This example sends a typed request to an in-memory HTTP handler. It prints the request path and the three names returned as JSON.

<!-- targets: net481 -->
This console example uses top-level statements. For .NET Framework 4.8.1, set `<LangVersion>9.0</LangVersion>` or later in the project file.
<!-- /targets -->

```csharp
using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NekoLib.Http;

using var httpClient = new HttpClient(new SampleHandler())
{
    BaseAddress = new Uri("https://example.test/v1/")
};
var catalog = HttpApiCatalog.Create(builder => builder.Register(CatEndpoints.Search));
var api = new HttpApiClient(httpClient, catalog);
var response = await api.SendAsync(CatEndpoints.Search, 3, CancellationToken.None);
Console.WriteLine(string.Join(", ", response.RequireValue())); // Mochi, Luna, Pip

public static class CatEndpoints
{
    public static readonly HttpEndpoint<int, string[]> Search =
        HttpEndpoint.Get<int, string[]>("cats.search", limit =>
            RelativeUriBuilder.Create("cats", "search").AddQuery("limit", limit).Build());
}

internal sealed class SampleHandler : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Console.WriteLine(request.RequestUri?.PathAndQuery); // /v1/cats/search?limit=3
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("[\"Mochi\",\"Luna\",\"Pip\"]", Encoding.UTF8, "application/json")
        });
    }
}
```

The client never disposes the `HttpClient`, adds credentials or retries. A non-success status is returned with its body instead of being thrown. Responses are buffered under a bound of 1 MiB by default, and a larger body throws instead of being truncated. Registration matches endpoints by name, but sending matches by object identity, so keep endpoints in static fields.

## Read next

- [Http technical reference](../../../modules/Http/REFERENCE.md)
- [HttpApiClient](xref:NekoLib.Http.HttpApiClient) and [HttpApiClientOptions](xref:NekoLib.Http.HttpApiClientOptions)
- [RelativeUriBuilder](xref:NekoLib.Http.RelativeUriBuilder)
- [JsonHttpBodySerializer](xref:NekoLib.Http.Serialization.JsonHttpBodySerializer)
