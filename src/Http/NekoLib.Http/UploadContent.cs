using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;

namespace NekoLib.Http
{
    internal sealed class UploadContent : HttpContent
    {
        private readonly Stream _source;
        private readonly long? _length;
        private readonly long _maximum;
        private readonly IProgress<long>? _progress;
        private readonly CancellationToken _token;
        private int _started;

        private readonly TaskCompletionSource<ExceptionDispatchInfo?> _finished =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        // Seal against a late send and join an in-flight serializer before the caller
        // can reuse or dispose its source. A transport can reply before reading any body.
        internal Task<ExceptionDispatchInfo?> FinishAsync()
        {
            if (Interlocked.Exchange(ref _started, 1) == 0)
                _finished.TrySetResult(null);
            return _finished.Task;
        }

        internal UploadContent(Stream source, long maximum, string mediaType,
            IProgress<long>? progress, CancellationToken token)
        {
            Headers.ContentType = MediaTypeHeaderValue.Parse(mediaType);
            _source = source;
            _maximum = maximum;
            _progress = progress;
            _token = token;
            if (source.CanSeek)
            {
                _length = source.Length - source.Position;
                if (_length < 0 || _length > maximum)
                    throw new InvalidDataException("The remaining source length is outside the upload bound.");
            }
        }

        protected override bool TryComputeLength(out long length)
        {
            length = _length.GetValueOrDefault();
            return _length.HasValue;
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
            => WriteAsync(stream, _token);

#if NET9_0_OR_GREATER
        protected override async Task SerializeToStreamAsync(
            Stream stream, TransportContext? context, CancellationToken cancellationToken)
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(_token, cancellationToken);
            await WriteAsync(stream, linked.Token).ConfigureAwait(false);
        }
#endif

        private async Task WriteAsync(Stream destination, CancellationToken token)
        {
            if (Interlocked.Exchange(ref _started, 1) != 0)
                throw new InvalidOperationException("A streaming upload cannot be replayed.");

            ExceptionDispatchInfo? failure = null;
            try
            {
                await CopySourceAsync(destination, token).ConfigureAwait(false);
            }
            catch (Exception error)
            {
                failure = ExceptionDispatchInfo.Capture(error);
                throw;
            }
            finally { _finished.TrySetResult(failure); }
        }

        private async Task CopySourceAsync(Stream destination, CancellationToken token)
        {
            var buffer = new byte[16384];
            long written = 0;
            while (written != _length)
            {
                token.ThrowIfCancellationRequested();
                long remaining = (_length ?? _maximum) - written;
                int count = (int)Math.Min(buffer.Length, Math.Max(1, remaining));
                int read = await _source.ReadAsync(buffer, 0, count, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (read == 0)
                {
                    if (_length.HasValue)
                        throw new EndOfStreamException("The source ended before its declared length.");
                    break;
                }
                if (read > remaining)
                    throw new InvalidDataException($"The upload exceeds {_maximum} bytes.");

                await destination.WriteAsync(buffer, 0, read, token).ConfigureAwait(false);
                // A producer may wait for the peer before supplying another block.
                await destination.FlushAsync(token).ConfigureAwait(false);
                written += read;
                _progress?.Report(written);
            }
            token.ThrowIfCancellationRequested();
        }
    }
}
