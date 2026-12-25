using QmxRigControl.CatEngine;
using QmxRigControl.RigModel;
using QmxRigControl.Services;
using QmxRigControl.UI.ViewModels;

namespace QmxRigControl.Tests;

[Collection("SerialIo")]
public sealed class LoggerViewModelTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("qmx-logvm-").FullName;
    private readonly QsoLogger _log;
    private DateTime _now = new(2026, 12, 25, 15, 0, 0, DateTimeKind.Utc);

    public LoggerViewModelTests() =>
        _log = new QsoLogger(LogStore.Open(Path.Combine(_dir, "log.sqlite")), Path.Combine(_dir, "journal.adi"));

    public void Dispose()
    {
        _log.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_dir, recursive: true);
    }

    private LoggerViewModel NewVm(AppSettings? s = null) => new(_log, s ?? new AppSettings(), new ImmediateUiDispatcher(), () => _now);

    private static readonly RadioState Rig = new() { VfoAHz = 7_030_000, VfoBHz = 7_074_000, Mode = OperatingMode.Cw };

    [Fact]
    public void FollowsRadioAndLogs()
    {
        var vm = NewVm(new AppSettings { Callsign = "KE4CON" });
        vm.OnRadioState(Rig);
        Assert.Equal("7.030000", vm.FrequencyMHz);
        Assert.Equal("CW", vm.Mode);
        Assert.Equal("599", vm.RstSent);

        vm.Callsign = "w1aw";            // contact starts now
        _now = _now.AddMinutes(3);        // ... and is logged 3 minutes later
        vm.Name = "Hiram";
        vm.LogQsoCommand.Execute(null);

        var q = Assert.Single(_log.Store.All());
        Assert.Equal("W1AW", q.Callsign);
        Assert.Equal(new DateTime(2026, 12, 25, 15, 0, 0, DateTimeKind.Utc), q.StartUtc);
        Assert.Equal(new DateTime(2026, 12, 25, 15, 3, 0, DateTimeKind.Utc), q.EndUtc);
        Assert.Equal("40m", q.Band);
        Assert.Equal("KE4CON", q.StationCallsign);
        Assert.Equal("", vm.Callsign);  // entry cleared, ready for the next one
        Assert.Single(vm.Recent);
        Assert.True(vm.CanUndo);
    }

    [Fact]
    public void TypedFrequencyStopsFollowingUntilFromRadio()
    {
        var vm = NewVm();
        vm.OnRadioState(Rig);
        vm.FrequencyMHz = "14.060";
        Assert.False(vm.FollowRadio);
        vm.OnRadioState(Rig with { VfoAHz = 7_031_000 });
        Assert.Equal("14.060", vm.FrequencyMHz);
        vm.UseRadioCommand.Execute(null);
        Assert.Equal("7.031000", vm.FrequencyMHz);
    }

    [Fact]
    public void SplitLogsTransmitFrequencyAndSsbSubmode()
    {
        var vm = NewVm();
        vm.OnRadioState(Rig with { Split = true, Mode = OperatingMode.Usb, VfoBHz = 14_200_000, VfoAHz = 14_195_000 });
        Assert.Equal("14.200000", vm.FrequencyMHz);
        Assert.Equal("SSB", vm.Mode);
        Assert.Equal("USB", vm.Submode);
        Assert.Equal("59", vm.RstSent);
    }

    [Fact]
    public void WorksWithNoRadio()
    {
        var vm = NewVm();
        vm.OnRadioState(null);
        vm.Callsign = "N0CA";
        vm.FrequencyMHz = "10.116";
        vm.Mode = "cw";
        vm.LogQsoCommand.Execute(null);
        var q = Assert.Single(_log.Store.All());
        Assert.Equal(10_116_000, q.FrequencyHz);
        Assert.Equal("30m", q.Band);
        Assert.Equal("CW", q.Mode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("W1")]
    [InlineData("W1 AW")]
    public void RefusesBadCallAndKeepsEntry(string call)
    {
        var vm = NewVm();
        vm.Callsign = call;
        vm.Name = "kept";
        vm.LogQsoCommand.Execute(null);
        Assert.Empty(_log.Store.All());
        Assert.True(vm.StatusIsError);
        Assert.Equal("kept", vm.Name);
    }

    [Fact]
    public void RefusesBadFrequencyAndKeepsEntry()
    {
        var vm = NewVm();
        vm.Callsign = "W1AW";
        vm.FrequencyMHz = "seven";
        vm.LogQsoCommand.Execute(null);
        Assert.Empty(_log.Store.All());
        Assert.Equal("W1AW", vm.Callsign);
    }

    [Fact]
    public void UndoTakesBackLastContact()
    {
        var vm = NewVm();
        vm.Callsign = "W1AW";
        vm.LogQsoCommand.Execute(null);
        vm.UndoLastCommand.Execute(null);
        Assert.Empty(_log.Store.All());
        Assert.Empty(vm.Recent);
        Assert.False(vm.CanUndo);
        // The journal still has it (nothing is ever lost).
        Assert.Single(Adif.Read(File.ReadAllBytes(_log.JournalPath)).Records);
    }

    [Fact]
    public void ShowsWorkedBefore()
    {
        var vm = NewVm();
        vm.OnRadioState(Rig);
        vm.Callsign = "W1AW";
        Assert.Equal("New call", vm.WorkedBeforeText);
        vm.LogQsoCommand.Execute(null);
        vm.Callsign = "w1aw";
        Assert.StartsWith("Worked before 1×", vm.WorkedBeforeText);
        Assert.Contains("40m CW", vm.WorkedBeforeText);
    }

    [Fact]
    public void SearchFilters()
    {
        var vm = NewVm();
        foreach (var c in new[] { "W1AW", "N0CA", "K1ABC" })
        {
            vm.Callsign = c;
            _now = _now.AddMinutes(5);
            vm.LogQsoCommand.Execute(null);
        }
        vm.Search = "1a";
        Assert.Equal(["K1ABC", "W1AW"], vm.Recent.Select(r => r.Callsign));
    }

    [Fact]
    public async Task WsjtxPortInUseExplainsItself()
    {
        using var blocker = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0));
        int port = ((System.Net.IPEndPoint)blocker.Client.LocalEndPoint!).Port;
        var s = new AppSettings();
        var vm = NewVm(s);
        vm.WsjtxPort = port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        await vm.ToggleWsjtxCommand.ExecuteAsync(null);
        Assert.False(vm.WsjtxListening);
        Assert.True(vm.StatusIsError);
        Assert.Contains("already in use", vm.StatusText);
        Assert.False(s.WsjtxListen);
    }

    [Fact]
    public async Task WsjtxTurnsOnAndOffAndIsRemembered()
    {
        var s = new AppSettings();
        var vm = NewVm(s);
        vm.WsjtxPort = "0"; // refused: not a usable port number
        await vm.ToggleWsjtxCommand.ExecuteAsync(null);
        Assert.False(vm.WsjtxListening);

        using var probe = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0));
        int free = ((System.Net.IPEndPoint)probe.Client.LocalEndPoint!).Port;
        probe.Dispose();
        vm.WsjtxPort = free.ToString(System.Globalization.CultureInfo.InvariantCulture);
        await vm.ToggleWsjtxCommand.ExecuteAsync(null);
        Assert.True(vm.WsjtxListening);
        Assert.True(s.WsjtxListen);
        Assert.Equal(free, s.WsjtxPort);
        await vm.ToggleWsjtxCommand.ExecuteAsync(null);
        Assert.False(vm.WsjtxListening);
        Assert.False(s.WsjtxListen);
    }
}
