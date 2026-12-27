using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace RSBot.Bridge;

internal static class BridgeProtocol
{
    public const int Version = 1;
    public const int MaximumMessageBytes = 65536;

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        MaxDepth = 16,
    };

    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public static byte[] SerializeLine(object message)
    {
        var json = JsonSerializer.Serialize(message, JsonOptions);
        var bytes = StrictUtf8.GetBytes(json + "\n");
        if (bytes.Length - 1 > MaximumMessageBytes)
            throw new InvalidDataException($"Bridge message exceeds {MaximumMessageBytes} bytes.");

        return bytes;
    }

    public static bool TryParse(string line, out JsonDocument document, out string error)
    {
        document = null;
        error = null;
        if (string.IsNullOrWhiteSpace(line))
        {
            error = "Message is empty.";
            return false;
        }

        try
        {
            document = JsonDocument.Parse(line, new JsonDocumentOptions { MaxDepth = 16 });
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                document.Dispose();
                document = null;
                error = "Message must be a JSON object.";
                return false;
            }

            return true;
        }
        catch (JsonException)
        {
            error = "Message is not valid JSON.";
            return false;
        }
    }

    public static bool TryGetInt32(JsonElement element, string name, out int value)
    {
        value = default;
        return element.TryGetProperty(name, out var property) && property.TryGetInt32(out value);
    }

    public static string GetString(JsonElement element, string name)
    {
        return element.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;
    }

    public static object Error(string error) =>
        new
        {
            version = Version,
            type = "error",
            success = false,
            error = error ?? "Invalid request.",
        };

    public static object AuthenticationResult(bool success, string error = null) =>
        new
        {
            version = Version,
            type = "authenticated",
            success,
            error,
        };
}

internal sealed class BoundedPipeLineReader
{
    private readonly Stream _stream;
    private readonly byte[] _buffer = new byte[1024];
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    private readonly MemoryStream _line = new();
    private int _offset;
    private int _count;
    private int _messageBytes;

    public BoundedPipeLineReader(Stream stream)
    {
        _stream = stream;
    }

    public async Task<string> ReadLineAsync(CancellationToken token)
    {
        _line.SetLength(0);
        _messageBytes = 0;

        while (true)
        {
            if (_offset >= _count)
            {
                _offset = 0;
                _count = await _stream.ReadAsync(_buffer.AsMemory(), token).ConfigureAwait(false);
                if (_count == 0)
                    return _line.Length > 0 ? DecodeLine() : null;
            }

            while (_offset < _count)
            {
                var value = _buffer[_offset++];
                if (value == (byte)'\n')
                    return DecodeLine();

                if (++_messageBytes > BridgeProtocol.MaximumMessageBytes)
                    throw new InvalidDataException(
                        $"Message exceeds the {BridgeProtocol.MaximumMessageBytes}-byte limit."
                    );

                if (value != (byte)'\r')
                    _line.WriteByte(value);
            }
        }
    }

    private string DecodeLine()
    {
        try
        {
            return StrictUtf8.GetString(_line.GetBuffer(), 0, (int)_line.Length);
        }
        catch (DecoderFallbackException)
        {
            throw new InvalidDataException("Message is not valid UTF-8.");
        }
    }
}
