using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;
using System;
using System.IO;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NekoLib.Http.Contracts;

namespace NekoLib.Http.AspNetCore;

/// <summary>Opt-in routes for a consumer's existing endpoint builder or a LoopbackHttpHost.</summary>
public static class HttpRoutes
{
    private static readonly JsonSerializerOptions Json = new()
    {
        MaxDepth = 32,
        PropertyNameCaseInsensitive = true,
        AllowDuplicateProperties = false
    };

    /// <summary>
    /// Maps one declared method and pattern. Request binding accepts required
    /// scalar values and an optional UTF-8 JSON DTO. The caller supplies authorization.
    /// </summary>
    public static IEndpointConventionBuilder MapContract<TRequest, TResponse>(
        this IEndpointRouteBuilder routes, HttpContract<TRequest, TResponse> contract,
        Func<HttpContext, TRequest, CancellationToken, Task<TResponse>> handle,
        int maximumRequestBytes = 1024 * 1024, int maximumResponseBytes = 1024 * 1024)
        where TRequest : class, new()
    {
        ArgumentNullException.ThrowIfNull(routes);
        ArgumentNullException.ThrowIfNull(contract);
        ArgumentNullException.ThrowIfNull(handle);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumRequestBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumResponseBytes);

        async Task Dispatch(HttpContext context)
        {
            var request = context.Request;
            var token = context.RequestAborted;
            TRequest input;
            try
            {
                object? body = null;
                if (contract.BodyType != null)
                {
                    if (!IsUtf8Json(request))
                    {
                        context.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType;
                        return;
                    }
                    body = await ReadJsonAsync(request, contract.BodyType, maximumRequestBytes, token)
                        .ConfigureAwait(false);
                }
                else if (context.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody == true)
                {
                    context.Response.StatusCode = StatusCodes.Status400BadRequest;
                    return;
                }

                input = contract.Bind(
                    name => request.RouteValues[name]?.ToString(),
                    name => request.Query.TryGetValue(name, out var values) && values.Count == 1
                        ? values[0] : null,
                    body);
            }
            catch (BadHttpRequestException error)
            {
                if (HttpProtocol.IsHttp11(request.Protocol))
                    context.Response.Headers.Connection = "close";
                context.Response.StatusCode = error.StatusCode;
                return;
            }
            catch (Exception error) when (error is FormatException or JsonException)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            token.ThrowIfCancellationRequested();
            var result = await handle(context, input, token).ConfigureAwait(false);
            if (typeof(TResponse) == typeof(HttpNoContent))
            {
                context.Response.StatusCode = StatusCodes.Status204NoContent;
                return;
            }
            if (result is null)
                throw new InvalidOperationException("A contract response is required.");

            bool text = typeof(TResponse) == typeof(string);
            byte[] payload = text ? Encoding.UTF8.GetBytes((string)(object)result)
                : JsonSerializer.SerializeToUtf8Bytes(result, Json);
            if (payload.Length > maximumResponseBytes)
            {
                context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                return;
            }

            context.Response.ContentType = text ? "text/plain; charset=utf-8" : "application/json; charset=utf-8";
            context.Response.ContentLength = payload.Length;
            await context.Response.Body.WriteAsync(payload, token).ConfigureAwait(false);
        }

        return routes.MapMethods(contract.Template, new[] { contract.Endpoint.Method.Method }, Dispatch);
    }

    private static bool IsUtf8Json(HttpRequest request)
    {
        if (!request.HasJsonContentType() ||
            !MediaTypeHeaderValue.TryParse(request.ContentType, out var contentType))
            return false;

        // CharSet alone only reports the first parameter, even when another conflicts.
        bool declared = false;
        foreach (var parameter in contentType.Parameters)
        {
            if (!parameter.Name.Equals("charset", StringComparison.OrdinalIgnoreCase))
                continue;
            if (declared || !string.Equals(parameter.Value?.Trim('"'), "utf-8", StringComparison.OrdinalIgnoreCase))
                return false;
            declared = true;
        }
        return true;
    }

    private static async Task<object?> ReadJsonAsync(HttpRequest request, Type type, int maximum,
        CancellationToken token)
    {
        if (request.ContentLength > maximum)
            throw TooLarge();

        using var buffer = new MemoryStream();
        var block = new byte[Math.Min(maximum, 8192)];
        int read;
        while ((read = await request.Body.ReadAsync(block, token).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > maximum)
                throw TooLarge();
            buffer.Write(block, 0, read);
        }
        return JsonSerializer.Deserialize(buffer.GetBuffer().AsSpan(0, (int)buffer.Length), type, Json);

        static BadHttpRequestException TooLarge()
            => new("Request size limit exceeded.", StatusCodes.Status413PayloadTooLarge);
    }

    /// <summary>
    /// Maps a GET subscription. The publisher owns the subscription's work and
    /// must await writes and observe cancellation. Headers are flushed before the publisher
    /// runs, so apply authorization and custom response headers on the host or route.
    /// </summary>
    public static IEndpointConventionBuilder MapEventStream(this IEndpointRouteBuilder routes,
        string pattern, Func<HttpContext, HttpEventWriter, CancellationToken, Task> publish,
        int maximumEventBytes = 65536)
    {
        ArgumentNullException.ThrowIfNull(routes);
        ArgumentNullException.ThrowIfNull(publish);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumEventBytes);

        async Task Subscribe(HttpContext context)
        {
            var response = context.Response;
            response.ContentType = "text/event-stream; charset=utf-8";
            response.Headers.CacheControl = "no-store";
            context.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
            var writer = new HttpEventWriter(response.Body, maximumEventBytes, context.RequestAborted);
            try
            {
                // A quiet subscription must complete the HTTP handshake before its first event.
                await response.Body.FlushAsync(context.RequestAborted).ConfigureAwait(false);
                await publish(context, writer, context.RequestAborted).ConfigureAwait(false);
            }
            finally
            {
                writer.Complete();
            }
        }

        return routes.MapGet(pattern, Subscribe);
    }
}
