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

    // ---------------- Transmit protection ----------------

    /// <summary>Stop transmitting and lock transmit if the SWR reaches this (QMX/QMX+ only; 1.5–10).</summary>
    public double SwrCutoff { get; set; } = 3.0;

    /// <summary>Refuse to transmit outside the band edges (dial plus the audio tone in SSB/digital).</summary>
    public bool BandCheck { get; set; } = true;

    // ---------------- Waterfall ----------------

    /// <summary>Waterfall colours: "Classic", "Amber" or "Grey".</summary>
    public string WaterfallPalette { get; set; } = "Classic";

    /// <summary>Darkest colour at this level (dBFS), when automatic levels are off.</summary>
    public double WaterfallFloorDb { get; set; } = -110;

    /// <summary>dB from darkest to brightest colour ("contrast": smaller is punchier).</summary>
    public double WaterfallRangeDb { get; set; } = 70;

    /// <summary>Follow the noise floor automatically.</summary>
    public bool WaterfallAutoLevels { get; set; } = true;

    /// <summary>Swap the I and Q channels (mirrors the spectrum). Which way the radio sends them is
    /// UNVERIFIED, so this is a setting rather than a constant.</summary>
    public bool WaterfallSwapIq { get; set; }

    /// <summary>RF frequency of the middle of the I/Q signal, minus the dial frequency. UNVERIFIED on a real
    /// radio; 0 until measured.</summary>
    public int IqCenterOffsetHz { get; set; }

    /// <summary>Waterfall width (zoom), Hz: 48000 down to 2000.</summary>
    public int WaterfallSpanHz { get; set; } = 48_000;

    /// <summary>Keep the picture still while tuning (the dial marker moves) until the dial nears an edge.</summary>
    public bool WaterfallHoldStill { get; set; } = true;

    /// <summary>A click lands on the strongest signal within 300 Hz.</summary>
    public bool WaterfallSnap { get; set; } = true;

    /// <summary>0 (off) … 0.9 (very smooth).</summary>
    public double WaterfallSmoothing { get; set; } = 0.3;

    /// <summary>Take the sound card's curve out of the noise floor.</summary>
    public bool WaterfallFlatten { get; set; }

    /// <summary>Show a slowly falling peak trace on the spectrum.</summary>
    public bool WaterfallPeakHold { get; set; }

    /// <summary>The sound-card input the radio's I/Q comes in on, by the name the system gives it.
    /// Empty = pick the one with QMX/QDX in its name.</summary>
    public string IqAudioDevice { get; set; } = "";
}
