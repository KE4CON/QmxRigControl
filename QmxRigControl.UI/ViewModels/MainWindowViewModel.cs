using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QmxRigControl.Audio;
using QmxRigControl.CatEngine;
using QmxRigControl.Dsp;
using QmxRigControl.RigModel;
using QmxRigControl.Services;

namespace QmxRigControl.UI.ViewModels;

/// <summary>
/// The main window: connection, frequency, band, mode, split/RIT, gains, meters, LCD mirror, CW
/// decoder and the transmit lock. Talks to the radio only through <see cref="Transceiver"/> (P7).
/// Every radio command goes through <see cref="RunAsync"/>, which shows failures in the status line
/// instead of throwing into the UI (P6).
/// </summary>
public sealed partial class MainWindowViewModel : ObservableObject, IWaterfallHost
{
    public static readonly int[] TuneSteps = [10, 100, 1_000, 10_000];
    private const int MaxCwLogLength = 2_000;
    private const double SMeterFullScaleDb = 100;   // UNVERIFIED scale — see CLAUDE.md
    private const double SwrFullScale = 3.0;
    private const double PowerFullScaleW = 10.0;

    private readonly SettingsService _settingsService;
    private readonly AppSettings _settings;
    private readonly IUiDispatcher _ui;
    private Transceiver? _rig;
    private bool _applyingRadioState; // true while copying radio state into properties, so setters don't echo back

    public MainWindowViewModel() : this(new SettingsService(Path.Combine(Path.GetTempPath(), "qmx-design.json")), new ImmediateUiDispatcher())
    {
        // Design-time only.
    }

    public MainWindowViewModel(SettingsService settingsService, IUiDispatcher ui)
    {
        _settingsService = settingsService;
        _ui = ui;
        _settings = settingsService.Load();
        if (settingsService.LastError != null) StatusText = settingsService.LastError;
        _tuneStepHz = TuneSteps.Contains(_settings.TuneStepHz) ? _settings.TuneStepHz : 100;

        foreach (var band in BandPlan.Bands)
            Bands.Add(new BandButtonViewModel(band, SelectBandCommand));
        RefreshPorts();
        SelectedPort = _settings.SerialPort is { } p && Ports.Contains(p) ? p : Ports.FirstOrDefault();
        Waterfall = new WaterfallViewModel(this, _settings, ui);
        _guard = new TransmitGuard(_settings);
    }

    private readonly TransmitGuard _guard;

    // ---------------- Waterfall ----------------

    public WaterfallViewModel Waterfall { get; }

    /// <summary>The window listens for this and shows (or brings forward) the waterfall window.</summary>
    public event EventHandler? OpenWaterfallRequested;

    [RelayCommand]
    private void OpenWaterfall()
    {
        Waterfall.OnRadioState(_rig?.State);
        OpenWaterfallRequested?.Invoke(this, EventArgs.Empty);
    }

    async Task<bool> IWaterfallHost.TuneAsync(long hz)
    {
        bool ok = false;
        await RunAsync(async r => { await r.SetFrequencyAsync(hz, r.State.ReceiveOnVfoB); ok = true; });
        return ok;
    }

    async Task<bool> IWaterfallHost.SetRitAsync(int offsetHz)
    {
        bool ok = false;
        await RunAsync(async r => { await r.SetRitOffsetAsync(offsetHz); ok = true; });
        return ok;
    }

    async Task<bool> IWaterfallHost.SetIqModeAsync(bool on)
    {
        bool ok = false;
        await RunAsync(async r => { await r.SetIqModeAsync(on); ok = true; });
        return ok;
    }

    IReadOnlyList<string> IWaterfallHost.AudioInputs(out string? error)
    {
        error = null;
        try
        {
            return SdlAudio.RecordingDevices().Select(d => d.Name).ToList();
        }
        catch (AudioException ex)
        {
            error = ex.Message;
            return [];
        }
    }

