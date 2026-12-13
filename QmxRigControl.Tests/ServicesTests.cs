using QmxRigControl.CatEngine;
using QmxRigControl.Services;

namespace QmxRigControl.Tests;

public sealed class SettingsServiceTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("qmx-settings-").FullName;
    private string File_ => Path.Combine(_dir, "settings.json");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void MissingFileGivesDefaults()
    {
        var svc = new SettingsService(File_);
        var s = svc.Load();
        Assert.Equal(100, s.TuneStepHz);
        Assert.Null(svc.LastError);
    }

    [Fact]
    public void RoundTripsAndKeepsBackup()
    {
        var svc = new SettingsService(File_);
        var s = new AppSettings { SerialPort = "COM7", Callsign = "KE4CON", TuneStepHz = 10 };
        s.BandMemory["40m"] = 7_040_000;
        svc.Save(s);
        s.TuneStepHz = 1000;
        svc.Save(s);

        var back = svc.Load();
        Assert.Equal("COM7", back.SerialPort);
        Assert.Equal(1000, back.TuneStepHz);
        Assert.Equal(7_040_000, back.BandMemory["40m"]);
        Assert.True(File.Exists(svc.BackupPath)); // previous version kept (P4)
        Assert.Contains("\"TuneStepHz\": 10", File.ReadAllText(svc.BackupPath));
    }

    [Fact]
    public void CorruptFileGivesDefaultsAndIsLeftAlone()
    {
        File.WriteAllText(File_, "{ not json");
        var svc = new SettingsService(File_);
        var s = svc.Load();
        Assert.Equal(100, s.TuneStepHz);
        Assert.NotNull(svc.LastError);
        Assert.Equal("{ not json", File.ReadAllText(File_));
    }
}

public class BandPlanTests
{
    [Theory]
    [InlineData(7_030_000, "40m")]
    [InlineData(14_074_000, "20m")]
    [InlineData(50_313_000, "6m")]
    [InlineData(1_800_000, "160m")]
    public void FindsBand(long hz, string name) => Assert.Equal(name, BandPlan.Find(hz)!.Name);

    [Fact]
    public void OutOfBandIsNull() => Assert.Null(BandPlan.Find(9_000_000));

    [Fact]
    public void StartFrequencyUsesModeThenMemory()
    {
        var band = BandPlan.ByName("20m")!;
        var none = new Dictionary<string, long>();
        Assert.Equal(14_060_000, BandPlan.StartFrequency(band, OperatingMode.Cw, none));
        Assert.Equal(14_074_000, BandPlan.StartFrequency(band, OperatingMode.Usb, none));
        var mem = new Dictionary<string, long> { ["20m"] = 14_030_500 };
        Assert.Equal(14_030_500, BandPlan.StartFrequency(band, OperatingMode.Usb, mem));
        // A remembered value outside the band (corrupt settings) is ignored.
        var bad = new Dictionary<string, long> { ["20m"] = 7_000_000 };
        Assert.Equal(14_060_000, BandPlan.StartFrequency(band, OperatingMode.Cw, bad));
    }

    [Fact]
    public void BandsAreOrderedAndDefaultsInside()
    {
        long last = 0;
        foreach (var b in BandPlan.Bands)
        {
            Assert.True(b.LowHz > last && b.LowHz < b.HighHz, b.Name);
            Assert.True(b.Contains(b.CwHz) && b.Contains(b.DigitalHz), b.Name);
            last = b.HighHz;
        }
    }
}
