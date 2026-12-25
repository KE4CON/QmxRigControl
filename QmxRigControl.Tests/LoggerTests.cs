using System.Net.Sockets;
using System.Text;
using QmxRigControl.CatEngine;
using QmxRigControl.RigModel;
using QmxRigControl.Services;

namespace QmxRigControl.Tests;

public class AdifTests
{
    private static QsoRecord Sample() => new()
    {
        Callsign = "W1AW",
        StartUtc = new DateTime(2026, 12, 25, 14, 3, 7, DateTimeKind.Utc),
        FrequencyHz = 14_060_000,
        Band = "20m",
        Mode = "CW",
        RstSent = "599",
        RstReceived = "579",
        Name = "José", // non-ASCII: lengths are UTF-8 bytes
        Grid = "FN31pr",
        Comment = "POTA K-1234",
        StationCallsign = "KE4CON",
    };

    [Fact]
    public void WritesFieldsWithByteLengths()
    {
        string rec = Adif.Record(Sample());
        Assert.Contains("<CALL:4>W1AW", rec);
        Assert.Contains("<QSO_DATE:8>20261225", rec);
        Assert.Contains("<TIME_ON:6>140307", rec);
        Assert.Contains("<FREQ:9>14.060000", rec);
        Assert.Contains("<NAME:5>José", rec); // 4 characters, 5 bytes
        Assert.EndsWith("<EOR>\n", rec);
    }

    [Fact]
    public void RoundTripsLosslessly()
    {
        var q = Sample();
        var read = Adif.Read(Adif.Document([q], "test"));
        Assert.Empty(read.Problems);
        Assert.Equal(q, Assert.Single(read.Records));
    }

    [Fact]
    public void ReadsOtherProgramsConventions()
    {
        // No header, lower-case tags, HHMM time, NOTES instead of COMMENT, typed field, no BAND.
        string text = "<call:5>k1abc <qso_date:8>20261224 <time_on:4>0930 <freq:5:N>7.074 <mode:3>FT8 " +
                      "<rst_sent:3>-10 <notes:8>hi there <eor>";
        var q = Assert.Single(Adif.Read(text).Records);
        Assert.Equal("K1ABC", q.Callsign);
        Assert.Equal(new DateTime(2026, 12, 24, 9, 30, 0, DateTimeKind.Utc), q.StartUtc);
        Assert.Equal(7_074_000, q.FrequencyHz);
        Assert.Equal("40m", q.Band);
        Assert.Equal("FT8", q.Mode);
        Assert.Equal("hi there", q.Comment);
    }

    [Fact]
    public void ReportsBadRecordsAndKeepsGoodOnes()
    {
        string text = "header text <ADIF_VER:5>3.1.4 <EOH>" +
                      "<CALL:4>W1AW <EOR>" + // no date
                      "<CALL:4>N0CA <QSO_DATE:8>20261201 <TIME_ON:4>1200 <EOR>";
        var read = Adif.Read(text);
        Assert.Equal("N0CA", Assert.Single(read.Records).Callsign);
        Assert.Contains("W1AW", Assert.Single(read.Problems));
    }

