using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QmxRigControl.CatEngine;
using QmxRigControl.Dsp;
using QmxRigControl.RigModel;
using QmxRigControl.Services;

namespace QmxRigControl.UI.ViewModels;

/// <summary>What the waterfall needs from the rest of the program. The main window provides it, so
/// the waterfall never talks to the radio itself (P7) and every failure lands in one status line.</summary>
public interface IWaterfallHost
{
    /// <summary>Put the radio's dial on this frequency. Returns false (and has shown why) on failure.</summary>
    Task<bool> TuneAsync(long hz);

    /// <summary>Set RIT to this offset from the dial and turn it on. Returns false (and has shown why) on failure.</summary>
    Task<bool> SetRitAsync(int offsetHz);

    /// <summary>Turn the radio's I/Q mode on or off. Returns false (and has shown why) on failure.</summary>
    Task<bool> SetIqModeAsync(bool on);

    /// <summary>A source of I/Q samples for the connected radio, or null with the reason.
    /// <paramref name="audioInput"/> is the chosen sound-card input (empty = guess the radio's).</summary>
    IIqSource? CreateIqSource(string audioInput, out string? whyNot);

    /// <summary>The sound-card inputs to choose from (empty list with the reason if they can't be listed).</summary>
    IReadOnlyList<string> AudioInputs(out string? error);
}

/// <summary>
/// The live waterfall: starts I/Q mode and capture, turns samples into lines (<see cref="IqSpectrum"/>),
/// keeps the history, and tunes the radio when a line is clicked. Capture runs only while the window is
/// open and Start has been pressed; Stop (or closing the window) turns the radio's I/Q mode back off so
/// its USB audio works for WSJT-X again.
/// </summary>
public sealed partial class WaterfallViewModel : ObservableObject
{
    public const int FftSize = 2048;
    public const int HistoryLines = 600;
    public static readonly string[] PaletteNames = ["Classic", "Amber", "Grey"];
    /// <summary>Zoom steps: the width of the picture, Hz (Tab5: 48 kHz down to 2 kHz).</summary>
    public static readonly int[] Spans = [48_000, 24_000, 12_000, 6_000, 3_000, 2_000];
    private const double EdgeMargin = 0.1; // the picture recentres when the dial gets this close to an edge

    private readonly IWaterfallHost _host;
    private readonly AppSettings _settings;
    private readonly IUiDispatcher _ui;
    private IIqSource? _source;
    private IqSpectrum? _spectrum;
    private readonly SpectrumProcessor _processor = new();
    private double _noiseEstimate = double.NaN;
    private int _generation; // lines from a stopped capture are dropped

    public WaterfallViewModel(IWaterfallHost host, AppSettings settings, IUiDispatcher ui)
    {
        _host = host;
        _settings = settings;
        _ui = ui;
        _paletteName = PaletteNames.Contains(settings.WaterfallPalette) ? settings.WaterfallPalette : "Classic";
        Palette = MakePalette(_paletteName);
        _floorDb = Math.Clamp(settings.WaterfallFloorDb, MinFloorDb, MaxFloorDb);
        _rangeDb = Math.Clamp(settings.WaterfallRangeDb, MinRangeDb, MaxRangeDb);
        _autoLevels = settings.WaterfallAutoLevels;
        _swapIq = settings.WaterfallSwapIq;
        Palette.FloorDb = _floorDb;
        Palette.RangeDb = _rangeDb;
        _spanHz = Spans.Contains(settings.WaterfallSpanHz) ? settings.WaterfallSpanHz : Spans[0];
        _holdStill = settings.WaterfallHoldStill;
        _snapToSignal = settings.WaterfallSnap;
        _smoothing = Math.Clamp(settings.WaterfallSmoothing, 0, 0.9);
        _flatten = settings.WaterfallFlatten;
        _peakHold = settings.WaterfallPeakHold;
        _processor.Smoothing = _smoothing;
        _processor.Flatten = _flatten;
        _processor.PeakHold = _peakHold;
    }

    public const double MinFloorDb = -160, MaxFloorDb = -20, MinRangeDb = 10, MaxRangeDb = 120;

    public WaterfallHistory History { get; } = new(HistoryLines);
    public WaterfallPalette Palette { get; private set; }

