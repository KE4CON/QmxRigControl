using System.Globalization;
using Microsoft.Data.Sqlite;

namespace QmxRigControl.Services;

/// <summary>
/// The local log of record: a SQLite database (one table, one row per QSO). Nothing else is needed for
/// it to work — no network, no other program (CLAUDE.md core principle, P4).
///
/// Deleting is soft: a deleted QSO keeps its row with <c>deleted = 1</c> and can be restored, so no
/// click can lose a contact (P17: correction and undo without losing work). Before the schema is
/// changed or the file is opened for the first time on a new day, a copy is kept in <c>backups/</c>.
/// </summary>
public sealed class LogStore : IDisposable
{
    public const int SchemaVersion = 1;
    private const int BackupsKept = 14;

    private readonly SqliteConnection _db;
    private readonly object _gate = new();

    public string FilePath { get; }

    private LogStore(string filePath, SqliteConnection db)
    {
        FilePath = filePath;
        _db = db;
    }

    /// <summary>Open (creating if needed) the log at <paramref name="filePath"/>.</summary>
    public static LogStore Open(string filePath)
    {
        string dir = Path.GetDirectoryName(Path.GetFullPath(filePath)) ?? ".";
        Directory.CreateDirectory(dir);
        if (File.Exists(filePath)) DailyBackup(filePath);

        var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = filePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false, // so Dispose really closes the file (backups, tests)
        }.ToString());
        db.Open();
        Exec(db, "PRAGMA journal_mode=WAL;");
        Exec(db, "PRAGMA synchronous=FULL;"); // a logged QSO is on disk before Log returns
        Exec(db, """
            CREATE TABLE IF NOT EXISTS qso (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                call TEXT NOT NULL,
                start_utc TEXT NOT NULL,
                end_utc TEXT,
                freq_hz INTEGER NOT NULL DEFAULT 0,
                band TEXT NOT NULL DEFAULT '',
                mode TEXT NOT NULL DEFAULT '',
                submode TEXT NOT NULL DEFAULT '',
                rst_sent TEXT NOT NULL DEFAULT '',
                rst_rcvd TEXT NOT NULL DEFAULT '',
                name TEXT NOT NULL DEFAULT '',
                grid TEXT NOT NULL DEFAULT '',
                state TEXT NOT NULL DEFAULT '',
                comment TEXT NOT NULL DEFAULT '',
                tx_pwr TEXT NOT NULL DEFAULT '',
                station_call TEXT NOT NULL DEFAULT '',
                my_grid TEXT NOT NULL DEFAULT '',
                source TEXT NOT NULL DEFAULT 'manual',
                deleted INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS qso_call ON qso(call);
            CREATE INDEX IF NOT EXISTS qso_start ON qso(start_utc);
            """);
        Exec(db, $"PRAGMA user_version={SchemaVersion};");
        return new LogStore(filePath, db);
    }

    /// <summary>The native SQLite version actually loaded (CVE pin check, STACK-DOTNET).</summary>
    public string SqliteVersion
    {
        get { lock (_gate) return (string)Scalar("SELECT sqlite_version();")!; }
    }

    public QsoRecord Add(QsoRecord q)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = """
                INSERT INTO qso (call,start_utc,end_utc,freq_hz,band,mode,submode,rst_sent,rst_rcvd,name,grid,state,
                                 comment,tx_pwr,station_call,my_grid,source)
                VALUES ($call,$start,$end,$freq,$band,$mode,$sub,$rs,$rr,$name,$grid,$state,$cmt,$pwr,$sc,$mg,$src);
                SELECT last_insert_rowid();
                """;
            Bind(cmd, q);
            long id = (long)cmd.ExecuteScalar()!;
            return q with { Id = id };
        }
    }

    /// <summary>Correct a stored QSO (same <see cref="QsoRecord.Id"/>).</summary>
    public void Update(QsoRecord q)
    {
        if (q.Id <= 0) throw new ArgumentException("Only a stored QSO can be updated.", nameof(q));
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = """
                UPDATE qso SET call=$call,start_utc=$start,end_utc=$end,freq_hz=$freq,band=$band,mode=$mode,submode=$sub,
                    rst_sent=$rs,rst_rcvd=$rr,name=$name,grid=$grid,state=$state,comment=$cmt,tx_pwr=$pwr,
                    station_call=$sc,my_grid=$mg,source=$src
                WHERE id=$id;
                """;
            Bind(cmd, q);
            cmd.Parameters.AddWithValue("$id", q.Id);
            if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException($"QSO {q.Id} is not in the log.");
        }
    }

    public void SetDeleted(long id, bool deleted)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "UPDATE qso SET deleted=$d WHERE id=$id;";
            cmd.Parameters.AddWithValue("$d", deleted ? 1 : 0);
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>Newest first, not deleted. <paramref name="callContains"/> filters by callsign.</summary>
    public IReadOnlyList<QsoRecord> Recent(int limit, string? callContains = null)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT * FROM qso WHERE deleted=0 AND ($q IS NULL OR call LIKE $q ESCAPE '\\') " +
                              "ORDER BY start_utc DESC, id DESC LIMIT $n;";
            cmd.Parameters.AddWithValue("$q", string.IsNullOrWhiteSpace(callContains)
                ? DBNull.Value
                : "%" + EscapeLike(callContains.Trim().ToUpperInvariant()) + "%");
            cmd.Parameters.AddWithValue("$n", limit);
            return ReadAll(cmd);
        }
    }

    /// <summary>Every QSO that is not deleted, oldest first (for export).</summary>
    public IReadOnlyList<QsoRecord> All()
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT * FROM qso WHERE deleted=0 ORDER BY start_utc, id;";
            return ReadAll(cmd);
        }
    }

    public int Count()
    {
        lock (_gate) return Convert.ToInt32(Scalar("SELECT COUNT(*) FROM qso WHERE deleted=0;"), CultureInfo.InvariantCulture);
    }

    /// <summary>Earlier contacts with this exact callsign (worked-before), newest first.</summary>
    public IReadOnlyList<QsoRecord> WorkedBefore(string callsign, int limit = 20)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT * FROM qso WHERE deleted=0 AND call=$c ORDER BY start_utc DESC LIMIT $n;";
            cmd.Parameters.AddWithValue("$c", callsign.Trim().ToUpperInvariant());
            cmd.Parameters.AddWithValue("$n", limit);
            return ReadAll(cmd);
        }
    }

    /// <summary>True if the log already has this call on this band and mode within ±<paramref name="window"/>
    /// of <paramref name="startUtc"/> — used so an ADIF import or a repeated WSJT-X packet adds nothing twice.</summary>
    public bool HasDuplicate(QsoRecord q, TimeSpan window)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM qso WHERE deleted=0 AND call=$c AND band=$b AND mode=$m " +
                              "AND start_utc BETWEEN $lo AND $hi;";
            cmd.Parameters.AddWithValue("$c", q.Callsign);
            cmd.Parameters.AddWithValue("$b", q.Band);
            cmd.Parameters.AddWithValue("$m", q.Mode);
            cmd.Parameters.AddWithValue("$lo", Iso(q.StartUtc - window));
            cmd.Parameters.AddWithValue("$hi", Iso(q.StartUtc + window));
            return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) > 0;
        }
    }

    public void Dispose()
    {
        lock (_gate) _db.Dispose();
    }

    // ---------------- helpers ----------------

    private static void DailyBackup(string filePath)
    {
        string dir = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(filePath)) ?? ".", "backups");
        Directory.CreateDirectory(dir);
        string name = Path.GetFileNameWithoutExtension(filePath);
        string target = Path.Combine(dir, $"{name}-{DateTime.UtcNow:yyyyMMdd}.sqlite");
        if (!File.Exists(target))
        {
            // Copy through SQLite's own backup API so a WAL file's contents are included.
            using var src = new SqliteConnection($"Data Source={filePath};Mode=ReadOnly;Pooling=False");
            using var dst = new SqliteConnection($"Data Source={target};Pooling=False");
            src.Open();
            dst.Open();
            src.BackupDatabase(dst);
        }
        foreach (var old in Directory.GetFiles(dir, name + "-*.sqlite").OrderByDescending(f => f).Skip(BackupsKept))
            File.Delete(old);
    }

    private object? Scalar(string sql)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }

    private static void Exec(SqliteConnection db, string sql)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static void Bind(SqliteCommand cmd, QsoRecord q)
    {
        var p = cmd.Parameters;
        p.AddWithValue("$call", q.Callsign.Trim().ToUpperInvariant());
        p.AddWithValue("$start", Iso(q.StartUtc));
        p.AddWithValue("$end", q.EndUtc is { } e ? Iso(e) : DBNull.Value);
        p.AddWithValue("$freq", q.FrequencyHz);
        p.AddWithValue("$band", q.Band);
        p.AddWithValue("$mode", q.Mode);
        p.AddWithValue("$sub", q.Submode);
        p.AddWithValue("$rs", q.RstSent);
        p.AddWithValue("$rr", q.RstReceived);
        p.AddWithValue("$name", q.Name);
        p.AddWithValue("$grid", q.Grid);
        p.AddWithValue("$state", q.State);
        p.AddWithValue("$cmt", q.Comment);
        p.AddWithValue("$pwr", q.TxPower);
        p.AddWithValue("$sc", q.StationCallsign);
        p.AddWithValue("$mg", q.MyGrid);
        p.AddWithValue("$src", q.Source);
    }

    private static IReadOnlyList<QsoRecord> ReadAll(SqliteCommand cmd)
    {
        var list = new List<QsoRecord>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new QsoRecord
            {
                Id = r.GetInt64(r.GetOrdinal("id")),
                Callsign = r.GetString(r.GetOrdinal("call")),
                StartUtc = ParseIso(r.GetString(r.GetOrdinal("start_utc"))),
                EndUtc = r.IsDBNull(r.GetOrdinal("end_utc")) ? null : ParseIso(r.GetString(r.GetOrdinal("end_utc"))),
                FrequencyHz = r.GetInt64(r.GetOrdinal("freq_hz")),
                Band = r.GetString(r.GetOrdinal("band")),
                Mode = r.GetString(r.GetOrdinal("mode")),
                Submode = r.GetString(r.GetOrdinal("submode")),
                RstSent = r.GetString(r.GetOrdinal("rst_sent")),
                RstReceived = r.GetString(r.GetOrdinal("rst_rcvd")),
                Name = r.GetString(r.GetOrdinal("name")),
                Grid = r.GetString(r.GetOrdinal("grid")),
                State = r.GetString(r.GetOrdinal("state")),
                Comment = r.GetString(r.GetOrdinal("comment")),
                TxPower = r.GetString(r.GetOrdinal("tx_pwr")),
                StationCallsign = r.GetString(r.GetOrdinal("station_call")),
                MyGrid = r.GetString(r.GetOrdinal("my_grid")),
                Source = r.GetString(r.GetOrdinal("source")),
            });
        }
        return list;
    }

    // Sortable ISO-8601 UTC text ("2026-12-25T14:03:07Z"), so string order = time order.
    private static string Iso(DateTime utc) =>
        DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static DateTime ParseIso(string s) =>
        DateTime.ParseExact(s, "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);

    private static string EscapeLike(string s) => s.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
}