    IIqSource? IWaterfallHost.CreateIqSource(string audioInput, out string? whyNot)
    {
        whyNot = null;
        if (_rig == null)
        {
            whyNot = "Connect the radio (or start a demo) first.";
            return null;
        }
        if (IsDemo) return new PacedSimulatedIqSource(SimulatedIqSource.DemoScene());
        IReadOnlyList<AudioInputDevice> inputs;
        try
        {
            inputs = SdlAudio.RecordingDevices();
        }
        catch (AudioException ex)
        {
            whyNot = ex.Message;
            return null;
        }
        var device = string.IsNullOrEmpty(audioInput)
            ? SdlAudio.GuessRadio(inputs)
            : inputs.FirstOrDefault(d => d.Name == audioInput);
        if (device == null)
        {
            whyNot = string.IsNullOrEmpty(audioInput)
                ? "Couldn't find the radio's sound card (nothing named QMX or QDX). Is the USB cable in? Or pick its input from the list."
                : $"The input \"{audioInput}\" isn't there now. Is the USB cable in? Press ↻ and pick again.";
            return null;
        }
        return new SdlIqSource(device);
    }

    /// <summary>The settings object every window shares (load once, then modify — STACK-DOTNET).</summary>
    public AppSettings Settings => _settings;

    // ---------------- Logbook ----------------

    /// <summary>Set by the app once the log is open; null if the log could not be opened.</summary>
    public LoggerViewModel? Logbook { get; set; }

    /// <summary>The window listens for this and shows (or brings forward) the logbook window.</summary>
    public event EventHandler? OpenLogbookRequested;

    [RelayCommand]
    private void OpenLogbook()
    {
        if (Logbook == null)
        {
            SetStatus("The logbook could not be opened when the program started — see the message above.", error: true);
            return;
        }
        Logbook.OnRadioState(_rig?.State);
        OpenLogbookRequested?.Invoke(this, EventArgs.Empty);
    }

    // ---------------- Connection ----------------

    public ObservableCollection<string> Ports { get; } = new();

