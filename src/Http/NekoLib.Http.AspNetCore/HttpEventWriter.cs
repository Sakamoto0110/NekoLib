using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace NekoLib.Http.AspNetCore;

/// <summary>A bounded, per-request server-sent event writer. Await each write before the next.</summary>
public sealed class HttpEventWriter
{
    private readonly Stream _stream;
    private readonly int _maximum;
    private readonly CancellationToken _token;
    private int _busy;
    private volatile bool _completed;

    internal HttpEventWriter(Stream stream, int maximum, CancellationToken token)
    {
        _stream = stream;
        _maximum = maximum;
        _token = token;
    }

    internal void Complete() => _completed = true;

    /// <summary>
    /// Validates the complete UTF-8 frame before writing and flushing it. CR and LF
    /// are allowed only in data. An empty ID resets the client's remembered ID.
    /// </summary>
    public async Task WriteAsync(string data, string? eventType = null, string? id = null,
        long? retryMilliseconds = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentOutOfRangeException.ThrowIfNegative(retryMilliseconds.GetValueOrDefault());
        if (eventType?.IndexOfAny(['\r', '\n']) >= 0 || id?.IndexOfAny(['\r', '\n', '\0']) >= 0)
            throw new ArgumentException("Invalid event metadata.");
        if (_completed || Interlocked.Exchange(ref _busy, 1) != 0)
            throw new InvalidOperationException("The event writer is closed or busy.");

        try
        {
            _token.ThrowIfCancellationRequested();
            if ((long)data.Length + (eventType?.Length ?? 0) + (id?.Length ?? 0) > _maximum)
                throw TooLarge();

            var frame = new StringBuilder();
            if (id != null)
                frame.Append("id: ").Append(id).Append('\n');
            if (eventType != null)
                frame.Append("event: ").Append(eventType).Append('\n');
            if (retryMilliseconds.HasValue)
                frame.Append("retry: ").Append(retryMilliseconds.Value.ToString(CultureInfo.InvariantCulture)).Append('\n');

            int start = 0;
            for (int i = 0; i <= data.Length; ++i)
            {
                if (i != data.Length && data[i] != '\r' && data[i] != '\n')
                    continue;

                frame.Append("data: ").Append(data, start, i - start).Append('\n');
                if (frame.Length >= _maximum)
                    throw TooLarge();
                if (i < data.Length - 1 && data[i] == '\r' && data[i + 1] == '\n')
                    ++i;
                start = i + 1;
            }

            var text = frame.Append('\n').ToString();
            if (Encoding.UTF8.GetByteCount(text) > _maximum)
                throw TooLarge();

            await _stream.WriteAsync(Encoding.UTF8.GetBytes(text), _token).ConfigureAwait(false);
            await _stream.FlushAsync(_token).ConfigureAwait(false);
        }
        finally
        {
            Volatile.Write(ref _busy, 0);
        }
    }

    private InvalidDataException TooLarge() => new($"The event frame exceeds {_maximum} bytes.");
}
