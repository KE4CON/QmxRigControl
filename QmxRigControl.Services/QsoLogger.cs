using System.Text;
using QmxRigControl.CatEngine;
using QmxRigControl.RigModel;

namespace QmxRigControl.Services;

/// <summary>
/// Logging, end to end: every new QSO is appended to an ADIF journal file first (plain text any logger
/// can read), then stored in the <see cref="LogStore"/> database. Either copy alone is enough to rebuild
/// the log (P4, the backup-of-record principle). Integrations only ever read from here.
/// Thread-safe: the WSJT-X listener logs from a background thread.
/// </summary>
public sealed class QsoLogger : IDisposable
{
    public const string JournalFileName = "qmxrigcontrol-journal.adi";
    public static readonly TimeSpan DuplicateWindow = TimeSpan.FromMinutes(2);

    private readonly object _journalGate = new();
    private readonly string _programVersion;

    public QsoLogger(LogStore store, string journalPath, string programVersion = "0.3")
    {
        Store = store;
        JournalPath = journalPath;
        _programVersion = programVersion;
    }

    public LogStore Store { get; }
    public string JournalPath { get; }

    /// <summary>Raised after a QSO is safely stored (any thread).</summary>
    public event EventHandler<QsoRecord>? QsoAdded;

    public static QsoLogger OpenDefault(string programVersion = "0.3")
    {
        var store = LogStore.Open(AppPaths.LogDatabaseFile);
        return new QsoLogger(store, Path.Combine(AppPaths.LogFilesFolder, JournalFileName), programVersion);
    }

    /// <summary>Log a new contact: journal first, then database.</summary>
    public QsoRecord Log(QsoRecord q)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(q.Callsign);
        var clean = q with { Callsign = q.Callsign.Trim().ToUpperInvariant(), Id = 0 };
        AppendJournal(clean);
        var stored = Store.Add(clean);
        QsoAdded?.Invoke(this, stored);
        return stored;
    }

    /// <summary>Log unless the same call/band/mode is already logged within <see cref="DuplicateWindow"/>.
    /// Returns null for a duplicate.</summary>
    public QsoRecord? LogUnlessDuplicate(QsoRecord q) =>
        Store.HasDuplicate(q with { Callsign = q.Callsign.Trim().ToUpperInvariant() }, DuplicateWindow) ? null : Log(q);

    public sealed record ImportResult(int Added, int Duplicates, IReadOnlyList<string> Problems);

    /// <summary>Import an ADIF file. Contacts already in the log are skipped, so importing the same file
    /// twice adds nothing. A bad record is reported, never thrown (P6).</summary>
    public ImportResult ImportAdif(string path)
    {
        var read = Adif.Read(File.ReadAllBytes(path));
        int added = 0, dupes = 0;
        foreach (var q in read.Records)
        {
            if (LogUnlessDuplicate(q with { Source = QsoSource.Import }) != null) added++;
            else dupes++;
        }
        return new ImportResult(added, dupes, read.Problems);
    }

    /// <summary>Write the whole log (not deleted) to an ADIF file. An existing file is kept as .bak.</summary>
    public int ExportAdif(string path)
    {
        var all = Store.All();
        string? dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (dir != null) Directory.CreateDirectory(dir);
        string temp = path + ".tmp";
        File.WriteAllText(temp, Adif.Document(all, _programVersion), new UTF8Encoding(false));
        if (File.Exists(path)) File.Replace(temp, path, path + ".bak");
        else File.Move(temp, path);
        return all.Count;
    }

    private void AppendJournal(QsoRecord q)
    {
        lock (_journalGate)
        {
            string? dir = Path.GetDirectoryName(Path.GetFullPath(JournalPath));
            if (dir != null) Directory.CreateDirectory(dir);
            bool isNew = !File.Exists(JournalPath) || new FileInfo(JournalPath).Length == 0;
            using var fs = new FileStream(JournalPath, FileMode.Append, FileAccess.Write, FileShare.Read);
            using var w = new StreamWriter(fs, new UTF8Encoding(false));
            if (isNew) w.Write(Adif.Header(_programVersion));
            w.Write(Adif.Record(q));
            w.Flush();
            fs.Flush(flushToDisk: true);
        }
    }

    public void Dispose() => Store.Dispose();

    // ---------------- Filling a QSO from the radio ----------------

    /// <summary>The transmit frequency: with split on, the VFO the radio is not receiving on.</summary>
    public static long TransmitFrequency(RadioState s) =>
        s.Split ? (s.ReceiveOnVfoB ? s.VfoAHz : s.VfoBHz) : s.ReceiveFrequencyHz;

    /// <summary>ADIF MODE/SUBMODE for the radio's mode. DIGI defaults to FT8 — the operator can change it,
    /// and contacts logged by WSJT-X carry their own mode.</summary>
    public static (string Mode, string Submode) AdifMode(OperatingMode mode) => mode switch
    {
        OperatingMode.Usb => ("SSB", "USB"),
        OperatingMode.Lsb => ("SSB", "LSB"),
        OperatingMode.Cw or OperatingMode.CwReverse => ("CW", ""),
        OperatingMode.Am => ("AM", ""),
        OperatingMode.Fsk or OperatingMode.FskReverse => ("FT8", ""),
        _ => ("", ""),
    };

    /// <summary>The usual starting report for a mode (599 CW, 59 phone, blank for digital).</summary>
    public static string DefaultRst(string adifMode) => adifMode switch
    {
        "CW" => "599",
        "SSB" or "AM" or "FM" => "59",
        _ => "",
    };
}
