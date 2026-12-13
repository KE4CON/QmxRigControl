using System.Text;

namespace QmxRigControl.CatEngine;

/// <summary>
/// Splits the radio's byte stream into ';'-terminated <see cref="CatResponse"/> messages. Bytes can
/// arrive in any chunking; a partial message is held until its ';' arrives. CR/LF and other control
/// characters (which the radio's terminal mode can emit) are discarded.
/// Not thread-safe: feed it from one reader.
/// </summary>
public sealed class CatFrameParser
{
    /// <summary>Longest message we accept before discarding as garbage. The longest documented
    /// reply is KY's 80-character buffer plus code; 256 leaves room.</summary>
    public const int MaxMessageLength = 256;

    private readonly StringBuilder _pending = new();

    public IReadOnlyList<CatResponse> Feed(ReadOnlySpan<byte> data)
    {
        var results = new List<CatResponse>();
        foreach (byte b in data)
        {
            char c = (char)b;
            if (c == CatCommands.Terminator)
            {
                var message = _pending.ToString();
                _pending.Clear();
                if (TryParse(message, out var response))
                    results.Add(response);
                continue;
            }

            if (b < 0x20 || b > 0x7E)
                continue; // control characters and non-ASCII are never part of a CAT reply

            if (_pending.Length >= MaxMessageLength)
                _pending.Clear(); // runaway garbage: resynchronise on the next ';'
            _pending.Append(c);
        }
        return results;
    }

    public void Reset() => _pending.Clear();

    /// <summary>Parse one message without its ';'.</summary>
    public static bool TryParse(string message, out CatResponse response)
    {
        response = null!;
        if (message.Length == 0)
            return false;

        if (message.StartsWith(CatCommands.ErrorReply, StringComparison.Ordinal))
        {
            response = new CatResponse(CatCommands.ErrorReply, message[1..]);
            return true;
        }

        if (message.Length < 2 || !char.IsAsciiLetter(message[0]) || !char.IsAsciiLetterOrDigit(message[1]))
            return false;

        response = new CatResponse(message[..2].ToUpperInvariant(), message[2..]);
        return true;
    }
}
