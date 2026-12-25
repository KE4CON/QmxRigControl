using QmxRigControl.CatEngine;
using QmxRigControl.Dsp;
using QmxRigControl.RigModel;
using QmxRigControl.Services;
using QmxRigControl.UI.ViewModels;

namespace QmxRigControl.Tests;

public class WaterfallViewModelTests
{
    private sealed class FakeSource : IIqSource
    {
        public string Name => "fake";
        public int SampleRate => 48_000;
        public event Action<float[]>? Samples;
        public event Action<Exception>? Failed;
        public bool Started, Disposed;
        public void Start() => Started = true;
        public void Stop() => Started = false;
        public void Dispose() => Disposed = true;
        public void Push(float[] s) => Samples?.Invoke(s);
        public void Fail() => Failed?.Invoke(new IOException("cable pulled"));
    }

    private sealed class FakeHost : IWaterfallHost
    {
        public FakeSource? Source = new();
        public bool AcceptIq = true;
        public List<bool> IqCalls = new();
        public List<long> Tunes = new();
        public Task<bool> TuneAsync(long hz) { Tunes.Add(hz); return Task.FromResult(true); }
        public List<int> Rits = new();
        public Task<bool> SetRitAsync(int hz) { Rits.Add(hz); return Task.FromResult(true); }
        public Task<bool> SetIqModeAsync(bool on) { IqCalls.Add(on); return Task.FromResult(AcceptIq); }
        public string? AskedFor;
        public IIqSource? CreateIqSource(string input, out string? whyNot) { AskedFor = input; whyNot = Source == null ? "no audio" : null; return Source; }
        public IReadOnlyList<string> AudioInputs(out string? error) { error = null; return ["Built-in mic", "QMX Transceiver"]; }
    }

    private static readonly RadioState Rig = new() { VfoAHz = 7_030_000, Mode = OperatingMode.Cw };

    private static (WaterfallViewModel, FakeHost, AppSettings) New()
    {
        var host = new FakeHost();
        var settings = new AppSettings { WaterfallSnap = false };
        var vm = new WaterfallViewModel(host, settings, new ImmediateUiDispatcher());
        vm.OnRadioState(Rig);
        return (vm, host, settings);
    }

    [Fact]
    public async Task StartTurnsOnIqModeAndLinesArrive()
    {
        var (vm, host, _) = New();
        Assert.True(vm.CanStart);
        await vm.StartCommand.ExecuteAsync(null);
        Assert.True(vm.IsRunning);
        Assert.True(host.Source!.Started);
        Assert.Equal([true], host.IqCalls);
        host.Source.Push(new float[WaterfallViewModel.FftSize * 2 * 3]);
        Assert.True(vm.History.Count > 0);
        Assert.Equal(7_030_000, vm.History[0].CenterHz);
    }

    [Fact]
    public async Task StopTurnsIqModeOffAndIgnoresLateLines()
    {
        var (vm, host, _) = New();
        await vm.StartCommand.ExecuteAsync(null);
        var src = host.Source!;
        await vm.StopCommand.ExecuteAsync(null);
        Assert.False(vm.IsRunning);
        Assert.True(src.Disposed);
        Assert.Equal([true, false], host.IqCalls);
        src.Push(new float[WaterfallViewModel.FftSize * 2 * 3]);
        Assert.Equal(0, vm.History.Count);
        Assert.False(vm.StatusIsError);
    }

    [Fact]
    public async Task NoSourceExplainsWhyAndLeavesRadioAlone()
    {
        var (vm, host, _) = New();
        host.Source = null;
        await vm.StartCommand.ExecuteAsync(null);
        Assert.False(vm.IsRunning);
        Assert.Empty(host.IqCalls);
        Assert.True(vm.StatusIsError);
        Assert.Equal("no audio", vm.StatusText);
    }

