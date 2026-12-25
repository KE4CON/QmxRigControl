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

    // ---------------- Waterfall ----------------

    /// <summary>Waterfall colours: "Classic", "Amber" or "Grey".</summary>
    public string WaterfallPalette { get; set; } = "Classic";

    /// <summary>Darkest colour at this level (dBFS), when automatic levels are off.</summary>
    public double WaterfallFloorDb { get; set; } = -110;

    /// <summary>dB from darkest to brightest colour ("contrast": smaller is punchier).</summary>
    public double WaterfallRangeDb { get; set; } = 60;

    /// <summary>Follow the noise floor automatically.</summary>
    public bool WaterfallAutoLevels { get; set; } = true;

    /// <summary>Swap the I and Q channels (mirrors the spectrum). Which way the radio sends them is
    /// UNVERIFIED, so this is a setting rather than a constant.</summary>
    public bool WaterfallSwapIq { get; set; }

    /// <summary>RF frequency of the middle of the I/Q signal, minus the dial frequency. UNVERIFIED on a real
    /// radio; 0 until measured.</summary>
    public int IqCenterOffsetHz { get; set; }

    /// <summary>The sound-card input the radio's I/Q comes in on, by the name the system gives it.
    /// Empty = pick the one with QMX/QDX in its name.</summary>
    public string IqAudioDevice { get; set; } = "";
}
