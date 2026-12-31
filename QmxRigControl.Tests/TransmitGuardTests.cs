using QmxRigControl.CatEngine;
using QmxRigControl.RigModel;
using QmxRigControl.Services;
using QmxRigControl.UI.ViewModels;

namespace QmxRigControl.Tests;

public class TransmitGuardTests
{
    private static readonly RadioState Keyed = new() { VfoAHz = 7_030_000, Mode = OperatingMode.Cw, Transmitting = true, Swr = 1.2 };

    [Fact]
    public void TwoHighReadingsTripAndItStaysTripped()
    {
        var g = new TransmitGuard(new AppSettings());
        Assert.False(g.Observe(Keyed with { Swr = 3.5 }));   // one spike is not enough
        Assert.False(g.Observe(Keyed));                        // back down: count resets
        Assert.False(g.Observe(Keyed with { Swr = 3.0 }));
        Assert.True(g.Observe(Keyed with { Swr = 3.2 }));
        Assert.True(g.SwrTripped);
        Assert.Equal(3.2, g.TrippedSwr);
        Assert.False(g.Observe(Keyed with { Transmitting = false }));
        Assert.True(g.SwrTripped);                             // never clears by itself
        Assert.True(g.Observe(Keyed));                         // keyed again (from the radio): unkey again
        Assert.NotNull(g.CheckBeforeTransmit(Keyed with { Transmitting = false }));
        g.ClearSwrTrip();
        Assert.False(g.SwrTripped);
        Assert.Null(g.CheckBeforeTransmit(Keyed with { Transmitting = false }));
    }

    [Fact]
    public void NoSwrReadingNeverTrips()
    {
        var g = new TransmitGuard(new AppSettings());
        for (int i = 0; i < 5; i++) Assert.False(g.Observe(Keyed with { Swr = null })); // QDX
    }

    [Theory]
    [InlineData(1.0, 1.5)]
    [InlineData(99, 10)]
    [InlineData(2.5, 2.5)]
    public void CutoffIsKeptSensible(double setting, double used) =>
        Assert.Equal(used, new TransmitGuard(new AppSettings { SwrCutoff = setting }).SwrCutoff);

    [Theory]
    [InlineData(7_030_000, OperatingMode.Cw, true)]
    [InlineData(7_000_000, OperatingMode.Cw, true)]     // on the edge
    [InlineData(6_999_990, OperatingMode.Cw, false)]
    [InlineData(7_298_000, OperatingMode.Usb, false)]   // audio would cross 7.300
    [InlineData(7_296_000, OperatingMode.Usb, true)]
    [InlineData(7_002_000, OperatingMode.Lsb, false)]   // LSB audio below 7.000
    [InlineData(14_074_000, OperatingMode.Fsk, true)]
    [InlineData(14_349_000, OperatingMode.Fsk, false)]
    [InlineData(10_000_000, OperatingMode.Cw, false)]   // WWV, not a ham band
    public void BandCheck(long hz, OperatingMode mode, bool allowed)
    {
        var g = new TransmitGuard(new AppSettings());
        var why = g.CheckBeforeTransmit(new RadioState { VfoAHz = hz, Mode = mode });
        Assert.Equal(allowed, why == null);
    }

    [Fact]
    public void BandCheckUsesTheTransmitVfoInSplitAndCanBeTurnedOff()
    {
        var settings = new AppSettings();
        var g = new TransmitGuard(settings);
        var split = new RadioState { VfoAHz = 7_030_000, VfoBHz = 6_990_000, Split = true, Mode = OperatingMode.Cw };
        Assert.NotNull(g.CheckBeforeTransmit(split));
        settings.BandCheck = false;
        Assert.Null(g.CheckBeforeTransmit(split));
    }
}

[Collection("SerialIo")]
public sealed class TransmitProtectionViewModelTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("qmx-txg-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private async Task<MainWindowViewModel> KeyedDemo()
    {
        var vm = new MainWindowViewModel(new SettingsService(Path.Combine(_dir, "s.json")), new ImmediateUiDispatcher());
        await vm.DemoQmxCommand.ExecuteAsync(null);
        await vm.ToggleTransmitLockCommand.ExecuteAsync(null);
        await vm.TogglePttCommand.ExecuteAsync(null);
        Assert.True(vm.Transmitting, vm.StatusText);
        return vm;
    }

    [Fact]
    public async Task HighSwrUnkeysLocksAndStaysLockedUntilCleared()
    {
        var vm = await KeyedDemo();
        var high = new RadioState { VfoAHz = 7_030_000, Mode = OperatingMode.Cw, Transmitting = true, Swr = 4.0 };
        vm.ApplyState(high);
        vm.ApplyState(high);
        var deadline = DateTime.UtcNow.AddSeconds(5);
        // The stop message comes once the unkey has been confirmed by the radio.
        while ((vm.Transmitting || !vm.StatusText.Contains("SWR")) && DateTime.UtcNow < deadline) await Task.Delay(20);

        Assert.True(vm.SwrStopped);
        Assert.False(vm.TransmitUnlocked);
        Assert.False(vm.Transmitting);
        Assert.Contains("SWR", vm.StatusText);

        await vm.ToggleTransmitLockCommand.ExecuteAsync(null);   // refused while stopped
        Assert.False(vm.TransmitUnlocked);
        vm.ClearSwrStopCommand.Execute(null);
        Assert.False(vm.SwrStopped);
        await vm.ToggleTransmitLockCommand.ExecuteAsync(null);
        Assert.True(vm.TransmitUnlocked);
        await vm.DisconnectCommand.ExecuteAsync(null);
    }

    [Fact]
    public async Task OutOfBandPttIsRefused()
    {
        var vm = new MainWindowViewModel(new SettingsService(Path.Combine(_dir, "b.json")), new ImmediateUiDispatcher());
        await vm.DemoQmxCommand.ExecuteAsync(null);
        vm.FrequencyEntry = "10.000";
        await vm.SetFrequencyCommand.ExecuteAsync(null);
        await vm.ToggleTransmitLockCommand.ExecuteAsync(null);
        await vm.TogglePttCommand.ExecuteAsync(null);
        Assert.False(vm.Transmitting);
        Assert.True(vm.StatusIsError);
        Assert.Contains("outside the amateur bands", vm.StatusText);
        await vm.DisconnectCommand.ExecuteAsync(null);
    }
}
