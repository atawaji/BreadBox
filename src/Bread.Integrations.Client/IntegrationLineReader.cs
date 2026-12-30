namespace Bread.Integrations.Client;

/// <summary>Thrown when a peer line exceeds the protocol's maximum line size.</summary>
internal sealed class IntegrationLineTooLargeException : Exception
{
    public IntegrationLineTooLargeException(int maxLineBytes)
        : base("Line exceeds the maximum of " + maxLineBytes + " UTF-8 bytes.")
    {
        MaxLineBytes = maxLineBytes;
    }

    /// <summary>Gets the byte cap that was exceeded.</summary>
    public int MaxLineBytes { get; }
}

/// <summary>
/// Reads newline-delimited lines from a stream with a hard byte cap. Bytes after the newline
/// stay buffered for the next call, so no line is ever buffered beyond the cap. A trailing
/// <c>\r</c> is stripped; the <c>\n</c> terminator is not returned.
/// </summary>
internal sealed class IntegrationLineReader
{
    private const int BufferSize = 4096;

    private readonly Stream _stream;
    private readonly int _maxLineBytes;
    private readonly byte[] _buffer = new byte[BufferSize];
    private int _offset;
    private int _count;

    public IntegrationLineReader(Stream stream, int maxLineBytes)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxLineBytes, 1);
        _stream = stream;
        _maxLineBytes = maxLineBytes;
    }

    /// <summary>
    /// Reads the next line. Returns null at end of stream; an unterminated trailing line is
    /// discarded, matching the host transport, so a peer closing mid-line reads as a clean
    /// disconnect rather than a truncated message. Throws
    /// <see cref="IntegrationLineTooLargeException"/> when the line (terminator excluded, and
    /// after stripping one trailing <c>\r</c>) exceeds the cap.
    /// </summary>
    public async ValueTask<byte[]?> ReadLineAsync(CancellationToken ct)
    {
        var line = new List<byte>(128);
        while (true)
        {
            if (_offset == _count)
            {
                _count = await _stream.ReadAsync(_buffer.AsMemory(), ct).ConfigureAwait(false);
                _offset = 0;
                if (_count == 0)
                {
                    return null;
                }
            }

            var span = _buffer.AsSpan(_offset, _count - _offset);
            var newline = span.IndexOf((byte)'\n');
            if (newline >= 0)
            {
                Append(line, span[..newline]);
                _offset += newline + 1;
                return Finish(line);
            }

            Append(line, span);
            _offset = _count;
        }
    }

    private void Append(List<byte> line, ReadOnlySpan<byte> bytes)
    {
        // Allow one extra byte so a trailing '\r' before the terminator can still be stripped.
        if (line.Count + bytes.Length > _maxLineBytes + 1)
        {
            throw new IntegrationLineTooLargeException(_maxLineBytes);
        }

        foreach (var value in bytes)
        {
            line.Add(value);
        }
    }

    private byte[] Finish(List<byte> line)
    {
        if (line.Count > 0 && line[^1] == (byte)'\r')
        {
            line.RemoveAt(line.Count - 1);
        }

        if (line.Count > _maxLineBytes)
        {
            throw new IntegrationLineTooLargeException(_maxLineBytes);
        }

        return line.ToArray();
    }
}
