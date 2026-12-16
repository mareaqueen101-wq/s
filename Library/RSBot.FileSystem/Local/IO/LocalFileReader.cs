using RSBot.FileSystem.IO;

namespace RSBot.FileSystem.Local.IO;

public class LocalFileReader : IFileReader
{
    private readonly Stream _fileStream;

    public LocalFileReader(Stream fileStream)
    {
        _fileStream = fileStream;
    }

    public void Dispose()
    {
        _fileStream.Close();
    }

    public byte[] ReadAllBytes()
    {
        if (_fileStream.CanSeek)
            _fileStream.Seek(0, SeekOrigin.Begin);

        var buffer = new byte[_fileStream.Length];
        _fileStream.ReadExactly(buffer);

        return buffer;
    }

    public byte[] Read(int offset, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegative(length);

        if ((long)offset + length > _fileStream.Length)
            throw new IOException("Cannot read beyond the stream.");

        var buffer = new byte[length];
        _fileStream.Seek(offset, SeekOrigin.Begin);
        _fileStream.ReadExactly(buffer);

        return buffer;
    }

    public string ReadAllText()
    {
        if (_fileStream.CanSeek)
            _fileStream.Seek(0, SeekOrigin.Begin);

        using var reader = new StreamReader(_fileStream, leaveOpen: true);

        return reader.ReadToEnd();
    }

    public string[] ReadAllLines()
    {
        return ReadAllText().Split(Environment.NewLine);
    }

    public Stream GetStream()
    {
        return _fileStream;
    }

    public void Close()
    {
        _fileStream.Close();
    }
}