    /// <summary>Raised on the UI thread when a line is added or the look changes; the view redraws.</summary>
    public event EventHandler? Changed;

    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private bool _isConnected;
    [ObservableProperty] private string _statusText = "Press Start to see the band.";
    [ObservableProperty] private bool _statusIsError;
    [ObservableProperty] private long _dialHz;
    [ObservableProperty] private OperatingMode _mode;
    [ObservableProperty] private int _sampleRate = 48_000;
    [ObservableProperty] private string _paletteName;
    [ObservableProperty] private double _floorDb;
    [ObservableProperty] private double _rangeDb;
    [ObservableProperty] private bool _autoLevels;
    [ObservableProperty] private bool _swapIq;
    [ObservableProperty] private string _cursorText = "";
    [ObservableProperty] private string? _selectedAudioInput;
    [ObservableProperty] private int _spanHz;
    [ObservableProperty] private bool _holdStill;
    [ObservableProperty] private bool _snapToSignal;
    [ObservableProperty] private bool _clickSetsRit;
    [ObservableProperty] private double _smoothing;
    [ObservableProperty] private bool _flatten;
    [ObservableProperty] private bool _peakHold;

    /// <summary>RF frequency at the middle of the picture. Stays put while tuning (if HoldStill) until the
    /// dial nears an edge; follows the dial otherwise.</summary>
    public double ViewCenterHz { get; private set; }
    public double ViewLowHz => ViewCenterHz - SpanHz / 2.0;
    public double ViewHighHz => ViewCenterHz + SpanHz / 2.0;
    public string SpanText => SpanHz >= 1000 ? $"{SpanHz / 1000} kHz" : $"{SpanHz} Hz";

    /// <summary>The peak-hold trace for the newest line (null when off).</summary>
    public float[]? PeakLine => _processor.Peak;

    [RelayCommand] private void ZoomIn() => Zoom(+1);
    [RelayCommand] private void ZoomOut() => Zoom(-1);

    /// <summary>One zoom step in (+1) or out (−1), keeping <paramref name="aroundHz"/> (default: the
    /// middle) where it is on screen, so a wheel or pinch zooms on the spot under the finger.</summary>
    public void Zoom(int steps, double? aroundHz = null)
    {
        int i = Math.Clamp(Array.IndexOf(Spans, SpanHz) + steps, 0, Spans.Length - 1);
        int next = Spans[i];
        if (next == SpanHz) return;
        double anchor = aroundHz ?? ViewCenterHz;
        double ratio = (double)next / SpanHz;
        SpanHz = next;
        SetView(anchor + (ViewCenterHz - anchor) * ratio);
    }

    [RelayCommand] private void PanLeft() => SetView(ViewCenterHz - SpanHz / 4.0);
    [RelayCommand] private void PanRight() => SetView(ViewCenterHz + SpanHz / 4.0);
    [RelayCommand] private void CenterOnDial() => SetView(DialHz);
    [RelayCommand] private void ToggleHoldStill() => HoldStill = !HoldStill;
    [RelayCommand] private void ToggleSnap() => SnapToSignal = !SnapToSignal;
    [RelayCommand] private void ToggleClickSetsRit() => ClickSetsRit = !ClickSetsRit;
    [RelayCommand] private void ToggleFlatten() => Flatten = !Flatten;
    [RelayCommand] private void TogglePeakHold() => PeakHold = !PeakHold;

