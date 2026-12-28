using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace NekoLib.Http
{
    public sealed partial class HttpApiClient
    {
        /// <summary>
        /// Opens a fixed endpoint without deserializing or buffering the response.
        /// Dispose the result. The token remains active until disposal. The positive
        /// byte limit defaults to the captured response bound.
        /// </summary>
        public Task<HttpStreamResponse> OpenStreamAsync<TResponse>(
            HttpEndpoint<TResponse> endpoint,
            long? maximumBytes = null,
            CancellationToken cancellationToken = default)
            => OpenCoreAsync(endpoint, null, maximumBytes, cancellationToken);

        /// <summary>
        /// Opens a registered typed endpoint with its usual request construction.
        /// Dispose the result. The token remains active until disposal. The positive
        /// byte limit defaults to the captured response bound.
        /// </summary>
        public Task<HttpStreamResponse> OpenStreamAsync<TRequest, TResponse>(
            HttpEndpoint<TRequest, TResponse> endpoint,
            TRequest request,
            long? maximumBytes = null,
            CancellationToken cancellationToken = default)
        {
            if (request is null)
                throw new ArgumentNullException(nameof(request));

            return OpenCoreAsync(endpoint, request, maximumBytes, cancellationToken);
        }

        private async Task<HttpStreamResponse> OpenCoreAsync(
            HttpEndpoint endpoint, object? request, long? maximumBytes, CancellationToken cancellationToken)
        {
            if (endpoint == null)
                throw new ArgumentNullException(nameof(endpoint));
            if (maximumBytes <= 0)
                throw new ArgumentOutOfRangeException(nameof(maximumBytes));

            EnsureRegistered(endpoint);
            cancellationToken.ThrowIfCancellationRequested();
            var message = endpoint.CreateRequest(request, _serializer);
            HttpResponseMessage? response = null;
            try
            {
                response = await _httpClient.SendAsync(
                    message, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
                var headers = CaptureHeaders(response);
                Stream stream;
                using (cancellationToken.Register(response.Dispose))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    stream = response.Content == null
                        ? Stream.Null
#if NET9_0_OR_GREATER
                        : await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
#else
                        : await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
#endif
                }

                cancellationToken.ThrowIfCancellationRequested();
                return new HttpStreamResponse(message, response, headers, stream,
                    maximumBytes ?? _maxResponseContentBytes, cancellationToken);
            }
            catch
            {
                response?.Dispose();
                message.Dispose();
                cancellationToken.ThrowIfCancellationRequested();
                throw;
            }
        }

        /// <summary>
        /// Streams a caller-owned readable source from its current position once.
        /// Declare the endpoint with HttpEndpoint.Create and no body selector.
        /// Progress reports cumulative bytes written. The reply uses the usual
        /// bounded SendAsync materialization and preserves non-success responses.
        /// </summary>
        /// <exception cref="InvalidDataException">The source exceeds the positive upload limit.</exception>
        public async Task<HttpApiResponse<TResponse>> UploadAsync<TRequest, TResponse>(
            HttpEndpoint<TRequest, TResponse> endpoint,
            TRequest request,
            Stream source,
            long maximumBytes,
            string mediaType = "application/octet-stream",
            IProgress<long>? progress = null,
            CancellationToken cancellationToken = default)
        {
            if (endpoint == null)
                throw new ArgumentNullException(nameof(endpoint));
            if (request is null)
                throw new ArgumentNullException(nameof(request));
            if (source == null)
                throw new ArgumentNullException(nameof(source));
            if (!source.CanRead)
                throw new ArgumentException("A readable source is required.", nameof(source));
            if (maximumBytes <= 0)
                throw new ArgumentOutOfRangeException(nameof(maximumBytes));

            EnsureRegistered(endpoint);
            cancellationToken.ThrowIfCancellationRequested();
            using (var upload = new UploadContent(source, maximumBytes, mediaType, progress, cancellationToken))
            using (var message = endpoint.CreateUploadRequest(request, upload))
            {
                try
                {
                    return await SendBufferedAsync<TResponse>(endpoint, message, cancellationToken,
                        abortReplyOnCancellation: true).ConfigureAwait(false);
                }
                catch
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    // Some handlers wrap serialization failures in transport exceptions.
                    upload.LimitFailure?.Throw();
                    throw;
                }
            }
        }
    }
}
