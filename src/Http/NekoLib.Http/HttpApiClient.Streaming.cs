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
                    stream = response.Content == null ? Stream.Null
                        : await OpenBodyAsync(response.Content, cancellationToken).ConfigureAwait(false);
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

        private static async Task<Stream> OpenBodyAsync(HttpContent content, CancellationToken token)
        {
#if NET9_0_OR_GREATER
            var pending = content.ReadAsStreamAsync(token);
#else
            var pending = content.ReadAsStreamAsync();
#endif
            if (!pending.IsCompleted && token.CanBeCanceled)
            {
                // A custom content implementation may ignore cancellation. HttpContent.Dispose
                // cannot always close a stream that has not been produced yet.
                var cancelled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                using var registration = token.Register(() => cancelled.TrySetResult(true));
                if (await Task.WhenAny(pending, cancelled.Task).ConfigureAwait(false) != pending)
                {
                    _ = CloseLateBodyAsync(pending);
                    throw new OperationCanceledException(token);
                }
            }
            var stream = await pending.ConfigureAwait(false);
            if (token.IsCancellationRequested)
            {
                stream.Dispose();
                throw new OperationCanceledException(token);
            }
            return stream;
        }

        private static async Task CloseLateBodyAsync(Task<Stream> pending)
        {
            try { (await pending.ConfigureAwait(false)).Dispose(); }
            catch (Exception) { /* Observe completion after the caller has already received cancellation. */ }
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
            using (var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            using (var upload = new UploadContent(source, maximumBytes, mediaType, progress, lifetime.Token))
            using (var message = endpoint.CreateUploadRequest(request, upload))
            {
                HttpApiResponse<TResponse> reply;
                try
                {
                    reply = await SendBufferedAsync<TResponse>(endpoint, message, cancellationToken,
                        abortReplyOnCancellation: true).ConfigureAwait(false);
                }
                catch
                {
                    lifetime.Cancel();
                    var failure = await upload.FinishAsync().ConfigureAwait(false);
                    cancellationToken.ThrowIfCancellationRequested();
                    // Some handlers wrap serialization failures in transport exceptions.
                    if (failure?.SourceException is InvalidDataException) failure.Throw();
                    throw;
                }

                if (!reply.IsSuccessStatusCode) lifetime.Cancel();
                var error = await upload.FinishAsync().ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (reply.IsSuccessStatusCode || error?.SourceException is InvalidDataException)
                    error?.Throw();
                return reply;
            }
        }
    }
}
