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
/// "VN1_05;" (no suffix). So: a suffix containing "QMX" means the QMX family (QMX, QMX+, and the QMX+2,
/// which runs its own firmware build); no suffix means QDX. <see cref="Model"/> keeps the suffix as sent,
/// so a variant such as "QMX+" or "QMX2" still identifies as the QMX family and shows what it said.
/// UNVERIFIED: what a QMX+ or QMX+2 actually reports — listed in CLAUDE.md.
/// </summary>
public sealed record FirmwareInfo(RadioFamily Family, string Version, string Raw, string Model = "")
{
    public static FirmwareInfo Parse(string vnPayload)
    {
        string raw = vnPayload.Trim();
        int end = 0;
        while (end < raw.Length && (char.IsAsciiDigit(raw[end]) || raw[end] is '_' or '.'))
            end++;

        string version = raw[..end];
        string suffix = raw[end..];
        string upper = suffix.ToUpperInvariant();

        RadioFamily family =
            upper.Contains("QMX", StringComparison.Ordinal) ? RadioFamily.Qmx
            : upper.Contains("QDX", StringComparison.Ordinal) ? RadioFamily.Qdx
            : suffix.Length == 0 && version.Length > 0 ? RadioFamily.Qdx
            : RadioFamily.Unknown;
        return new FirmwareInfo(family, version.Replace('_', '.').TrimEnd('.'), raw, suffix);
    }
}
