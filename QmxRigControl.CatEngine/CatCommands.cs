namespace QmxRigControl.CatEngine;

/// <summary>
/// The two-letter CAT command codes the QMX/QMX+ and QDX understand. Kenwood TS-480 style:
/// every command is ASCII and ends with ';'. The radio never wants a CR or LF — an incoming CR switches
/// the port into the radio's terminal (menu) mode.
/// Sources: QRP Labs "QMX CAT" manual for firmware 1_04_003 (qrp-labs.com/images/qmx/manuals/
/// cat_1_04_003.pdf) and the QDX operating manual for firmware 1_08, section 4.10.
/// </summary>
public static class CatCommands
{
    public const char Terminator = ';';

    /// <summary>The radio's reply to a command it cannot carry out (both manuals: "?;").</summary>
    public const string ErrorReply = "?";

    // --- Frequency, VFO, band (QMX + QDX unless marked) ---
    public const string VfoA = "FA";
    public const string VfoB = "FB";
    public const string ReceiveVfo = "FR";
    public const string TransmitVfo = "FT";
    public const string Split = "SP";
    /// <summary>I/Q mode, QMX and QDX: "Q91;" on, "Q90;" off, "Q9;" asks. Session only (not EEPROM).
    /// Raw I and Q go to the USB sound card. The exact set syntax is UNVERIFIED on hardware (CLAUDE.md).</summary>
    public const string IqMode = "Q9";
    /// <summary>QMX only.</summary>
    public const string BandNumber = "BN";
    /// <summary>QMX only, set-only.</summary>
    public const string BandUp = "BU";
    /// <summary>QMX only, set-only.</summary>
    public const string BandDown = "BD";
    /// <summary>QMX only.</summary>
    public const string TuneRate = "TR";

    // --- Mode and transmit ---
    public const string Mode = "MD";
    public const string TransmitState = "TQ";
    /// <summary>Set-only: same as TQ1.</summary>
    public const string Transmit = "TX";
    /// <summary>Set-only: same as TQ0 (a hard switch-off).</summary>
    public const string Receive = "RX";

    // --- RIT ---
    public const string RitOn = "RT";
    public const string RitUp = "RU";
    public const string RitDown = "RD";
    /// <summary>QMX only, set-only.</summary>
    public const string RitClear = "RC";

    // --- Gains and meters ---
    public const string AfGain = "AG";
    /// <summary>QMX only.</summary>
    public const string RfGain = "RG";
    /// <summary>QMX only: S-meter in dB.</summary>
    public const string SMeter = "SM";
    /// <summary>QMX only: SWR in hundredths ("SW121;" = 1.21:1); "SW;" while receiving.</summary>
    public const string Swr = "SW";
    /// <summary>QMX only: output power in tenths of a watt ("PC45;" = 4.5 W).</summary>
    public const string Power = "PC";

    // --- Status / identity ---
    public const string Information = "IF";
    public const string AutoInformation = "AI";
    public const string Identity = "ID";
    public const string FirmwareVersion = "VN";
    /// <summary>QMX only.</summary>
    public const string Model = "OM";
    /// <summary>QMX only: the 32-character LCD text.</summary>
    public const string LcdText = "LC";

    // --- CW (QMX only) ---
    public const string KeyerSpeed = "KS";
    public const string SendCw = "KY";
    public const string CwDecodeBuffer = "TB";

    /// <summary>Reply to ID; (both radios answer as a Kenwood TS-480).</summary>
    public const string Ts480Id = "020";
}
