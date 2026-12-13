using QmxRigControl.CatEngine;
using QmxRigControl.Services;
using QmxRigControl.UI.ViewModels;

namespace QmxRigControl.Tests;

[Collection("SerialIo")]
public sealed class MainWindowViewModelTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("qmx-vm-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private MainWindowViewModel NewVm() =>
        new(new SettingsService(Path.Combine(_dir, "settings.json")), new ImmediateUiDispatcher());

    [Theory]
    [InlineData("7.030", 7_030_000)]
    [InlineData("14.0745", 14_074_500)]
    [InlineData("7030", 7_030_000)]
    [InlineData("14074,5", 14_074_500)]
    [InlineData("7030000", 7_030_000)]
    public void ParsesFrequency(string text, long hz)
    {
        Assert.True(MainWindowViewModel.TryParseFrequency(text, out long got));
        Assert.Equal(hz, got);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("-7")]
    [InlineData("0")]
    public void RejectsBadFrequency(string text) => Assert.False(MainWindowViewModel.TryParseFrequency(text, out _));

    [Theory]
    [InlineData(7_030_000, "7.030.000")]
    [InlineData(14_074_500, "14.074.500")]
    [InlineData(0, "--.---.---")]
    public void FormatsFrequency(long hz, string text) => Assert.Equal(text, MainWindowViewModel.FormatFrequency(hz));

    [Fact]
    public async Task DemoQmxShowsQmxControls()
    {
        var vm = NewVm();
        await vm.DemoQmxCommand.ExecuteAsync(null);
        Assert.True(vm.IsConnected);
        Assert.True(vm.IsDemo);
        Assert.True(vm.HasMeters && vm.HasCw && vm.HasLcd && vm.HasRfGain);
        Assert.Equal("7.030.000", vm.FrequencyText);
        Assert.Equal("40m", vm.BandText);
        Assert.Contains(vm.Modes, m => m.Mode == OperatingMode.Cw && m.IsCurrent);
        Assert.Contains(vm.Bands, b => b.Name == "40m" && b.IsCurrent);
        await vm.ShutdownAsync();
    }

    [Fact]
    public async Task DemoQdxHidesQmxOnlyControls()
    {
        var vm = NewVm();
        await vm.DemoQdxCommand.ExecuteAsync(null);
        Assert.False(vm.HasMeters || vm.HasCw || vm.HasLcd || vm.HasRfGain || vm.HasBandCommands);
        Assert.Equal([OperatingMode.Usb, OperatingMode.Lsb], vm.Modes.Select(m => m.Mode));
        await vm.ShutdownAsync();
    }

    [Fact]
    public async Task PttRefusedUntilUnlocked()
    {
        var vm = NewVm();
        await vm.DemoQmxCommand.ExecuteAsync(null);
        await vm.TogglePttCommand.ExecuteAsync(null);
        Assert.False(vm.Transmitting);
        Assert.True(vm.StatusIsError);

        await vm.ToggleTransmitLockCommand.ExecuteAsync(null);
        await vm.TogglePttCommand.ExecuteAsync(null);
        Assert.True(vm.Transmitting);

        // Locking while keyed unkeys at once.
        await vm.ToggleTransmitLockCommand.ExecuteAsync(null);
        Assert.False(vm.Transmitting);
        await vm.ShutdownAsync();
    }

    [Fact]
    public async Task TuneAndBandButtons()
    {
        var vm = NewVm();
        await vm.DemoQmxCommand.ExecuteAsync(null);
        vm.TuneStepHz = 1_000;
        await vm.TuneUpCommand.ExecuteAsync(null);
        Assert.Equal("7.031.000", vm.FrequencyText);

        await vm.SelectBandCommand.ExecuteAsync(BandPlan.ByName("20m"));
        Assert.Equal("14.060.000", vm.FrequencyText); // CW mode → QRP CW frequency

        // Back to 40 m returns to where we left it.
        await vm.SelectBandCommand.ExecuteAsync(BandPlan.ByName("40m"));
        Assert.Equal("7.031.000", vm.FrequencyText);
        await vm.ShutdownAsync();
    }

    [Fact]
    public async Task TypedFrequencyIsSent()
    {
        var vm = NewVm();
        await vm.DemoQmxCommand.ExecuteAsync(null);
        vm.FrequencyEntry = "10.116";
        await vm.SetFrequencyCommand.ExecuteAsync(null);
        Assert.Equal("10.116.000", vm.FrequencyText);
        Assert.Equal("", vm.FrequencyEntry);

        vm.FrequencyEntry = "nonsense";
        await vm.SetFrequencyCommand.ExecuteAsync(null);
        Assert.True(vm.StatusIsError);
        Assert.Equal("10.116.000", vm.FrequencyText);
        await vm.ShutdownAsync();
    }

    [Fact]
    public async Task ShutdownSavesBandMemoryAndStep()
    {
        var vm = NewVm();
        await vm.DemoQmxCommand.ExecuteAsync(null);
        vm.TuneStepHz = 10;
        await vm.ShutdownAsync();
        var saved = new SettingsService(Path.Combine(_dir, "settings.json")).Load();
        Assert.Equal(10, saved.TuneStepHz);
        Assert.Equal(7_030_000, saved.BandMemory["40m"]);
    }

    [Fact]
    public async Task CommandsWithoutRadioReportNotConnected()
    {
        var vm = NewVm();
        await vm.TuneUpCommand.ExecuteAsync(null);
        Assert.True(vm.StatusIsError);
        Assert.Equal("Not connected.", vm.StatusText);
    }
}
