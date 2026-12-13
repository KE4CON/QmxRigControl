using System.Globalization;

namespace QmxRigControl.CatEngine;

/// <summary>
/// The composite IF reply, TS-480 layout. The QMX manual lists the fields in order but gives no
/// example string, so the positions below are the TS-480 layout the manual says it follows:
/// <code>
///  0-10  frequency, 11 digits (Hz)
/// 11-15  5 spaces
/// 16-20  RIT offset, sign + 4 digits ("+0200")
///    21  RIT on (0/1)
///    22  XIT on (always 0)
///    23  memory bank (always 0)
/// 24-25  memory channel (always "00")
///    26  TX (0 RX, 1 TX)
///    27  mode digit (see OperatingMode)
///    28  receive VFO (0 A, 1 B)
///    29  scan (always 0)
///    30  split (0/1)
///    31  tone (always 0)
/// 32-33  tone number (always "00")
///    34  space
/// </code>
/// UNVERIFIED on hardware — listed in CLAUDE.md. The parser is strict on length so a different real
/// layout fails loudly instead of being misread.
/// </summary>
public sealed record IfStatus(
    long FrequencyHz,
    int RitOffsetHz,
    bool RitOn,
    bool Transmitting,
    OperatingMode Mode,
    bool ReceiveOnVfoB,
    bool Split)
{
    public const int PayloadLength = 35;

    public static bool TryParse(string payload, out IfStatus status)
    {
        status = null!;
        if (payload.Length != PayloadLength)
            return false;

        if (!long.TryParse(payload.AsSpan(0, 11), NumberStyles.None, CultureInfo.InvariantCulture, out long freq))
            return false;
        if (!int.TryParse(payload.AsSpan(16, 5), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int rit))
            return false;

        status = new IfStatus(
            freq,
            rit,
            payload[21] == '1',
            payload[26] == '1',
            OperatingModeExtensions.FromCatDigit(payload[27]),
            payload[28] == '1',
            payload[30] == '1');
        return true;
    }
}