    [Fact]
    public async Task RefusedIqModeDoesNotStartCapture()
    {
        var (vm, host, _) = New();
        host.AcceptIq = false;
        await vm.StartCommand.ExecuteAsync(null);
        Assert.False(vm.IsRunning);
        Assert.False(host.Source!.Started);
        Assert.True(host.Source.Disposed);
        Assert.True(vm.StatusIsError);
    }

    [Fact]
    public async Task CaptureFailureStopsAndSaysSo()
    {
        var (vm, host, _) = New();
        await vm.StartCommand.ExecuteAsync(null);
        host.Source!.Fail();
        Assert.False(vm.IsRunning);
        Assert.True(vm.StatusIsError);
        Assert.Contains("cable pulled", vm.StatusText);
    }

    [Fact]
    public async Task ChosenInputIsRememberedAndUsed()
    {
        var (vm, host, settings) = New();
        vm.RefreshAudioInputsCommand.Execute(null);
        Assert.Equal(WaterfallViewModel.AutomaticInput, vm.SelectedAudioInput);
        Assert.Equal(3, vm.AudioInputs.Count);
        vm.SelectedAudioInput = "QMX Transceiver";
        Assert.Equal("QMX Transceiver", settings.IqAudioDevice);
        await vm.StartCommand.ExecuteAsync(null);
        Assert.Equal("QMX Transceiver", host.AskedFor);
        vm.SelectedAudioInput = WaterfallViewModel.AutomaticInput;
        Assert.Equal("", settings.IqAudioDevice);
    }

    [Fact]
    public void ZoomKeepsTheSpotUnderTheFingerAndStaysInsideTheSignal()
    {
        var (vm, _, settings) = New();
        Assert.Equal(48_000, vm.SpanHz);
        Assert.Equal(7_030_000, vm.ViewCenterHz);
        vm.Zoom(+1, aroundHz: 7_040_000);
        Assert.Equal(24_000, vm.SpanHz);
        Assert.Equal(7_035_000, vm.ViewCenterHz);       // 7.040 stayed at the same place on screen
        Assert.Equal(24_000, settings.WaterfallSpanHz);
        for (int i = 0; i < 10; i++) vm.PanRightCommand.Execute(null);
        Assert.Equal(7_054_000, vm.ViewHighHz);         // clamped at the top of the I/Q signal
        for (int i = 0; i < 10; i++) vm.ZoomInCommand.Execute(null);
        Assert.Equal(2_000, vm.SpanHz);
        vm.CenterOnDialCommand.Execute(null);
        Assert.Equal(7_030_000, vm.ViewCenterHz);
        for (int i = 0; i < 10; i++) vm.ZoomOutCommand.Execute(null);
        Assert.Equal(48_000, vm.SpanHz);
    }

    [Fact]
    public void PictureHoldsStillWhileTuningUntilTheDialNearsAnEdge()
    {
        var (vm, _, _) = New();
        vm.Zoom(+2); // 12 kHz wide, around 7.030
        vm.OnRadioState(Rig with { VfoAHz = 7_032_000 });
        Assert.Equal(7_030_000, vm.ViewCenterHz);        // still; the marker moved
        vm.OnRadioState(Rig with { VfoAHz = 7_035_500 }); // within 10 % of the top edge
        Assert.Equal(7_035_500, vm.ViewCenterHz);
        vm.HoldStill = false;
        vm.OnRadioState(Rig with { VfoAHz = 7_036_000 });
        Assert.Equal(7_036_000, vm.ViewCenterHz);
    }

    [Fact]
    public async Task TapSetsRitWhenAskedAndRefusesTooFar()
    {
        var (vm, host, _) = New();
        vm.ToggleClickSetsRitCommand.Execute(null);
        await vm.TuneToAsync(7_030_437.4);
        Assert.Equal([437], host.Rits);
        Assert.Empty(host.Tunes);
        await vm.TuneToAsync(7_032_000);
        Assert.Single(host.Rits);
        Assert.True(vm.StatusIsError);
    }

