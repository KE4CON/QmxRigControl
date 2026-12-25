using System.Globalization;
using System.Text;

namespace QmxRigControl.CatEngine;

/// <summary>
/// Builds the exact ASCII bytes for CAT requests. Field widths follow the QMX CAT manual 1_04_003
/// and the QDX operating manual 1_08. Every builder validates its range so a bad value is caught
/// here, not by the radio's "?;".
/// </summary>
public static class CatCommandBuilder
{
    /// <summary>FA/FB use an 11-digit frequency in Hz ("FA00007030000;").</summary>
    public const int FrequencyDigits = 11;
    public const long MaxFrequencyHz = 99_999_999_999L;

    /// <summary>AG: 0.25 dB steps, 000–799, sent as "AG0nnn;" (QMX manual).</summary>
    public const int MaxAfGainSteps = 799;

    /// <summary>KY (compatibility mode off): 80-character buffer (QMX manual).</summary>
    public const int MaxCwTextLength = 80;

    public static byte[] Get(string command) => Encode(command);

    public static byte[] SetFrequency(string vfoCommand, long hz)
    {
        if (vfoCommand is not (CatCommands.VfoA or CatCommands.VfoB))
            throw new ArgumentException("Frequency commands are FA or FB.", nameof(vfoCommand));
        if (hz is < 0 or > MaxFrequencyHz)
            throw new ArgumentOutOfRangeException(nameof(hz));
        return Encode(vfoCommand + hz.ToString("D" + FrequencyDigits, CultureInfo.InvariantCulture));
    }

    public static byte[] SetMode(OperatingMode mode)
    {
        if (mode == OperatingMode.Unknown)
            throw new ArgumentOutOfRangeException(nameof(mode));
        return Encode(CatCommands.Mode + ((int)mode).ToString(CultureInfo.InvariantCulture));
    }

    public static byte[] SetTransmit(bool transmit) =>
        Encode(CatCommands.TransmitState + (transmit ? "1" : "0"));

    public static byte[] SetSplit(bool on) => Encode(CatCommands.Split + (on ? "1" : "0"));
    public static byte[] SetIqMode(bool on) => Encode(CatCommands.IqMode + (on ? "1" : "0"));

    public static byte[] SetRit(bool on) => Encode(CatCommands.RitOn + (on ? "1" : "0"));

    public static byte[] ClearRit() => Encode(CatCommands.RitClear);

    /// <summary>RU/RD with a 3-digit Hz value ("RU150;"). Whether this is absolute or relative is
    /// the radio's "CAT RU and RD" menu setting.</summary>
    public static byte[] RitOffset(int hz)
    {
        int magnitude = Math.Abs(hz);
        if (magnitude > 999)
            throw new ArgumentOutOfRangeException(nameof(hz), "RU/RD take at most 999 Hz.");
        string cmd = hz < 0 ? CatCommands.RitDown : CatCommands.RitUp;
        return Encode(cmd + magnitude.ToString("D3", CultureInfo.InvariantCulture));
    }

    public static byte[] SetAfGainSteps(int quarterDb)
    {
        if (quarterDb is < 0 or > MaxAfGainSteps)
            throw new ArgumentOutOfRangeException(nameof(quarterDb));
        return Encode(CatCommands.AfGain + "0" + quarterDb.ToString("D3", CultureInfo.InvariantCulture));
    }

    public static byte[] SetRfGain(int db)
    {
        if (db is < 0 or > 99)
            throw new ArgumentOutOfRangeException(nameof(db));
        return Encode(CatCommands.RfGain + db.ToString("D2", CultureInfo.InvariantCulture));
    }

    public static byte[] SetKeyerSpeed(int wpm)
    {
        if (wpm is < 1 or > 99)
            throw new ArgumentOutOfRangeException(nameof(wpm));
        return Encode(CatCommands.KeyerSpeed + wpm.ToString("D2", CultureInfo.InvariantCulture));
    }

    public static byte[] SetBand(int bandNumber)
    {
        if (bandNumber is < 0 or > 9)
            throw new ArgumentOutOfRangeException(nameof(bandNumber));
        return Encode(CatCommands.BandNumber + bandNumber.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>KY in the QMX's native (non-TS-480-compatibility) form: "KY text;". A ';' inside
    /// the text would end the command early, so it is refused, as is anything non-ASCII.</summary>
    public static byte[] SendCw(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length == 0 || text.Length > MaxCwTextLength)
            throw new ArgumentOutOfRangeException(nameof(text), $"1–{MaxCwTextLength} characters.");
        foreach (char c in text)
        {
            if (c == CatCommands.Terminator || c < 0x20 || c > 0x7E)
                throw new ArgumentException($"Character '{c}' cannot be sent in a KY command.", nameof(text));
        }
        return Encode(CatCommands.SendCw + " " + text.ToUpperInvariant());
    }

    private static byte[] Encode(string body) => Encoding.ASCII.GetBytes(body + CatCommands.Terminator);
}
