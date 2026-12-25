namespace QmxRigControl.Services;

/// <summary>Everything the program remembers between runs. Plain data; no secrets yet.</summary>
public sealed class AppSettings
{
    /// <summary>Serial port last used to connect (e.g. "COM5", "/dev/ttyACM0").</summary>
    public string? SerialPort { get; set; }

    /// <summary>Operator callsign (used by the logger from Phase 3).</summary>
    public string Callsign { get; set; } = "";

    /// <summary>Tuning step for the ▲/▼ buttons, in Hz.</summary>
    public int TuneStepHz { get; set; } = 100;

    /// <summary>Last frequency used on each band, keyed by band name ("40m"), so a band button
    /// returns to where the operator left that band.</summary>
    public Dictionary<string, long> BandMemory { get; set; } = new();

    /// <summary>Operator's own grid square (ADIF MY_GRIDSQUARE), optional.</summary>
    public string MyGrid { get; set; } = "";

    /// <summary>Listen for contacts logged in WSJT-X (UDP). Off until the operator turns it on.</summary>
    public bool WsjtxListen { get; set; }

    /// <summary>WSJT-X UDP Server port (WSJT-X Settings → Reporting).</summary>
    public int WsjtxPort { get; set; } = 2237;
}
