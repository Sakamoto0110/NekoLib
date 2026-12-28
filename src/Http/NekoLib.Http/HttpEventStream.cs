using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace NekoLib.Http
{
    /// <summary>One complete server-sent event, with its effective type and last event ID.</summary>
    public sealed class HttpServerEvent
    {
        internal HttpServerEvent(string type, string data, string id)
        {
            Type = type;
            Data = data;
            LastEventId = id;
        }

        /// <summary>Gets the event type, defaulting to message.</summary>
        public string Type { get; }

        /// <summary>Gets the data lines joined by LF. An empty value is valid.</summary>
        public string Data { get; }

        /// <summary>Gets the last dispatched ID, including a possible empty reset.</summary>
        public string LastEventId { get; }
    }

    /// <summary>
    /// Single-reader UTF-8 event stream. No automatic reconnect, retry, or ID replay.
    /// Dispose to close the associated response, even after EOF.
    /// </summary>
    public sealed class HttpEventStream : IDisposable
    {
        private readonly HttpStreamResponse _response;
        private readonly int _maximum;
        private readonly byte[] _buffer = new byte[4096];
        private readonly MemoryStream _line = new MemoryStream();
        private readonly StringBuilder _data = new StringBuilder();
        private int _offset;
        private int _count;
        private int _blockBytes;
        private bool _firstLine = true;
        private bool _afterCr;
        private bool _ended;
        private string _type = "";
        private string _id = "";

        internal HttpEventStream(HttpStreamResponse response, int maximum)
        {
            _response = response;
            _maximum = maximum;
        }

        /// <summary>Gets the ID committed at the most recent blank line, even for a data-less block.</summary>
        public string LastEventId { get; private set; } = "";

        /// <summary>Gets the last valid retry hint in milliseconds, saturated at Int64.MaxValue.</summary>
        public long? RetryMilliseconds { get; private set; }

        /// <summary>
        /// Reads one dispatched event or returns null at EOF. Incomplete events are discarded.
        /// Cancellation and oversized blocks terminate the stream.
        /// </summary>
        public Task<HttpServerEvent?> ReadAsync(CancellationToken cancellationToken = default)
            => _response.ReadEventAsync(ReadNextAsync, cancellationToken);

        private async Task<HttpServerEvent?> ReadNextAsync(CancellationToken token)
        {
            while (!_ended)
            {
                if (_offset == _count)
                {
                    _count = await _response.ReadCoreAsync(_buffer, 0, _buffer.Length, token).ConfigureAwait(false);
                    _offset = 0;
                    if (_count == 0)
                    {
                        // A truncated UTF-8 BOM is ordinary input, not an exempt prefix.
                        if (_line.Length > _maximum - _blockBytes)
                            throw TooLarge();
                        _ended = true;
                        break;
                    }
                }

                // Delimit in bytes so a split UTF-8 sequence survives arbitrary reads.
                // A CR is immediately conclusive even if no next byte ever arrives.
                byte b = _buffer[_offset++];
                bool skip = _afterCr && b == '\n';
                _afterCr = b == '\r';
                if (skip)
                    continue;

                if (b != '\r' && b != '\n')
                {
                    if (_firstLine)
                    {
                        // Only the first three bytes can be an optional UTF-8 BOM.
                        byte expected = _line.Length == 0 ? (byte)0xef : _line.Length == 1 ? (byte)0xbb : (byte)0xbf;
                        if (b != expected)
                            _firstLine = false;
                        else if (_line.Length == 2)
                        {
                            _firstLine = false;
                            _line.SetLength(0);
                            continue;
                        }
                    }
                    if (!_firstLine && _line.Length >= _maximum - _blockBytes)
                        throw TooLarge();
                    _line.WriteByte(b);
                    continue;
                }

                _firstLine = false;
                if (_line.Length != 0)
                {
                    if (_line.Length >= _maximum - _blockBytes)
                        throw TooLarge();
                    _blockBytes += (int)_line.Length + 1;
                    ProcessLine(Encoding.UTF8.GetString(_line.GetBuffer(), 0, (int)_line.Length));
                    _line.SetLength(0);
                    continue;
                }

                _blockBytes = 0;
                LastEventId = _id;
                var type = _type;
                _type = "";
                if (_data.Length == 0)
                    continue;

                var data = _data.ToString(0, _data.Length - 1);
                _data.Clear();
                return new HttpServerEvent(type.Length == 0 ? "message" : type, data, LastEventId);
            }
            return null;
        }

        private void ProcessLine(string line)
        {
            int colon = line.IndexOf(':');
            if (colon == 0)
                return;
            var field = colon < 0 ? line : line.Substring(0, colon);
            int start = colon + 1;
            if (start < line.Length && line[start] == ' ')
                ++start;
            var value = colon < 0 ? "" : line.Substring(start);
            switch (field)
            {
                case "data":
                    _data.Append(value).Append('\n');
                    break;
                case "event":
                    _type = value;
                    break;
                case "id":
                    if (value.IndexOf('\0') < 0)
                        _id = value;
                    break;
                case "retry":
                    if (value.Length == 0)
                        break;
                    foreach (char c in value)
                        if (c < '0' || c > '9')
                            return;
                    RetryMilliseconds = long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture,
                        out var delay) ? delay : long.MaxValue;
                    break;
            }
        }

        private InvalidDataException TooLarge()
            => new InvalidDataException($"The event block exceeds {_maximum} bytes.");

        /// <summary>Disposes the underlying response and request.</summary>
        public void Dispose() => _response.Dispose();
    }
}
