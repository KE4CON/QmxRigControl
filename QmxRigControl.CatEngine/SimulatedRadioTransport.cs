using System.Globalization;
using System.Text;

namespace QmxRigControl.CatEngine;

/// <summary>
/// A pretend QMX or QDX for demo mode and tests. It answers the commands this app sends, in the
/// formats the QRP Labs manuals document, and never touches hardware — so demo mode can never key a
/// real transmitter (P8). Replies are raised asynchronously, like a real port.
/// </summary>
public sealed class SimulatedRadioTransport : ICatTransport
{
    private readonly object _gate = new();
    private readonly object _deliveryGate = new();
    private Task _delivery = Task.CompletedTask;
    private readonly CatFrameParser _parser = new();
    private readonly RadioFamily _family;

    public SimulatedRadioTransport(RadioFamily family = RadioFamily.Qmx)
    {
        _family = family == RadioFamily.Unknown ? RadioFamily.Qmx : family;
        Mode = _family == RadioFamily.Qdx ? OperatingMode.Usb : OperatingMode.Cw;
        if (_family == RadioFamily.Qdx) VfoAHz = 7_074_000; // a QDX lives on FT8
    }

    // Simulated radio state (public so tests can inspect and steer it).
    public long VfoAHz { get; set; } = 7_030_000;
    public long VfoBHz { get; set; } = 7_074_000;
    public OperatingMode Mode { get; set; }
    public bool Transmitting { get; private set; }
    public bool Split { get; set; }
    public bool IqMode { get; set; }
    /// <summary>SWR the simulated radio reports while transmitting, ×100 (115 = 1.15:1). Tests raise it.</summary>
    public int SwrHundredths { get; set; } = 115;
    public bool RitOn { get; set; }
    public int RitHz { get; set; }
    public int AfGainSteps { get; set; } = 91;
    public int RfGainDb { get; set; } = 63;
    public int KeyerWpm { get; set; } = 18;
    public int SMeterDb { get; set; } = 30;
    public int Band { get; set; } = 2;
    public string CwDecoded { get; set; } = "";
    public string LastCwSent { get; private set; } = "";
    public List<string> Received { get; } = new();
    /// <summary>Command codes this pretend radio answers with "?;" (to test error handling).</summary>
    public HashSet<string> Refuse { get; } = new();

    public bool IsOpen { get; private set; }
    public event EventHandler<byte[]>? DataReceived;

    public Task OpenAsync(CancellationToken ct = default) { IsOpen = true; return Task.CompletedTask; }
    public Task CloseAsync() { IsOpen = false; return Task.CompletedTask; }
    public ValueTask DisposeAsync() { IsOpen = false; return ValueTask.CompletedTask; }

