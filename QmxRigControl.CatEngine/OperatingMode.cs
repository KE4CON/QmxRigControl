namespace QmxRigControl.CatEngine;

/// <summary>
/// MD command values (QMX CAT manual 1_04_003). The QDX documents only LSB (1) and USB (2).
/// Value 4 (FM) is a TS-480 code the QMX does not list.
/// </summary>
public enum OperatingMode
{
    Unknown = 0,
    Lsb = 1,
    Usb = 2,
    Cw = 3,
    Am = 5,
    /// <summary>Digital (FSK) — the QMX's DIGI mode.</summary>
    Fsk = 6,
    CwReverse = 7,
    /// <summary>QMX SWR-tune mode.</summary>
    SwrTune = 8,
    FskReverse = 9,
}

public static class OperatingModeExtensions
{
    public static string DisplayName(this OperatingMode mode) => mode switch
    {
        OperatingMode.Lsb => "LSB",
        OperatingMode.Usb => "USB",
        OperatingMode.Cw => "CW",
        OperatingMode.Am => "AM",
        OperatingMode.Fsk => "DIGI",
        OperatingMode.CwReverse => "CW-R",
        OperatingMode.SwrTune => "TUNE",
        OperatingMode.FskReverse => "DIGI-R",
        _ => "?",
    };

    /// <summary>ADIF MODE for logging (ADIF 3.1 mode enumeration). DIGI maps to the generic
    /// "DATA" submode-less value only when the logger has nothing better (e.g. from WSJT-X).</summary>
    public static string AdifMode(this OperatingMode mode) => mode switch
    {
        OperatingMode.Lsb or OperatingMode.Usb => "SSB",
        OperatingMode.Cw or OperatingMode.CwReverse => "CW",
        OperatingMode.Am => "AM",
        OperatingMode.Fsk or OperatingMode.FskReverse => "RTTY",
        _ => "",
    };

    public static OperatingMode FromCatDigit(char digit) =>
        digit is >= '0' and <= '9' && Enum.IsDefined(typeof(OperatingMode), digit - '0')
            ? (OperatingMode)(digit - '0')
            : OperatingMode.Unknown;
}
