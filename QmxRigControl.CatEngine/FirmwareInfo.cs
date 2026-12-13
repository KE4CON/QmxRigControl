namespace QmxRigControl.CatEngine;

/// <summary>Which QRP Labs radio family answered.</summary>
public enum RadioFamily
{
    Unknown,
    /// <summary>QMX or QMX+ (same firmware family; the CAT protocol does not tell them apart).</summary>
    Qmx,
    Qdx,
}

/// <summary>
/// Parsed VN reply. QMX example from its CAT manual: "VN1_00_021QMX;". QDX example from its manual:
/// "VN1_05;" (no suffix). So: a "QMX" suffix means the QMX family; no suffix means QDX.
/// UNVERIFIED: whether a QMX+ reports "QMX" or something else — listed in CLAUDE.md.
/// </summary>
public sealed record FirmwareInfo(RadioFamily Family, string Version, string Raw)
{
    private const string QmxSuffix = "QMX";

    public static FirmwareInfo Parse(string vnPayload)
    {
        string raw = vnPayload.Trim();
        int letters = raw.Length;
        while (letters > 0 && char.IsAsciiLetter(raw[letters - 1]))
            letters--;

        string version = raw[..letters];
        string suffix = raw[letters..].ToUpperInvariant();

        RadioFamily family = suffix switch
        {
            QmxSuffix => RadioFamily.Qmx,
            "" when version.Length > 0 => RadioFamily.Qdx,
            _ => RadioFamily.Unknown,
        };
        return new FirmwareInfo(family, version.Replace('_', '.'), raw);
    }
}
