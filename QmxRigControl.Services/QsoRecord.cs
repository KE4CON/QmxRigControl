namespace QmxRigControl.Services;

/// <summary>Where a contact came from.</summary>
public static class QsoSource
{
    public const string Manual = "manual";
    public const string Wsjtx = "wsjtx";
    public const string Import = "import";
}

/// <summary>
/// One logged contact. Field names follow ADIF 3.1 so export/import is lossless for everything kept
/// here. <see cref="Id"/> is the local database key (0 until stored).
/// </summary>
public sealed record QsoRecord
{
    public long Id { get; init; }
    public required string Callsign { get; init; }
    public required DateTime StartUtc { get; init; }
    public DateTime? EndUtc { get; init; }
    public long FrequencyHz { get; init; }
    public string Band { get; init; } = "";
    /// <summary>ADIF MODE (CW, SSB, FT8, RTTY, …).</summary>
    public string Mode { get; init; } = "";
    /// <summary>ADIF SUBMODE (USB, LSB, FT4, …); empty when none.</summary>
    public string Submode { get; init; } = "";
    public string RstSent { get; init; } = "";
    public string RstReceived { get; init; } = "";
    public string Name { get; init; } = "";
    public string Grid { get; init; } = "";
    public string State { get; init; } = "";
    public string Comment { get; init; } = "";
    public string TxPower { get; init; } = "";
    public string StationCallsign { get; init; } = "";
    public string MyGrid { get; init; } = "";
    public string Source { get; init; } = QsoSource.Manual;

    public double FrequencyMHz => FrequencyHz / 1_000_000.0;
}
