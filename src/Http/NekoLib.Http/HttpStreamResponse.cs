using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace NekoLib.Http
{
    /// <summary>
    /// A single-reader response. Inspect status before copying any bytes.
    /// Disposal, cancellation or a failed transfer closes the HTTP messages.
    /// The original HttpClient and any download destination remain caller-owned.
    /// </summary>
    public sealed class HttpStreamResponse : IDisposable
    {
        private readonly HttpRequestMessage _request;
        private readonly HttpResponseMessage _response;
        private readonly Stream _source;
        private readonly long _maximum;
        private readonly CancellationToken _lifetime;
        private readonly CancellationTokenRegistration _registration;
        private long _received;
        private int _closed;
        private int _reader;

        private const int Raw = 0;
        private const int Busy = 1;
        private const int Events = 2;

        internal HttpStreamResponse(HttpRequestMessage request, HttpResponseMessage response,
            IReadOnlyDictionary<string, IReadOnlyList<string>> headers,
            Stream source, long maximum, CancellationToken lifetime)
        {
            _request = request;
            _response = response;
            _source = source;
            _maximum = maximum;
            _lifetime = lifetime;
            Headers = headers;
            _registration = lifetime.Register(Close);
        }

        /// <summary>Gets the HTTP status, including non-success outcomes.</summary>
        public HttpStatusCode StatusCode => _response.StatusCode;

        /// <summary>Gets whether the status is in the 2xx range.</summary>
        public bool IsSuccessStatusCode => _response.IsSuccessStatusCode;

        /// <summary>Gets the server reason phrase, if present.</summary>
        public string? ReasonPhrase => _response.ReasonPhrase;

        /// <summary>Gets the HTTP response version.</summary>
        public Version Version => _response.Version;

        /// <summary>Gets the merged response and content headers captured before reading.</summary>
        public IReadOnlyDictionary<string, IReadOnlyList<string>> Headers { get; }

        /// <summary>
        /// Reads the next bounded block. Zero indicates EOF for a positive count.
        /// A read beyond the inclusive total limit throws InvalidDataException.
        /// </summary>
        public Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken = default)
        {
            if (buffer == null)
                throw new ArgumentNullException(nameof(buffer));
            if (offset < 0 || offset > buffer.Length)
                throw new ArgumentOutOfRangeException(nameof(offset));
            if (count < 0 || count > buffer.Length - offset)
                throw new ArgumentOutOfRangeException(nameof(count));

            return RunAsync(Raw, token => ReadCoreAsync(buffer, offset, count, token), cancellationToken);
        }

        /// <summary>
        /// Copies the remaining bytes, including error bodies, to a caller-owned stream.
        /// Reports cumulative bytes written by this call. On failure a prefix may remain.
        /// Does not flush, seek or close the destination.
        /// </summary>
        public Task<long> DownloadToAsync(Stream destination, IProgress<long>? progress = null,
            CancellationToken cancellationToken = default)
        {
            if (destination == null)
                throw new ArgumentNullException(nameof(destination));
            if (!destination.CanWrite)
                throw new ArgumentException("A writable destination is required.", nameof(destination));

            return RunAsync(Raw, async token =>
            {
                var buffer = new byte[16384];
                long written = 0;
                int read;
                while ((read = await ReadCoreAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false)) > 0)
                {
                    await destination.WriteAsync(buffer, 0, read, token).ConfigureAwait(false);
                    written += read;
                    progress?.Report(written);
                }
                return written;
            }, cancellationToken);
        }

        /// <summary>
        /// Claims an unread 200 text/event-stream response for exclusive UTF-8 event consumption.
        /// The returned reader owns this response. The per-block bound counts field and
        /// comment bytes plus one byte per nonempty line ending.
        /// </summary>
        public HttpEventStream OpenEventStream(int maximumEventBytes = 65536)
        {
            if (maximumEventBytes < 1)
                throw new ArgumentOutOfRangeException(nameof(maximumEventBytes));
            CheckOpen();
            if (StatusCode != HttpStatusCode.OK ||
                !string.Equals(_response.Content?.Headers.ContentType?.MediaType, "text/event-stream",
                    StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("An HTTP 200 text/event-stream response is required.");
            if (Interlocked.CompareExchange(ref _reader, Events, Raw) != Raw)
                throw new InvalidOperationException("The response already has a reader.");
            if (_received != 0)
            {
                Volatile.Write(ref _reader, Raw);
                throw new InvalidOperationException("Event parsing requires an unread response.");
            }

            return new HttpEventStream(this, maximumEventBytes);
        }

        internal Task<HttpServerEvent?> ReadEventAsync(
            Func<CancellationToken, Task<HttpServerEvent?>> read, CancellationToken token)
            => RunAsync(Events, read, token);

        private async Task<T> RunAsync<T>(int mode, Func<CancellationToken, Task<T>> read,
            CancellationToken cancellationToken)
        {
            CheckOpen();
            if (Interlocked.CompareExchange(ref _reader, Busy, mode) != mode)
                throw new InvalidOperationException("The response already has a reader.");

            try
            {
                using var linked = _lifetime.CanBeCanceled && cancellationToken.CanBeCanceled
                    ? CancellationTokenSource.CreateLinkedTokenSource(_lifetime, cancellationToken)
                    : null;
                var token = linked?.Token ?? (_lifetime.CanBeCanceled ? _lifetime : cancellationToken);
                // Framework response streams may ignore a read token. Closing the
                // response also interrupts a read that is already pending.
                using var registration = cancellationToken.Register(Close);
                token.ThrowIfCancellationRequested();
                var result = await read(token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                CheckOpen();
                return result;
            }
            catch
            {
                Dispose();
                _lifetime.ThrowIfCancellationRequested();
                cancellationToken.ThrowIfCancellationRequested();
                throw;
            }
            finally
            {
                Volatile.Write(ref _reader, mode);
            }
        }

        internal async Task<int> ReadCoreAsync(byte[] buffer, int offset, int count, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (count == 0)
                return 0;
            // For HEAD and 304 the declared size can describe the selected representation.
            // Count any bytes actually received against the same limit in all cases.
            if (_request.Method != HttpMethod.Head && StatusCode != HttpStatusCode.NotModified &&
                _response.Content?.Headers.ContentLength > _maximum)
                throw new InvalidDataException($"The declared response exceeds {_maximum} bytes.");

            long remaining = _maximum - _received;
            // Probe past the bound in private storage. Never expose an overflow byte.
            var target = remaining == 0 ? new byte[1] : buffer;
            var read = await _source.ReadAsync(target, remaining == 0 ? 0 : offset,
                remaining == 0 ? 1 : (int)Math.Min(count, remaining), token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (read > remaining)
                throw new InvalidDataException($"The response exceeds {_maximum} bytes.");

            _received += read;
            return read;
        }

        private void CheckOpen()
        {
            _lifetime.ThrowIfCancellationRequested();
            if (Volatile.Read(ref _closed) != 0)
                throw new ObjectDisposedException(nameof(HttpStreamResponse));
        }

        private void Close()
        {
            if (Interlocked.Exchange(ref _closed, 1) != 0)
                return;
            try { _response.Dispose(); }
            finally { _request.Dispose(); }
        }

        /// <summary>Closes the response and request. Multiple calls are safe.</summary>
        public void Dispose()
        {
            _registration.Dispose();
            Close();
        }
    }
}