    [Fact]
    public async Task SnapMovesATapOntoTheSignal()
    {
        var (vm, host, _) = New();
        vm.SnapToSignal = true;
        await vm.StartCommand.ExecuteAsync(null);
        var src = new SimulatedIqSource(seed: 9) { CenterHz = 7_030_000, NoiseDb = -110 };
        src.Add(new SimulatedIqSource.Carrier(7_031_200, -40));
        var buf = new float[WaterfallViewModel.FftSize * 2 * 2];
        src.Read(buf);
        host.Source!.Push(buf);
        await vm.TuneToAsync(7_031_050);
        Assert.Equal([7_031_200], host.Tunes);
        await vm.TuneToAsync(7_036_000); // nothing there: tune where tapped
        Assert.Equal(7_036_000, host.Tunes[^1]);
    }

    [Fact]
    public void CannotStartWithoutRadio()
    {
        var vm = new WaterfallViewModel(new FakeHost(), new AppSettings(), new ImmediateUiDispatcher());
        Assert.False(vm.CanStart);
        Assert.False(vm.StartCommand.CanExecute(null));
    }

    [Theory]
    [InlineData(7_031_234.4, 7_031_230)]
    [InlineData(7_031_236, 7_031_240)]
    public async Task ClickTunesToTheNearest10Hz(double clicked, long expected)
    {
        var (vm, host, _) = New();
        await vm.TuneToAsync(clicked);
        Assert.Equal([expected], host.Tunes);
    }

    [Fact]
    public void SettingsAreRememberedAndOffsetMovesCentre()
    {
        var (vm, _, settings) = New();
        vm.ChoosePaletteCommand.Execute("Amber");
        vm.ToggleSwapIqCommand.Execute(null);
        vm.ToggleAutoLevelsCommand.Execute(null);
        vm.FloorDb = -95;
        Assert.Equal("Amber", settings.WaterfallPalette);
        Assert.True(settings.WaterfallSwapIq);
        Assert.False(settings.WaterfallAutoLevels);
        Assert.Equal(-95, settings.WaterfallFloorDb);
        Assert.Equal(-95, vm.Palette.FloorDb);

        settings.IqCenterOffsetHz = 600;
        Assert.Equal(7_030_600, vm.CenterHz);
        Assert.Equal("40m", vm.CurrentBand!.Name);
    }

    [Fact]
    public async Task DisconnectStopsTheWaterfall()
    {
        var (vm, host, _) = New();
        await vm.StartCommand.ExecuteAsync(null);
        vm.OnRadioState(null);
        Assert.False(vm.IsRunning);
        Assert.False(vm.IsConnected);
        Assert.Equal([true], host.IqCalls); // no point sending Q90 to a radio that's gone
    }
}

[Collection("SerialIo")]
public sealed class WaterfallDemoTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("qmx-wf-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public async Task DemoRadioShowsSignalsAndClickTunesIt()
    {
        var vm = new MainWindowViewModel(new SettingsService(Path.Combine(_dir, "settings.json")), new ImmediateUiDispatcher());
        await vm.DemoQmxCommand.ExecuteAsync(null);
        vm.OpenWaterfallCommand.Execute(null);
        await vm.Waterfall.StartCommand.ExecuteAsync(null);
        Assert.True(vm.Waterfall.IsRunning, vm.Waterfall.StatusText);

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (vm.Waterfall.History.Count < 3 && DateTime.UtcNow < deadline) await Task.Delay(50);
        Assert.True(vm.Waterfall.History.Count >= 3);

        await vm.Waterfall.TuneToAsync(7_025_800);
        Assert.Equal("7.025.800", vm.FrequencyText);

        await vm.DisconnectCommand.ExecuteAsync(null);
        Assert.False(vm.Waterfall.IsRunning);
    }

    [Fact]
    public async Task RealRadioWithoutCaptureExplains()
    {
        var vm = new MainWindowViewModel(new SettingsService(Path.Combine(_dir, "s2.json")), new ImmediateUiDispatcher());
        IWaterfallHost host = vm;
        Assert.Null(host.CreateIqSource("", out var why));
        Assert.Contains("Connect", why);
        await Task.CompletedTask;
    }
}