    /// <summary>Move the picture, keeping it inside what the I/Q signal covers.</summary>
    private void SetView(double centerHz)
    {
        double half = SampleRate / 2.0 - SpanHz / 2.0;
        ViewCenterHz = Math.Clamp(centerHz, CenterHz - half, CenterHz + half);
        OnPropertyChanged(nameof(ViewCenterHz));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>After a retune: hold the picture still unless the dial nears an edge (or HoldStill is off).</summary>
    private void FollowDial()
    {
        double margin = SpanHz * EdgeMargin;
        bool onScreen = DialHz >= ViewLowHz + margin && DialHz <= ViewHighHz - margin;
        // When the picture is as wide as the I/Q signal it has to move with it.
        bool full = SpanHz >= SampleRate;
        if (!HoldStill || !onScreen || full || ViewCenterHz == 0) SetView(DialHz);
        else SetView(ViewCenterHz);
    }

    partial void OnSpanHzChanged(int value) { _settings.WaterfallSpanHz = value; OnPropertyChanged(nameof(SpanText)); }
    partial void OnHoldStillChanged(bool value) { _settings.WaterfallHoldStill = value; if (!value) SetView(DialHz); }
    partial void OnSnapToSignalChanged(bool value) => _settings.WaterfallSnap = value;
    partial void OnSmoothingChanged(double value) { _settings.WaterfallSmoothing = value; _processor.Smoothing = value; }
    partial void OnFlattenChanged(bool value) { _settings.WaterfallFlatten = value; _processor.Flatten = value; }
    partial void OnPeakHoldChanged(bool value) { _settings.WaterfallPeakHold = value; _processor.PeakHold = value; Changed?.Invoke(this, EventArgs.Empty); }

    /// <summary>Sound-card inputs; the first entry, <see cref="AutomaticInput"/>, means "find the radio".</summary>
    public System.Collections.ObjectModel.ObservableCollection<string> AudioInputs { get; } = new();
    public const string AutomaticInput = "Find the radio automatically";

    [RelayCommand]
    private void RefreshAudioInputs()
    {
        var names = _host.AudioInputs(out string? error);
        AudioInputs.Clear();
        AudioInputs.Add(AutomaticInput);
        foreach (var n in names) AudioInputs.Add(n);
        string want = _settings.IqAudioDevice;
        SelectedAudioInput = !string.IsNullOrEmpty(want) && AudioInputs.Contains(want) ? want : AutomaticInput;
        if (error != null) SetStatus(error, error: true);
    }

    partial void OnSelectedAudioInputChanged(string? value)
    {
        if (value == null) return;
        _settings.IqAudioDevice = value == AutomaticInput ? "" : value;
    }

    public bool CanStart => IsConnected && !IsRunning;

    /// <summary>RF frequency of the middle of the I/Q signal.</summary>
    public long CenterHz => DialHz + _settings.IqCenterOffsetHz;

    public SpectrumAxis Axis => new(CenterHz, SampleRate, FftSize);

    /// <summary>The band the dial is in, for the band-plan strip (null = outside every band).</summary>
    public Band? CurrentBand => BandPlan.Find(DialHz);

    partial void OnSampleRateChanged(int value) => FollowDial();

    /// <summary>Called by the main window with every radio state (null = disconnected).</summary>
    public void OnRadioState(RadioState? state)
    {
        if (state == null)
        {
            IsConnected = false;
            if (IsRunning) _ = StopCaptureAsync(turnOffIqMode: false, "Radio disconnected; the waterfall stopped.");
            return;
        }
        IsConnected = true;
        Mode = state.Mode;
        if (DialHz != state.ReceiveFrequencyHz)
        {
            long before = DialHz;
            DialHz = state.ReceiveFrequencyHz;
            if (_source is PacedSimulatedIqSource sim) sim.Simulator.CenterHz = CenterHz;
            if (Math.Abs(DialHz - before) > SampleRate) _processor.Reset(); // a new band: old smoothing/peaks mean nothing
            OnPropertyChanged(nameof(CenterHz));
            OnPropertyChanged(nameof(CurrentBand));
            FollowDial(); // raises Changed
        }
    }

    partial void OnIsRunningChanged(bool value) { OnPropertyChanged(nameof(CanStart)); StartCommand.NotifyCanExecuteChanged(); }
    partial void OnIsConnectedChanged(bool value) { OnPropertyChanged(nameof(CanStart)); StartCommand.NotifyCanExecuteChanged(); }

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        var source = _host.CreateIqSource(_settings.IqAudioDevice, out string? whyNot);
        if (source == null)
        {
            SetStatus(whyNot ?? "No I/Q source is available.", error: true);
            return;
        }
        if (!await _host.SetIqModeAsync(true))
        {
            source.Dispose();
            SetStatus("The radio did not accept I/Q mode (CAT Q9), so the waterfall can't start. Older firmware may not have it; the QRP Labs CAT manual 1_04_003 lists it.", error: true);
            return;
        }

        int generation = ++_generation;
        _spectrum = new IqSpectrum(FftSize) { SwapIq = SwapIq, Averaging = 2 };
        _spectrum.LineReady += line => _ui.Post(() => AddLine(line, generation));
        var spectrum = _spectrum;
        source.Samples += block => spectrum.AddInterleaved(block); // audio thread; IqSpectrum is single-threaded and so is this
        source.Failed += ex => _ui.Post(() => _ = StopCaptureAsync(turnOffIqMode: true, $"Capture stopped: {ex.Message}"));
        if (source is PacedSimulatedIqSource sim) sim.Simulator.CenterHz = CenterHz;
        SampleRate = source.SampleRate;
        _source = source;
        _noiseEstimate = double.NaN;
        History.Clear();
        _processor.Reset();
        FollowDial();
        try
        {
            source.Start();
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or QmxRigControl.Audio.AudioException)
        {
            await StopCaptureAsync(turnOffIqMode: true, $"Could not start capture from {source.Name}: {ex.Message}");
            return;
        }
        IsRunning = true;
        SetStatus($"Showing {source.Name}. Tap or click a signal to tune to it. While this runs, WSJT-X can't use the radio's audio.");
    }