    [ObservableProperty] private string? _selectedPort;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsDisconnected))] private bool _isConnected;
    [ObservableProperty] private bool _isDemo;
    [ObservableProperty] private string _radioDescription = "Not connected";
    [ObservableProperty] private string _statusText = "Choose the radio's port and press Connect, or try a demo.";
    [ObservableProperty] private bool _statusIsError;
    [ObservableProperty] private bool _isBusy;

    public bool IsDisconnected => !IsConnected;

    // Capabilities (drive visibility)
    [ObservableProperty] private bool _hasMeters;
    [ObservableProperty] private bool _hasRfGain;
    [ObservableProperty] private bool _hasCw;
    [ObservableProperty] private bool _hasBandCommands;
    [ObservableProperty] private bool _hasLcd;

    [RelayCommand]
    private void RefreshPorts()
    {
        Ports.Clear();
        try
        {
            foreach (var p in TransceiverFactory.AvailableSerialPorts()) Ports.Add(p);
        }
        catch (Exception ex)
        {
            SetStatus($"Could not list serial ports: {ex.Message}", error: true);
        }
    }

    [RelayCommand]
    private Task ConnectAsync()
    {
        if (string.IsNullOrWhiteSpace(SelectedPort))
        {
            SetStatus("Pick the radio's serial port first.", error: true);
            return Task.CompletedTask;
        }
        _settings.SerialPort = SelectedPort;
        return ConnectWithAsync(TransceiverFactory.ForSerialPort(SelectedPort), demo: false);
    }

    [RelayCommand]
    private Task DemoQmxAsync() => ConnectWithAsync(TransceiverFactory.ForDemo(RadioFamily.Qmx), demo: true);

    [RelayCommand]
    private Task DemoQdxAsync() => ConnectWithAsync(TransceiverFactory.ForDemo(RadioFamily.Qdx), demo: true);

    [RelayCommand]
    private async Task DisconnectAsync()
    {
        var rig = _rig;
        if (rig == null) return;
        // Turn I/Q mode off while the radio can still hear us, so its audio works for WSJT-X again.
        if (Waterfall.IsRunning) await Waterfall.StopCaptureAsync(turnOffIqMode: true, "Radio disconnected; the waterfall stopped.");
        _rig = null;
        rig.StateChanged -= OnStateChanged;
        rig.CwDecoded -= OnCwDecoded;
        rig.PollError -= OnPollError;
        try
        {
            if (rig.State.Transmitting) await rig.SetTransmitAsync(false);
        }
        catch (Exception ex) { SetStatus($"Unkey on disconnect failed: {ex.Message}", error: true); }
        await rig.DisconnectAsync();
        await rig.DisposeAsync();
        IsConnected = false;
        Logbook?.OnRadioState(null);
        Waterfall.OnRadioState(null);
        IsDemo = false;
        TransmitUnlocked = false;
        Transmitting = false;
        RadioDescription = "Not connected";
        SetStatus("Disconnected.");
    }

    private async Task ConnectWithAsync(Transceiver rig, bool demo)
    {
        await DisconnectAsync();
        IsBusy = true;
        SetStatus(demo ? "Starting demo radio…" : $"Connecting on {SelectedPort}…");
        try
        {
            await rig.ConnectAsync();
        }
        catch (Exception ex)
        {
            await rig.DisposeAsync();
            IsBusy = false;
            SetStatus($"Could not connect: {ex.Message}", error: true);
            return;
        }

        _rig = rig;
        rig.StateChanged += OnStateChanged;
        rig.CwDecoded += OnCwDecoded;
        rig.PollError += OnPollError;

        var caps = rig.Capabilities;
        HasMeters = caps.Meters;
        HasRfGain = caps.RfGain;
        HasCw = caps.Cw;
        HasBandCommands = caps.BandCommands;
        HasLcd = caps.LcdMirror;
        BuildModeButtons(caps);

        var fw = rig.Firmware!;
        string family = fw.Family == RadioFamily.Qmx ? "QMX / QMX+" : fw.Family == RadioFamily.Qdx ? "QDX" : "Unknown radio";
        // Show exactly what the radio called itself when it isn't the plain manual example (e.g. a QMX+2).
        if (fw.Model.Length > 0 && !fw.Model.Equals("QMX", StringComparison.OrdinalIgnoreCase)) family += $" (reports \"{fw.Model}\")";
        IsDemo = demo;
        RadioDescription = $"{family} · firmware {fw.Version}{(demo ? " · DEMO" : "")}";
        IsConnected = true;
        IsBusy = false;
        CwText = "";
        ApplyState(rig.State);
        SetStatus(demo ? "Demo radio running. Nothing here can transmit on the air." : $"Connected on {SelectedPort}.");
        rig.StartPolling();
        SaveSettings();
    }

    public async Task ShutdownAsync()
    {
        await DisconnectAsync();
        if (Logbook != null) await Logbook.ShutdownAsync();
        _settings.TuneStepHz = TuneStepHz;
        SaveSettings();
    }

    private void SaveSettings()
    {
        if (!_settingsService.TrySave(_settings))
            SetStatus($"Could not save settings to {_settingsService.FilePath}.", error: true);
    }

    // ---------------- Frequency ----------------

    [ObservableProperty] private string _frequencyText = "--.---.---";
    [ObservableProperty] private string _vfoAText = "";
    [ObservableProperty] private string _vfoBText = "";
    [ObservableProperty] private string _bandText = "";
    [ObservableProperty] private string _frequencyEntry = "";
    [ObservableProperty] private bool _receiveOnVfoB;
    [ObservableProperty] private int _tuneStepHz;

    public IReadOnlyList<int> TuneStepOptions => TuneSteps;

    partial void OnTuneStepHzChanged(int value) => _settings.TuneStepHz = value;

    [RelayCommand]
    private Task SetFrequencyAsync()
    {
        if (!TryParseFrequency(FrequencyEntry, out long hz))
        {
            SetStatus($"\"{FrequencyEntry}\" is not a frequency. Type MHz (7.030) or kHz (7030).", error: true);
            return Task.CompletedTask;
        }
        FrequencyEntry = "";
        return RunAsync(r => r.SetFrequencyAsync(hz, ReceiveOnVfoB));
    }

    [RelayCommand] private Task TuneUpAsync() => TuneByAsync(+TuneStepHz);
    [RelayCommand] private Task TuneDownAsync() => TuneByAsync(-TuneStepHz);

    private Task TuneByAsync(int deltaHz) => RunAsync(r =>
    {
        long next = Math.Max(0, r.State.ReceiveFrequencyHz + deltaHz);
        return r.SetFrequencyAsync(next, r.State.ReceiveOnVfoB);
    });

    public ObservableCollection<BandButtonViewModel> Bands { get; } = new();

    [RelayCommand]
    private Task SelectBandAsync(Band? band)
    {
        if (band == null) return Task.CompletedTask;
        return RunAsync(r => r.SetFrequencyAsync(BandPlan.StartFrequency(band, r.State.Mode, _settings.BandMemory), r.State.ReceiveOnVfoB));
    }

    [RelayCommand] private Task BandUpAsync() => RunAsync(r => r.BandUpAsync());
    [RelayCommand] private Task BandDownAsync() => RunAsync(r => r.BandDownAsync());

    // ---------------- Mode, split, RIT ----------------

    public ObservableCollection<ModeButtonViewModel> Modes { get; } = new();

    [ObservableProperty] private string _modeText = "";
    [ObservableProperty] private bool _splitOn;
    [ObservableProperty] private bool _ritOn;
    [ObservableProperty] private string _ritText = "";

    [RelayCommand]
    private Task SelectModeAsync(OperatingMode mode) => RunAsync(r => r.SetModeAsync(mode));

    [RelayCommand] private Task ToggleSplitAsync() => RunAsync(r => r.SetSplitAsync(!r.State.Split));
    [RelayCommand] private Task ToggleRitAsync() => RunAsync(r => r.SetRitAsync(!r.State.RitOn));

    private void BuildModeButtons(RadioCapabilities caps)
    {
        Modes.Clear();
        OperatingMode[] modes = caps.Cw
            ? [OperatingMode.Cw, OperatingMode.CwReverse, OperatingMode.Usb, OperatingMode.Lsb, OperatingMode.Fsk, OperatingMode.Am]
            : [OperatingMode.Usb, OperatingMode.Lsb];
        foreach (var m in modes)
            Modes.Add(new ModeButtonViewModel(m, SelectModeCommand));
    }

    // ---------------- Gains and keyer ----------------

    [ObservableProperty] private double _afGainDb;
    [ObservableProperty] private int _rfGainDb;
    [ObservableProperty] private int _keyerWpm;

    private readonly LatestValueSender<double> _afSender = new();
    private readonly LatestValueSender<int> _rfSender = new();
    private readonly LatestValueSender<int> _wpmSender = new();

    partial void OnAfGainDbChanged(double value)
    {
        if (!_applyingRadioState) _afSender.Send(value, v => RunAsync(r => r.SetAfGainAsync(v)));
    }

    partial void OnRfGainDbChanged(int value)
    {
        if (!_applyingRadioState) _rfSender.Send(value, v => RunAsync(r => r.SetRfGainAsync(v)));
    }

    partial void OnKeyerWpmChanged(int value)
    {
        if (!_applyingRadioState) _wpmSender.Send(value, v => RunAsync(r => r.SetKeyerSpeedAsync(v)));
    }

    // ---------------- Meters, LCD, CW decoder ----------------

    [ObservableProperty] private double _sMeterPercent;
    [ObservableProperty] private string _sMeterText = "";
    [ObservableProperty] private double _swrPercent;
    [ObservableProperty] private string _swrText = "";
    [ObservableProperty] private double _powerPercent;
    [ObservableProperty] private string _powerText = "";
    [ObservableProperty] private string _lcdText = "";
    [ObservableProperty] private string _cwText = "";

    [RelayCommand] private void ClearCw() => CwText = "";

    // ---------------- Transmit (P8: locked by default) ----------------

    [ObservableProperty, NotifyPropertyChangedFor(nameof(TransmitLockText))] private bool _transmitUnlocked;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PttText))] private bool _transmitting;

    public string TransmitLockText => TransmitUnlocked ? "TX unlocked — click to lock" : "TX locked — click to unlock";
    public string PttText => Transmitting ? "TRANSMITTING — click to stop" : "PTT";

    // High-SWR stop (Phase 3B): latched until the operator clears it.
    [ObservableProperty] private bool _swrStopped;
    [ObservableProperty] private string _swrStopText = "";

    [RelayCommand]
    private void ClearSwrStop()
    {
        _guard.ClearSwrTrip();
        SwrStopped = false;
        SwrStopText = "";
        SetStatus("SWR stop cleared. Transmit is still locked; unlock it when you're ready.");
    }

    private async Task StopForHighSwrAsync()
    {
        bool first = !SwrStopped;
        SwrStopped = true;
        SwrStopText = $"Stopped: SWR {_guard.TrippedSwr:0.0}:1 (limit {_guard.SwrCutoff:0.0}:1). Check the antenna, then clear.";
        TransmitUnlocked = false;
        if (_rig != null) _rig.TransmitAllowed = false;
        await RunAsync(r => r.SetTransmitAsync(false));
        if (first) SetStatus($"High SWR ({_guard.TrippedSwr:0.0}:1): transmit stopped and locked. Check the antenna and feed line, then press Clear SWR stop.", error: true);
    }

    [RelayCommand]
    private Task ToggleTransmitLockAsync()
    {
        if (!TransmitUnlocked && SwrStopped)
        {
            SetStatus("Transmit stays locked after a high-SWR stop. Check the antenna, then press Clear SWR stop.", error: true);
            return Task.CompletedTask;
        }
        TransmitUnlocked = !TransmitUnlocked;
        if (_rig != null) _rig.TransmitAllowed = TransmitUnlocked;
        // Locking while keyed unkeys at once.
        return !TransmitUnlocked && Transmitting ? RunAsync(r => r.SetTransmitAsync(false)) : Task.CompletedTask;
    }

    [RelayCommand]
    private Task TogglePttAsync()
    {
        if (!Transmitting && !TransmitUnlocked)
        {
            SetStatus("Transmit is locked. Unlock it first.", error: true);
            return Task.CompletedTask;
        }
        if (!Transmitting && _rig != null && _guard.CheckBeforeTransmit(_rig.State) is { } why)
        {
            SetStatus(why, error: true);
            return Task.CompletedTask;
        }
        return RunAsync(r => r.SetTransmitAsync(!r.State.Transmitting));
    }

    // ---------------- Plumbing ----------------

    private void OnStateChanged(object? sender, RadioState state) => _ui.Post(() =>
    {
        if (ReferenceEquals(sender, _rig)) ApplyState(state);
    });

    private void OnCwDecoded(object? sender, string text) => _ui.Post(() =>
    {
        string next = CwText + text;
        CwText = next.Length > MaxCwLogLength ? next[^MaxCwLogLength..] : next;
    });

    private void OnPollError(object? sender, Exception ex) => _ui.Post(() => SetStatus($"Radio not answering: {ex.Message}", error: true));

    internal void ApplyState(RadioState s)
    {
        _applyingRadioState = true;
        try
        {
            ReceiveOnVfoB = s.ReceiveOnVfoB;
            FrequencyText = FormatFrequency(s.ReceiveFrequencyHz);
            VfoAText = "A  " + FormatFrequency(s.VfoAHz);
            VfoBText = "B  " + FormatFrequency(s.VfoBHz);
            var band = BandPlan.Find(s.ReceiveFrequencyHz);
            BandText = band?.Name ?? "out of band";
            if (band != null) _settings.BandMemory[band.Name] = s.ReceiveFrequencyHz;
            foreach (var b in Bands) b.IsCurrent = band != null && b.Band.Name == band.Name;

            ModeText = s.Mode.DisplayName();
            foreach (var m in Modes) m.IsCurrent = m.Mode == s.Mode;
            SplitOn = s.Split;
            RitOn = s.RitOn;
            RitText = s.RitOn ? $"RIT {s.RitOffsetHz:+0;-0;0} Hz" : "RIT off";
            Transmitting = s.Transmitting;

            if (s.AfGainDb is { } af) AfGainDb = af;
            if (s.RfGainDb is { } rf) RfGainDb = rf;
            if (s.KeyerWpm is { } wpm) KeyerWpm = wpm;

            SMeterPercent = s.SMeterDb is { } sm ? Math.Clamp(sm / SMeterFullScaleDb * 100, 0, 100) : 0;
            SMeterText = s.SMeterDb is { } smv ? $"{smv} dB" : "";
            SwrPercent = s.Swr is { } swr ? Math.Clamp((swr - 1) / (SwrFullScale - 1) * 100, 0, 100) : 0;
            SwrText = s.Swr is { } swrv ? $"{swrv:0.00}:1" : "—";
            PowerPercent = s.PowerWatts is { } pw ? Math.Clamp(pw / PowerFullScaleW * 100, 0, 100) : 0;
            PowerText = s.PowerWatts is { } pwv ? $"{pwv:0.0} W" : "";
            LcdText = s.LcdText ?? "";
            Logbook?.OnRadioState(s);
            Waterfall.OnRadioState(s);
            if (_guard.Observe(s)) _ = StopForHighSwrAsync();
        }
        finally
        {
            _applyingRadioState = false;
        }
    }

    /// <summary>Run a radio command; show any failure in the status line (P6).</summary>
    private async Task RunAsync(Func<Transceiver, Task> action)
    {
        var rig = _rig;
        if (rig == null)
        {
            SetStatus("Not connected.", error: true);
            return;
        }
        try
        {
            await action(rig);
            if (StatusIsError) SetStatus(IsDemo ? "Demo radio running." : "Connected.");
        }
        catch (TransmitNotAllowedException ex) { SetStatus(ex.Message, error: true); }
        catch (NotSupportedException ex) { SetStatus(ex.Message, error: true); }
        catch (CatException ex) { SetStatus(ex.Message, error: true); }
        catch (ArgumentException ex) { SetStatus(ex.Message, error: true); }
    }

    private void SetStatus(string text, bool error = false)
    {
        StatusText = text;
        StatusIsError = error;
    }

    /// <summary>"7.030.000" style (MHz.kHz.Hz), like the radio's own display.</summary>
    public static string FormatFrequency(long hz)
    {
        if (hz <= 0) return "--.---.---";
        long mhz = hz / 1_000_000, khz = hz / 1_000 % 1_000, rest = hz % 1_000;
        return $"{mhz}.{khz:000}.{rest:000}";
    }

    /// <summary>Accepts MHz ("7.030", "14.0745") or kHz ("7030", "14074.5"), dots or commas.</summary>
    public static bool TryParseFrequency(string? text, out long hz)
    {
        hz = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        string t = text.Trim().Replace(',', '.');
        if (!decimal.TryParse(t, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal v) || v <= 0)
            return false;
        decimal result = v < 1_000 ? v * 1_000_000 : v < 1_000_000 ? v * 1_000 : v;
        if (result > CatCommandBuilder.MaxFrequencyHz) return false;
        hz = (long)Math.Round(result);
        return true;
    }
}

/// <summary>A band button. Classes "on" when the radio is in this band.</summary>
public sealed partial class BandButtonViewModel(Band band, IAsyncRelayCommand<Band?> select) : ObservableObject
{
    public Band Band { get; } = band;
    public string Name => Band.Name;
    public IAsyncRelayCommand<Band?> Select { get; } = select;
    [ObservableProperty] private bool _isCurrent;
}

/// <summary>A mode button. Classes "on" when it is the radio's mode.</summary>
public sealed partial class ModeButtonViewModel(OperatingMode mode, IAsyncRelayCommand<OperatingMode> select) : ObservableObject
{
    public OperatingMode Mode { get; } = mode;
    public string Name => Mode.DisplayName();
    public IAsyncRelayCommand<OperatingMode> Select { get; } = select;
    [ObservableProperty] private bool _isCurrent;
}
