using System.Collections.ObjectModel;
using System.Globalization;
using System.Net.Sockets;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QmxRigControl.RigModel;
using QmxRigControl.Services;

namespace QmxRigControl.UI.ViewModels;

/// <summary>
/// The logbook window. Field order and button names follow IcomRigControl's QSO Logger (Callsign, RST
/// Sent, RST Rcvd, Name, Grid, St, Notes, "Log QSO", "Export ADIF", "Import ADIF…") so an operator who
/// knows one program knows the other (P17). Frequency and mode follow the radio until the operator types
/// over them, and work with no radio at all. Enter logs, Esc clears.
/// </summary>
public sealed partial class LoggerViewModel : ObservableObject
{
    public const int RecentShown = 200;

    private readonly QsoLogger _logger;
    private readonly AppSettings _settings;
    private readonly IUiDispatcher _ui;
    private readonly Func<DateTime> _utcNow;
    private readonly WsjtxListener _wsjtx;
    private RadioState? _radio;
    private bool _settingFromRadio;
    private QsoRecord? _lastLogged;

    public LoggerViewModel(QsoLogger logger, AppSettings settings, IUiDispatcher ui, Func<DateTime>? utcNow = null)
    {
        _logger = logger;
        _settings = settings;
        _ui = ui;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
        _myCall = settings.Callsign;
        _myGrid = settings.MyGrid;
        _wsjtxPort = settings.WsjtxPort.ToString(CultureInfo.InvariantCulture);
        _wsjtx = new WsjtxListener(logger);
        _wsjtx.ContactReceived += (_, c) => _ui.Post(() => OnWsjtxContact(c.Qso, c.Logged));
        _wsjtx.Problem += (_, msg) => _ui.Post(() => SetStatus(msg, error: true));
        _logger.QsoAdded += (_, _) => _ui.Post(Refresh);
        Refresh();
        if (settings.WsjtxListen) StartWsjtx();
    }

    public IFileDialogs? Dialogs { get; set; }

    public string DatabasePath => _logger.Store.FilePath;
    public string JournalPath => _logger.JournalPath;

    // ---------------- Entry fields ----------------

    [ObservableProperty] private string _callsign = "";
    [ObservableProperty] private string _rstSent = "";
    [ObservableProperty] private string _rstReceived = "";
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _grid = "";
    [ObservableProperty] private string _state = "";
    [ObservableProperty] private string _notes = "";
    [ObservableProperty] private string _frequencyMHz = "";
    [ObservableProperty] private string _mode = "";
    [ObservableProperty] private string _submode = "";
    [ObservableProperty] private bool _followRadio = true;
    [ObservableProperty] private string _radioSourceText = "No radio — type the frequency and mode";
    [ObservableProperty] private string _workedBeforeText = "";
    [ObservableProperty] private string _myCall;
    [ObservableProperty] private string _myGrid;

    private DateTime? _startUtc;

    partial void OnCallsignChanged(string value)
    {
        if (!string.IsNullOrWhiteSpace(value) && _startUtc == null) _startUtc = _utcNow(); // TIME_ON = when the QSO began
        if (string.IsNullOrWhiteSpace(value)) _startUtc = null;
        UpdateWorkedBefore(value);
    }

    partial void OnFrequencyMHzChanged(string value) { if (!_settingFromRadio) FollowRadio = false; }
    partial void OnModeChanged(string value)
    {
        if (!_settingFromRadio) FollowRadio = false;
        if (string.IsNullOrEmpty(RstSent) || RstSent is "599" or "59") RstSent = QsoLogger.DefaultRst(value.ToUpperInvariant());
        if (string.IsNullOrEmpty(RstReceived) || RstReceived is "599" or "59") RstReceived = QsoLogger.DefaultRst(value.ToUpperInvariant());
    }

    partial void OnMyCallChanged(string value) => _settings.Callsign = value.Trim().ToUpperInvariant();
    partial void OnMyGridChanged(string value) => _settings.MyGrid = value.Trim();

    /// <summary>Called with every radio update (null when disconnected).</summary>
    public void OnRadioState(RadioState? state)
    {
        _radio = state;
        RadioSourceText = state == null
            ? "No radio — type the frequency and mode"
            : FollowRadio ? "Frequency and mode from the radio" : "Typed by you — press \"From radio\" to follow the radio again";
        if (state != null && FollowRadio) ApplyRadio(state);
    }