    public Task WriteAsync(byte[] data, CancellationToken ct = default)
    {
        if (!IsOpen) throw new InvalidOperationException("Transport is not open.");
        var replies = new StringBuilder();
        lock (_gate)
        {
            foreach (var cmd in _parser.Feed(data))
            {
                Received.Add(cmd.ToString());
                string? reply = Handle(cmd);
                if (reply != null) replies.Append(reply).Append(CatCommands.Terminator);
            }
        }
        if (replies.Length > 0)
        {
            byte[] bytes = Encoding.ASCII.GetBytes(replies.ToString());
            // Deliver asynchronously like a real port, but strictly in the order the commands were written:
            // a serial port never reorders bytes. (Separate Task.Run calls could, which once let an "ID020;"
            // overtake the "?;" before it — TransceiverTests.RadioErrorReplySurfacesAsCatException, CI 2026-12-25.)
            lock (_deliveryGate)
                _delivery = _delivery.ContinueWith(_ => DataReceived?.Invoke(this, bytes),
                    CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }
        return Task.CompletedTask;
    }

    private bool IsQmx => _family == RadioFamily.Qmx;

    private string? Handle(CatResponse c)
    {
        string p = c.Payload;
        bool get = p.Length == 0;
        string F(long hz) => hz.ToString("D11", CultureInfo.InvariantCulture);
        string Err = CatCommands.ErrorReply;
        if (Refuse.Contains(c.Command)) return Err;

        switch (c.Command)
        {
            case CatCommands.Identity: return get ? "ID" + CatCommands.Ts480Id : null;
            case CatCommands.FirmwareVersion: return IsQmx ? "VN1_04_003QMX" : "VN1_08";
            case CatCommands.VfoA:
                if (get) return "FA" + F(VfoAHz);
                if (!long.TryParse(p, out var a)) return Err;
                VfoAHz = a; return null;
            case CatCommands.VfoB:
                if (get) return "FB" + F(VfoBHz);
                if (!long.TryParse(p, out var b)) return Err;
                VfoBHz = b; return null;
            case CatCommands.Mode:
                if (get) return "MD" + (int)Mode;
                var m = OperatingModeExtensions.FromCatDigit(p[0]);
                if (m == OperatingMode.Unknown || (!IsQmx && m is not (OperatingMode.Usb or OperatingMode.Lsb))) return Err;
                Mode = m; return null;
            case CatCommands.TransmitState:
                if (get) return "TQ" + (Transmitting ? 1 : 0);
                Transmitting = p == "1"; return null;
            case CatCommands.Transmit: Transmitting = true; return null;
            case CatCommands.Receive: Transmitting = false; return null;
            case CatCommands.IqMode:
                if (get) return "Q9" + (IqMode ? 1 : 0);
                IqMode = p == "1"; return null;
            case CatCommands.Split:
                if (get) return "SP" + (Split ? 1 : 0);
                Split = p == "1"; return null;
            case CatCommands.RitOn:
                if (get) return "RT" + (RitOn ? 1 : 0);
                RitOn = p == "1"; return null;
            case CatCommands.RitUp: RitHz = int.Parse(p, CultureInfo.InvariantCulture); return null;
            case CatCommands.RitDown: RitHz = -int.Parse(p, CultureInfo.InvariantCulture); return null;
            case CatCommands.Information:
                return "IF" + F(VfoAHz) + "     " + RitHz.ToString("+0000;-0000", CultureInfo.InvariantCulture)
                    + (RitOn ? '1' : '0') + "0000" + (Transmitting ? '1' : '0') + (int)Mode + "00"
                    + (Split ? '1' : '0') + "000 ";
            case CatCommands.AfGain:
                if (get || p == "0") return "AG0" + AfGainSteps.ToString("D3", CultureInfo.InvariantCulture);
                AfGainSteps = int.Parse(p, CultureInfo.InvariantCulture); return null;
        }

        if (!IsQmx) return Err; // everything below is QMX-only

        switch (c.Command)
        {
            case CatCommands.Model: return "OMQC";
            case CatCommands.RfGain:
                if (get) return "RG" + RfGainDb.ToString("D3", CultureInfo.InvariantCulture);
                RfGainDb = int.Parse(p, CultureInfo.InvariantCulture); return null;
            case CatCommands.KeyerSpeed:
                if (get) return "KS" + KeyerWpm.ToString("D3", CultureInfo.InvariantCulture);
                KeyerWpm = int.Parse(p, CultureInfo.InvariantCulture); return null;
            case CatCommands.SMeter: return "SM" + SMeterDb.ToString("D3", CultureInfo.InvariantCulture);
            case CatCommands.Swr: return Transmitting ? "SW" + SwrHundredths.ToString(CultureInfo.InvariantCulture) : "SW";
            case CatCommands.Power: return "PC" + (Transmitting ? "45" : "0");
            case CatCommands.BandNumber:
                if (get) return "BN" + Band;
                Band = int.Parse(p, CultureInfo.InvariantCulture); return null;
            case CatCommands.BandUp: Band++; return null;
            case CatCommands.BandDown: Band = Math.Max(0, Band - 1); return null;
            case CatCommands.RitClear: RitHz = 0; return null;
            case CatCommands.LcdText:
                string lcd = $"{VfoAHz / 1000.0,10:F3} {Mode.DisplayName(),-5}";
                return "LC" + lcd.PadRight(32)[..32];
            case CatCommands.SendCw:
                if (get) return "KY0";
                LastCwSent = p.TrimStart(); return null;
            case CatCommands.CwDecodeBuffer:
                string text = CwDecoded; CwDecoded = "";
                return "TB0" + text.Length.ToString("D2", CultureInfo.InvariantCulture) + text;
        }
        return Err;
    }
}
