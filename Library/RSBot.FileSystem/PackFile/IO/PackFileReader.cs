using RSBot.FileSystem.IO;

namespace RSBot.FileSystem.PackFile.IO;

public class PackFileReader : IFileReader
{
    private readonly Stream _stream;

    public PackFileReader(Stream stream)
    {
        _stream = stream;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _stream.Close();
    }

    /// <inheritdoc />
    public byte[] ReadAllBytes()
    {
        if (_stream.CanSeek)
            _stream.Seek(0, SeekOrigin.Begin);

        var buffer = new byte[_stream.Length];
        _stream.ReadExactly(buffer);

        return buffer;
    }

    /// <inheritdoc />
    public byte[] Read(int offset, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegative(length);

        if ((long)offset + length > _stream.Length)
            throw new IOException("Cannot read beyond the stream.");

        var buffer = new byte[length];
        _stream.Seek(offset, SeekOrigin.Begin);
        _stream.ReadExactly(buffer);

        return buffer;
    }

    /// <inheritdoc />
    public string ReadAllText()
    {
        if (_stream.CanSeek)
            _stream.Seek(0, SeekOrigin.Begin);

        using var reader = new StreamReader(_stream, leaveOpen: true);

        return reader.ReadToEnd();
    }

    /// <inheritdoc />
    public string[] ReadAllLines()
    {
        return ReadAllText().Split(Environment.NewLine);
    }

    /// <inheritdoc />
    public Stream GetStream()
    {
        return _stream;
    }

    /// <inheritdoc />
    public void Close()
    {
        _stream.Close();
    }
}