    [Fact]
    public void TruncatedFieldDoesNotThrow()
    {
        var read = Adif.Read("<CALL:40>W1AW");
        Assert.Empty(read.Records);
        Assert.Single(read.Problems);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<")]
    [InlineData("<EOR><EOR><EOH>")]
    [InlineData("<CALL:x>W1AW<EOR>")]
    public void GarbageNeverThrows(string text) => Adif.Read(text);
}

public sealed class LogStoreTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("qmx-log-").FullName;
    private string Db => Path.Combine(_dir, "log.sqlite");

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_dir, recursive: true);
    }

    private static QsoRecord Q(string call, int minute, string band = "40m", string mode = "CW") => new()
    {
        Callsign = call,
        StartUtc = new DateTime(2026, 12, 25, 12, minute, 0, DateTimeKind.Utc),
        FrequencyHz = 7_030_000,
        Band = band,
        Mode = mode,
    };

    [Fact]
    public void NativeSqliteIsPatched()
    {
        // STACK-DOTNET: CVE-2025-6965 is fixed in SQLite 3.50.2; the pin must load 3.50.3+.
        using var store = LogStore.Open(Db);
        var v = Version.Parse(store.SqliteVersion);
        Assert.True(v >= new Version(3, 50, 3), $"Loaded SQLite {v}");
    }

    [Fact]
    public void AddQueryUpdateSoftDelete()
    {
        using var store = LogStore.Open(Db);
        var a = store.Add(Q("w1aw", 1));
        var b = store.Add(Q("N0CA", 2));
        Assert.True(a.Id > 0 && b.Id > a.Id);
        Assert.Equal(["N0CA", "W1AW"], store.Recent(10).Select(q => q.Callsign));
        Assert.Equal("W1AW", Assert.Single(store.Recent(10, "1a")).Callsign);

        store.Update(a with { Callsign = "W1AW", Name = "Hiram" });
        Assert.Equal("Hiram", store.WorkedBefore("w1aw").Single().Name);

        store.SetDeleted(a.Id, true);
        Assert.Equal(1, store.Count());
        Assert.Empty(store.WorkedBefore("W1AW"));
        store.SetDeleted(a.Id, false); // undo
        Assert.Equal(2, store.Count());
    }

    [Fact]
    public void LikeWildcardsInSearchAreLiteral()
    {
        using var store = LogStore.Open(Db);
        store.Add(Q("W1AW", 1));
        Assert.Empty(store.Recent(10, "%"));
        Assert.Empty(store.Recent(10, "_"));
    }

    [Fact]
    public void SurvivesReopenAndMakesDailyBackup()
    {
        using (var store = LogStore.Open(Db)) store.Add(Q("W1AW", 1));
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        using (var store = LogStore.Open(Db)) Assert.Equal(1, store.Count());
        Assert.Single(Directory.GetFiles(Path.Combine(_dir, "backups"), "*.sqlite"));
    }

    [Fact]
    public void DuplicateWindow()
    {
        using var store = LogStore.Open(Db);
        store.Add(Q("W1AW", 10));
        Assert.True(store.HasDuplicate(Q("W1AW", 11), TimeSpan.FromMinutes(2)));
        Assert.False(store.HasDuplicate(Q("W1AW", 20), TimeSpan.FromMinutes(2)));
        Assert.False(store.HasDuplicate(Q("W1AW", 10, band: "20m"), TimeSpan.FromMinutes(2)));
    }
}

public sealed class QsoLoggerTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("qmx-logger-").FullName;

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_dir, recursive: true);
    }

    private QsoLogger NewLogger() =>
        new(LogStore.Open(Path.Combine(_dir, "log.sqlite")), Path.Combine(_dir, "Logs", QsoLogger.JournalFileName));

    private static QsoRecord Q(string call, int minute) => new()
    {
        Callsign = call,
        StartUtc = new DateTime(2026, 12, 25, 12, minute, 0, DateTimeKind.Utc),
        FrequencyHz = 7_030_000, Band = "40m", Mode = "CW", RstSent = "599", RstReceived = "599",
    };

    [Fact]
    public void LogWritesJournalAndDatabase()
    {
        using var log = NewLogger();
        QsoRecord? seen = null;
        log.QsoAdded += (_, q) => seen = q;
        var stored = log.Log(Q(" w1aw ", 1));
        Assert.Equal("W1AW", stored.Callsign);
        Assert.Same(stored, seen);

        // The journal alone rebuilds the log (backup of record).
        var fromJournal = Adif.Read(File.ReadAllBytes(log.JournalPath));
        Assert.Equal("W1AW", Assert.Single(fromJournal.Records).Callsign);
        log.Log(Q("N0CA", 2));
        Assert.Equal(2, Adif.Read(File.ReadAllBytes(log.JournalPath)).Records.Count);
        Assert.Single(Regex(File.ReadAllText(log.JournalPath), "<EOH>")); // header written once
    }

    [Fact]
    public void ExportThenImportAddsNothingTwice()
    {
        using var log = NewLogger();
        log.Log(Q("W1AW", 1));
        log.Log(Q("N0CA", 5));
        string path = Path.Combine(_dir, "out.adi");
        Assert.Equal(2, log.ExportAdif(path));
        log.ExportAdif(path);
        Assert.True(File.Exists(path + ".bak")); // the previous export is kept

        var again = log.ImportAdif(path);
        Assert.Equal(0, again.Added);
        Assert.Equal(2, again.Duplicates);
    }

    [Fact]
    public void ImportIntoEmptyLog()
    {
        string path = Path.Combine(_dir, "in.adi");
        File.WriteAllText(path, "<EOH><CALL:4>W1AW<QSO_DATE:8>20261201<TIME_ON:4>1200<BAND:3>20m<MODE:2>CW<EOR>" +
                                "<CALL:4>BAD!<EOR>");
        using var log = NewLogger();
        var r = log.ImportAdif(path);
        Assert.Equal(1, r.Added);
        Assert.Single(r.Problems);
        Assert.Equal(QsoSource.Import, log.Store.All().Single().Source);
    }

    [Fact]
    public void RigHelpers()
    {
        var s = new RadioState { VfoAHz = 7_030_000, VfoBHz = 7_032_000 };
        Assert.Equal(7_030_000, QsoLogger.TransmitFrequency(s));
        Assert.Equal(7_032_000, QsoLogger.TransmitFrequency(s with { Split = true }));
        Assert.Equal(7_030_000, QsoLogger.TransmitFrequency(s with { Split = true, ReceiveOnVfoB = true }));
        Assert.Equal(("SSB", "USB"), QsoLogger.AdifMode(OperatingMode.Usb));
        Assert.Equal(("CW", ""), QsoLogger.AdifMode(OperatingMode.CwReverse));
        Assert.Equal("599", QsoLogger.DefaultRst("CW"));
        Assert.Equal("59", QsoLogger.DefaultRst("SSB"));
        Assert.Equal("", QsoLogger.DefaultRst("FT8"));
    }

    private static string[] Regex(string text, string token) =>
        System.Text.RegularExpressions.Regex.Matches(text, token).Select(m => m.Value).ToArray();
}