    [RelayCommand]
    private Task StopAsync() => StopCaptureAsync(turnOffIqMode: true, "Stopped. The radio's audio is back to normal.");

    /// <summary>Stop capture and (if connected) turn the radio's I/Q mode back off. Safe to call twice.</summary>
    public async Task StopCaptureAsync(bool turnOffIqMode, string message)
    {
        _generation++;
        var source = _source;
        _source = null;
        _spectrum = null;
        bool wasRunning = IsRunning;
        IsRunning = false;
        if (source != null)
        {
            source.Stop();
            source.Dispose();
        }
        bool error = message.StartsWith("Capture stopped", StringComparison.Ordinal) || message.StartsWith("Could not", StringComparison.Ordinal);
        if (wasRunning && turnOffIqMode && IsConnected && !await _host.SetIqModeAsync(false))
        {
            SetStatus("Stopped, but the radio did not turn I/Q mode off. Power-cycling the radio also turns it off.", error: true);
            return;
        }
        SetStatus(message, error);
    }

    /// <summary>
    /// A tap or click at <paramref name="hz"/>: with Snap on, move to the strongest signal within 300 Hz
    /// (if there is one); then tune the dial there, rounded to 10 Hz — or, with "Click sets RIT" on, set
    /// RIT to reach it (exactly, to the Hz) and leave the dial (and the transmit frequency) alone.
    /// </summary>
    public async Task TuneToAsync(double hz)
    {
        if (!IsConnected) return;
        if (SnapToSignal && History.Newest is { } line)
        {
            var axis = new SpectrumAxis(line.CenterHz, SampleRate, line.Db.Length);
            if (SignalFinder.NearestSignal(line.Db, axis, hz) is { } found) hz = found;
        }
        if (ClickSetsRit)
        {
            int offset = (int)Math.Round(hz - DialHz);
            if (Math.Abs(offset) > 999)
            {
                SetStatus($"That signal is {Math.Abs(offset) / 1000.0:0.0} kHz away; RIT reaches 999 Hz at most. Turn \"Click sets RIT\" off to tune to it.", error: true);
                return;
            }
            if (await _host.SetRitAsync(offset)) SetStatus($"RIT set to {offset:+0;-0;0} Hz.");
            return;
        }
        long target = (long)Math.Round(hz / 10.0) * 10;
        if (target <= 0) return;
        await _host.TuneAsync(target);
    }

    public void ShowCursor(double? hz) =>
        CursorText = hz is { } h ? MainWindowViewModel.FormatFrequency((long)Math.Round(h / 10.0) * 10) : "";

    [RelayCommand]
    private void ChoosePalette(string name)
    {
        if (!PaletteNames.Contains(name)) return;
        PaletteName = name;
    }

    [RelayCommand]
    private void ToggleAutoLevels() => AutoLevels = !AutoLevels;

    [RelayCommand]
    private void ToggleSwapIq() => SwapIq = !SwapIq;

    partial void OnPaletteNameChanged(string value)
    {
        _settings.WaterfallPalette = value;
        Palette = MakePalette(value);
        Palette.FloorDb = FloorDb;
        Palette.RangeDb = RangeDb;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    partial void OnFloorDbChanged(double value)
    {
        Palette.FloorDb = value;
        _settings.WaterfallFloorDb = value;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    partial void OnRangeDbChanged(double value)
    {
        Palette.RangeDb = value;
        _settings.WaterfallRangeDb = value;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    partial void OnAutoLevelsChanged(bool value) => _settings.WaterfallAutoLevels = value;

    partial void OnSwapIqChanged(bool value)
    {
        _settings.WaterfallSwapIq = value;
        if (_spectrum != null) _spectrum.SwapIq = value;
    }

    internal void AddLine(float[] line, int generation)
    {
        if (generation != _generation) return;
        line = _processor.Process(line);
        History.Add(line, CenterHz);
        if (AutoLevels)
        {
            double noise = WaterfallPalette.EstimateNoiseFloor(line);
            _noiseEstimate = double.IsNaN(_noiseEstimate) ? noise : _noiseEstimate * 0.95 + noise * 0.05;
            double floor = Math.Clamp(Math.Round(_noiseEstimate - 6), MinFloorDb, MaxFloorDb);
            if (Math.Abs(floor - FloorDb) >= 1) FloorDb = floor; // raises Changed
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void SetStatus(string text, bool error = false)
    {
        StatusText = text;
        StatusIsError = error;
    }

    private static WaterfallPalette MakePalette(string name) => name switch
    {
        "Amber" => WaterfallPalette.Amber(),
        "Grey" => WaterfallPalette.Grey(),
        _ => WaterfallPalette.Classic(),
    };
}
