using QmxRigControl.CatEngine;

namespace QmxRigControl.RigModel;

/// <summary>A snapshot of everything the app knows about the radio. Immutable; each change makes a new one.</summary>
public sealed record RadioState
{
    public long VfoAHz { get; init; }
    public long VfoBHz { get; init; }
    public OperatingMode Mode { get; init; }
    public bool Transmitting { get; init; }
    public bool Split { get; init; }
    /// <summary>I/Q mode as this program last set it (the radio starts each session with it off).</summary>
    public bool IqMode { get; init; }
    public bool RitOn { get; init; }
    public int RitOffsetHz { get; init; }
    public bool ReceiveOnVfoB { get; init; }
    /// <summary>AF gain in dB (the radio reports 0.25 dB steps).</summary>
    public double? AfGainDb { get; init; }
    public int? RfGainDb { get; init; }
    public int? KeyerWpm { get; init; }
    /// <summary>S-meter in dB as the QMX reports it (SM). UNVERIFIED reference level.</summary>
    public int? SMeterDb { get; init; }
    /// <summary>SWR (e.g. 1.21) while transmitting; null in receive.</summary>
    public double? Swr { get; init; }
    public double? PowerWatts { get; init; }
    public string? LcdText { get; init; }

    public long ReceiveFrequencyHz => ReceiveOnVfoB ? VfoBHz : VfoAHz;
}