[Collection("SerialIo")]
public sealed class WsjtxListenerTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("qmx-wsjtx-").FullName;

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_dir, recursive: true);
    }

    private const string Ft8Adif =
        "<adif_ver:5>3.1.0<programid:6>WSJT-X<EOH>" +
        "<call:5>K1ABC <gridsquare:4>FN42 <mode:3>FT8 <rst_sent:3>-12 <rst_rcvd:3>-08 " +
        "<qso_date:8>20261225 <time_on:6>153015 <qso_date_off:8>20261225 <time_off:6>153130 " +
        "<band:3>40m <freq:8>7.075512 <station_callsign:6>KE4CON <my_gridsquare:4>EM58 <EOR>";

    [Fact]
    public void ParsesTypeTwelve()
    {
        var packet = WsjtxListener.BuildLoggedAdif("WSJT-X", Ft8Adif);
        Assert.True(WsjtxListener.TryParseLoggedAdif(packet, out var adif));
        Assert.Equal(Ft8Adif, adif);
    }

    [Fact]
    public void IgnoresOtherTypesAndGarbage()
    {
        var packet = WsjtxListener.BuildLoggedAdif("WSJT-X", Ft8Adif);
        packet[11] = 1; // type 1 = Status
        Assert.False(WsjtxListener.TryParseLoggedAdif(packet, out _));
        Assert.False(WsjtxListener.TryParseLoggedAdif(new byte[3], out _));
        var bad = WsjtxListener.BuildLoggedAdif("WSJT-X", Ft8Adif);
        bad[0] = 0;
        Assert.False(WsjtxListener.TryParseLoggedAdif(bad, out _));
        var truncated = WsjtxListener.BuildLoggedAdif("WSJT-X", Ft8Adif)[..30];
        Assert.False(WsjtxListener.TryParseLoggedAdif(truncated, out _));
    }

    [Fact]
    public async Task LogsContactSentOverUdpOnce()
    {
        using var log = new QsoLogger(LogStore.Open(Path.Combine(_dir, "log.sqlite")), Path.Combine(_dir, "j.adi"));
        await using var listener = new WsjtxListener(log);
        listener.Start(0); // any free port
        var got = new TaskCompletionSource<(QsoRecord, bool)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource<(QsoRecord, bool)>(TaskCreationOptions.RunContinuationsAsynchronously);
        listener.ContactReceived += (_, c) => { if (!got.TrySetResult(c)) second.TrySetResult(c); };

        using var udp = new UdpClient();
        var packet = WsjtxListener.BuildLoggedAdif("WSJT-X", Ft8Adif);
        await udp.SendAsync(packet, "127.0.0.1", listener.Port);
        var (q, logged) = await got.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(logged);
        Assert.Equal("K1ABC", q.Callsign);
        Assert.Equal(7_075_512, q.FrequencyHz);
        Assert.Equal(QsoSource.Wsjtx, q.Source);

        await udp.SendAsync(packet, "127.0.0.1", listener.Port); // WSJT-X re-sent it
        var (_, loggedAgain) = await second.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(loggedAgain);
        Assert.Equal(1, log.Store.Count());
    }

    [Fact]
    public async Task PortInUseIsReported()
    {
        using var log = new QsoLogger(LogStore.Open(Path.Combine(_dir, "log.sqlite")), Path.Combine(_dir, "j.adi"));
        await using var first = new WsjtxListener(log);
        first.Start(0);
        await using var second = new WsjtxListener(log);
        Assert.Throws<SocketException>(() => second.Start(first.Port));
    }
}
