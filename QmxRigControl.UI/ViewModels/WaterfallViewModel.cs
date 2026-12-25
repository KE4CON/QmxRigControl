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

    private readonly IWaterfallHost _host;
    private readonly AppSettings _settings;
    private readonly IUiDispatcher _ui;
    private IIqSource? _source;
    private IqSpectrum? _spectrum;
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
            DialHz = state.ReceiveFrequencyHz;
            if (_source is PacedSimulatedIqSource sim) sim.Simulator.CenterHz = CenterHz;
            OnPropertyChanged(nameof(CenterHz));
            OnPropertyChanged(nameof(CurrentBand));
            Changed?.Invoke(this, EventArgs.Empty);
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
            SetStatus("The radio did not accept I/Q mode, so the waterfall can't start.", error: true);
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
        SetStatus($"Showing {source.Name}. Click a signal to tune to it. While this runs, WSJT-X can't use the radio's audio.");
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

    /// <summary>Tune to a clicked frequency, rounded to 10 Hz.</summary>
    public async Task TuneToAsync(double hz)
    {
        if (!IsConnected) return;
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
