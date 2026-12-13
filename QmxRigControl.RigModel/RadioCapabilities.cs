using QmxRigControl.CatEngine;

namespace QmxRigControl.RigModel;

/// <summary>
/// What the connected radio can do over CAT, so the UI shows only controls that work.
/// From the QMX CAT manual 1_04_003 (QMX/QMX+) and the QDX operating manual 1_08 (QDX).
/// </summary>
public sealed record RadioCapabilities(
    bool Cw,
    bool Ssb,
    bool Meters,
    bool RfGain,
    bool BandCommands,
    bool LcdMirror,
    bool CwDecoder)
{
    public static readonly RadioCapabilities Qmx = new(
        Cw: true, Ssb: true, Meters: true, RfGain: true, BandCommands: true, LcdMirror: true, CwDecoder: true);

    /// <summary>The QDX is a digital-modes radio: frequency, USB/LSB, PTT, split, RIT and AF gain.</summary>
    public static readonly RadioCapabilities Qdx = new(
        Cw: false, Ssb: false, Meters: false, RfGain: false, BandCommands: false, LcdMirror: false, CwDecoder: false);

    public static RadioCapabilities For(RadioFamily family) => family == RadioFamily.Qmx ? Qmx : Qdx;
}