    [RelayCommand]
    private void UseRadio()
    {
        FollowRadio = true;
        if (_radio != null) ApplyRadio(_radio);
        OnRadioState(_radio);
    }

    private void ApplyRadio(RadioState s)
    {
        _settingFromRadio = true;
        try
        {
            FrequencyMHz = (QsoLogger.TransmitFrequency(s) / 1_000_000m).ToString("0.000000", CultureInfo.InvariantCulture);
            var (mode, sub) = QsoLogger.AdifMode(s.Mode);
            Mode = mode;
            Submode = sub;
        }
        finally { _settingFromRadio = false; }
    }

    private void UpdateWorkedBefore(string call)
    {
        string c = call.Trim().ToUpperInvariant();
        if (c.Length < 3) { WorkedBeforeText = ""; return; }
        try
        {
            var before = _logger.Store.WorkedBefore(c, 5);
            WorkedBeforeText = before.Count == 0
                ? "New call"
                : $"Worked before {before.Count}{(before.Count == 5 ? "+" : "")}×, last {before[0].StartUtc:yyyy-MM-dd} {before[0].Band} {before[0].Mode}";
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
        {
            WorkedBeforeText = "";
            SetStatus($"Log not readable: {ex.Message}", error: true);
        }
    }

    // ---------------- Actions ----------------

    [RelayCommand]
    private void LogQso()
    {
        string call = Callsign.Trim().ToUpperInvariant();
        if (call.Length < 3 || call.Any(ch => !(char.IsAsciiLetterOrDigit(ch) || ch == '/')))
        {
            SetStatus("Type the other station's callsign first (letters, digits and /).", error: true);
            return;
        }
        long hz = 0;
        if (!string.IsNullOrWhiteSpace(FrequencyMHz)
            && !(decimal.TryParse(FrequencyMHz.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var mhz)
                 && (hz = (long)Math.Round(mhz * 1_000_000m)) > 0))
        {
            SetStatus($"\"{FrequencyMHz}\" is not a frequency in MHz (for example 7.030).", error: true);
            return;
        }

        var q = new QsoRecord
        {
            Callsign = call,
            StartUtc = _startUtc ?? _utcNow(),
            EndUtc = _utcNow(),
            FrequencyHz = hz,
            Band = hz > 0 ? BandPlan.Find(hz)?.Name ?? "" : "",
            Mode = Mode.Trim().ToUpperInvariant(),
            Submode = Submode.Trim().ToUpperInvariant(),
            RstSent = RstSent.Trim(),
            RstReceived = RstReceived.Trim(),
            Name = Name.Trim(),
            Grid = Grid.Trim(),
            State = State.Trim().ToUpperInvariant(),
            Comment = Notes.Trim(),
            StationCallsign = MyCall.Trim().ToUpperInvariant(),
            MyGrid = MyGrid.Trim(),
            Source = QsoSource.Manual,
        };
        try
        {
            _lastLogged = _logger.Log(q);
            CanUndo = true;
            SetStatus($"Logged {call} at {q.StartUtc:HH:mm} UTC{(hz > 0 ? $" on {q.Band}" : "")}.");
            ClearEntry();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            // Nothing is cleared, so the operator can try again (P17: never lose work).
            SetStatus($"Could not save this contact: {ex.Message}. Your entry is still here — try Log QSO again.", error: true);
        }
    }

    [RelayCommand]
    private void ClearEntry()
    {
        Callsign = Name = Grid = State = Notes = "";
        RstSent = RstReceived = QsoLogger.DefaultRst(Mode.ToUpperInvariant());
        _startUtc = null;
        WorkedBeforeText = "";
    }

    [ObservableProperty] private bool _canUndo;

    /// <summary>Take back the last contact logged here (soft delete — it stays in the database and journal).</summary>
    [RelayCommand]
    private void UndoLast()
    {
        if (_lastLogged == null) return;
        _logger.Store.SetDeleted(_lastLogged.Id, true);
        SetStatus($"Removed {_lastLogged.Callsign} from the log. (It is kept in the journal file.)");
        _lastLogged = null;
        CanUndo = false;
        Refresh();
    }

    // ---------------- List ----------------

    public ObservableCollection<QsoRowViewModel> Recent { get; } = new();
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private string _countText = "";

    partial void OnSearchChanged(string value) => Refresh();

    public void Refresh()
    {
        try
        {
            Recent.Clear();
            foreach (var q in _logger.Store.Recent(RecentShown, Search)) Recent.Add(new QsoRowViewModel(q));
            CountText = $"{_logger.Store.Count()} contacts in the log";
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
        {
            SetStatus($"Log not readable: {ex.Message}", error: true);
        }
    }

    // ---------------- ADIF ----------------

    [RelayCommand]
    private async Task ExportAdifAsync()
    {
        if (Dialogs == null) return;
        string? path = await Dialogs.PickAdifToSaveAsync($"qmxrigcontrol-{_utcNow():yyyyMMdd}.adi");
        if (path == null) return;
        try
        {
            int n = _logger.ExportAdif(path);
            SetStatus($"Exported {n} contacts to {path}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetStatus($"Could not write {path}: {ex.Message}", error: true);
        }
    }

    [RelayCommand]
    private async Task ImportAdifAsync()
    {
        if (Dialogs == null) return;
        string? path = await Dialogs.PickAdifToOpenAsync();
        if (path == null) return;
        try
        {
            var r = _logger.ImportAdif(path);
            string problems = r.Problems.Count == 0 ? "" : $" {r.Problems.Count} could not be read (first: {r.Problems[0]})";
            SetStatus($"Imported {r.Added} contacts; {r.Duplicates} were already in the log.{problems}", error: r.Problems.Count > 0);
            Refresh();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetStatus($"Could not read {path}: {ex.Message}", error: true);
        }
    }

    // ---------------- WSJT-X ----------------

    [ObservableProperty, NotifyPropertyChangedFor(nameof(WsjtxButtonText))] private bool _wsjtxListening;
    [ObservableProperty] private string _wsjtxPort;

    public string WsjtxButtonText => WsjtxListening ? "WSJT-X: listening — click to stop" : "WSJT-X: off — click to listen";

    [RelayCommand]
    private async Task ToggleWsjtxAsync()
    {
        if (WsjtxListening)
        {
            await _wsjtx.StopAsync();
            WsjtxListening = false;
            _settings.WsjtxListen = false;
            SetStatus("No longer listening for WSJT-X.");
        }
        else
        {
            StartWsjtx();
        }
    }

    private void StartWsjtx()
    {
        if (!int.TryParse(WsjtxPort, NumberStyles.None, CultureInfo.InvariantCulture, out int port) || port is < 1 or > 65535)
        {
            SetStatus($"\"{WsjtxPort}\" is not a port number. WSJT-X uses 2237 unless you changed it.", error: true);
            return;
        }
        try
        {
            _wsjtx.Start(port);
            WsjtxListening = true;
            _settings.WsjtxListen = true;
            _settings.WsjtxPort = port;
            SetStatus($"Listening for WSJT-X on port {port}. Contacts you log in WSJT-X will appear here.");
        }
        catch (SocketException)
        {
            SetStatus($"Port {port} is already in use by another program (often GridTracker or JTAlert). " +
                      "Close it, or set WSJT-X and this box to another port.", error: true);
        }
    }

    private void OnWsjtxContact(QsoRecord q, bool logged)
    {
        SetStatus(logged
            ? $"From WSJT-X: logged {q.Callsign} {q.Band} {q.Mode}."
            : $"From WSJT-X: {q.Callsign} was already in the log, not added again.");
        Refresh();
    }

    public async Task ShutdownAsync() => await _wsjtx.StopAsync();

    // ---------------- Status ----------------

    [ObservableProperty] private string _statusText = "";
    [ObservableProperty] private bool _statusIsError;

    private void SetStatus(string text, bool error = false)
    {
        StatusText = text;
        StatusIsError = error;
    }
}

/// <summary>One row of the log list.</summary>
public sealed class QsoRowViewModel(QsoRecord q)
{
    public QsoRecord Qso { get; } = q;
    public string Time => Qso.StartUtc.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
    public string Callsign => Qso.Callsign;
    public string Band => Qso.Band;
    public string Mode => string.IsNullOrEmpty(Qso.Submode) ? Qso.Mode : $"{Qso.Mode} {Qso.Submode}";
    public string Rst => $"{Qso.RstSent}/{Qso.RstReceived}";
    public string Frequency => Qso.FrequencyHz > 0 ? (Qso.FrequencyHz / 1_000_000m).ToString("0.000###", CultureInfo.InvariantCulture) : "";
    public string Name => Qso.Name;
    public string Grid => Qso.Grid;
    public string Source => Qso.Source switch
    {
        QsoSource.Wsjtx => "WSJT-X",
        QsoSource.Import => "import",
        _ => "",
    };
}
