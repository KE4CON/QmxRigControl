using System.Globalization;
using QmxRigControl.CatEngine;

namespace QmxRigControl.RigModel;

/// <summary>
/// The radio as clean C# properties, events and async commands. Talks CAT through an
/// <see cref="ICatTransport"/>; the UI never sees a CAT string (P7).
///
/// One request is outstanding at a time (the radio answers in order and "?;" carries no command code,
/// so serialising is the only way to know which request failed). Replies the radio sends on its own
/// (AI mode) are applied to <see cref="State"/> too.
///
/// Transmitting is gated (P8): <see cref="SetTransmitAsync"/> and <see cref="SendCwAsync"/> refuse
/// unless <see cref="TransmitAllowed"/> has been set by an explicit operator action.
/// </summary>
public sealed class Transceiver : IAsyncDisposable
{
    public static readonly TimeSpan DefaultReplyTimeout = TimeSpan.FromMilliseconds(1500);
    public static readonly TimeSpan DefaultPollInterval = TimeSpan.FromMilliseconds(250);

    private readonly ICatTransport _transport;
    private readonly CatFrameParser _parser = new();
    private readonly SemaphoreSlim _requestGate = new(1, 1);
    private readonly object _pendingLock = new();
    private readonly TimeSpan _replyTimeout;

    private PendingRequest? _pending;
    private CancellationTokenSource? _pollCts;
    private Task? _pollTask;
    private RadioState _state = new();

    public Transceiver(ICatTransport transport, TimeSpan? replyTimeout = null)
    {
        _transport = transport;
        _replyTimeout = replyTimeout ?? DefaultReplyTimeout;
        _transport.DataReceived += OnDataReceived;
    }

    public FirmwareInfo? Firmware { get; private set; }
    public RadioCapabilities Capabilities { get; private set; } = RadioCapabilities.Qdx;
    public bool IsConnected => _transport.IsOpen && Firmware != null;

    /// <summary>Must be set true by an explicit operator action before anything can transmit.</summary>
    public bool TransmitAllowed { get; set; }

    public RadioState State => _state;

    /// <summary>Raised (on a background thread) whenever <see cref="State"/> changes.</summary>
    public event EventHandler<RadioState>? StateChanged;

    /// <summary>Raised (on a background thread) with text from the QMX's CW decoder.</summary>
    public event EventHandler<string>? CwDecoded;

    /// <summary>Raised when background polling hits an error (P6: surfaced, never swallowed).</summary>
    public event EventHandler<Exception>? PollError;

    /// <summary>Open the port, identify the radio, and read its full state.</summary>
    public async Task ConnectAsync(CancellationToken ct = default)
    {
        if (!_transport.IsOpen)
            await _transport.OpenAsync(ct);
        _parser.Reset();

        var id = await RequestAsync(CatCommands.Identity, ct);
        if (id.Payload != CatCommands.Ts480Id)
            throw new CatException($"Unexpected ID reply \"{id}\" — is this a QRP Labs QMX/QDX?");

        var vn = await RequestAsync(CatCommands.FirmwareVersion, ct);
        Firmware = FirmwareInfo.Parse(vn.Payload);
        Capabilities = RadioCapabilities.For(Firmware.Family);

        await RefreshAsync(ct);
    }

    public async Task DisconnectAsync()
    {
        await StopPollingAsync();
        Firmware = null;
        await _transport.CloseAsync();
    }

    /// <summary>Read everything once.</summary>
    public async Task RefreshAsync(CancellationToken ct = default)
    {
        await RefreshFastAsync(ct);
        var fb = await RequestAsync(CatCommands.VfoB, ct);
        var ag = await RequestAsync(CatCommands.AfGain, ct);
        var s = _state with
        {
            VfoBHz = ParseLong(fb.Payload),
            AfGainDb = ParseAfGain(ag.Payload),
        };
        if (Capabilities.RfGain)
            s = s with { RfGainDb = ParseInt((await RequestAsync(CatCommands.RfGain, ct)).Payload) };
        if (Capabilities.Cw)
            s = s with { KeyerWpm = ParseInt((await RequestAsync(CatCommands.KeyerSpeed, ct)).Payload) };
        Publish(s);
    }

    /// <summary>The per-tick poll: IF (frequency, mode, TX, RIT, split) plus meters on a QMX.</summary>
    private async Task RefreshFastAsync(CancellationToken ct)
    {
        var info = await RequestAsync(CatCommands.Information, ct);
        if (!IfStatus.TryParse(info.Payload, out var st))
            throw new CatException($"Could not read the IF reply \"{info}\".");

        var s = _state with
        {
            Mode = st.Mode,
            Transmitting = st.Transmitting,
            Split = st.Split,
            RitOn = st.RitOn,
            RitOffsetHz = st.RitOffsetHz,
            ReceiveOnVfoB = st.ReceiveOnVfoB,
        };
        // IF carries the operating (receive) frequency.
        s = st.ReceiveOnVfoB ? s with { VfoBHz = st.FrequencyHz } : s with { VfoAHz = st.FrequencyHz };

        if (Capabilities.Meters)
        {
            var sm = await RequestAsync(CatCommands.SMeter, ct);
            var sw = await RequestAsync(CatCommands.Swr, ct);
            var pc = await RequestAsync(CatCommands.Power, ct);
            s = s with
            {
                SMeterDb = ParseInt(sm.Payload),
                Swr = sw.Payload.Length == 0 ? null : ParseInt(sw.Payload) / 100.0,
                PowerWatts = ParseInt(pc.Payload) / 10.0,
            };
        }
        if (Capabilities.LcdMirror)
            s = s with { LcdText = (await RequestAsync(CatCommands.LcdText, ct)).Payload };

        Publish(s);

        if (Capabilities.CwDecoder)
        {
            var tb = await RequestAsync(CatCommands.CwDecodeBuffer, ct);
            string text = ParseCwBuffer(tb.Payload);
            if (text.Length > 0) CwDecoded?.Invoke(this, text);
        }
    }

    public void StartPolling(TimeSpan? interval = null)
    {
        if (_pollTask != null) return;
        _pollCts = new CancellationTokenSource();
        var token = _pollCts.Token;
        var period = interval ?? DefaultPollInterval;
        _pollTask = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(period);
            try
            {
                while (await timer.WaitForNextTickAsync(token))
                {
                    try { await RefreshFastAsync(token); }
                    catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
                    catch (Exception ex) { PollError?.Invoke(this, ex); }
                }
            }
            catch (OperationCanceledException) { }
        }, CancellationToken.None);
    }

    public async Task StopPollingAsync()
    {
        if (_pollCts == null) return;
        await _pollCts.CancelAsync();
        if (_pollTask != null)
        {
            try { await _pollTask; } catch (OperationCanceledException) { }
        }
        _pollCts.Dispose();
        _pollCts = null;
        _pollTask = null;
    }

    // ---------------- Commands ----------------

    public async Task SetFrequencyAsync(long hz, bool vfoB = false, CancellationToken ct = default)
    {
        string cmd = vfoB ? CatCommands.VfoB : CatCommands.VfoA;
        await SendAsync(CatCommandBuilder.SetFrequency(cmd, hz), ct);
        Publish(vfoB ? _state with { VfoBHz = hz } : _state with { VfoAHz = hz });
    }

    public async Task SetModeAsync(OperatingMode mode, CancellationToken ct = default)
    {
        if (!Capabilities.Cw && mode is not (OperatingMode.Usb or OperatingMode.Lsb))
            throw new NotSupportedException($"{mode.DisplayName()} is not available on this radio.");
        await SendAsync(CatCommandBuilder.SetMode(mode), ct);
        Publish(_state with { Mode = mode });
    }

    public async Task SetSplitAsync(bool on, CancellationToken ct = default)
    {
        await SendAsync(CatCommandBuilder.SetSplit(on), ct);
        Publish(_state with { Split = on });
    }

    /// <summary>Turn the radio's I/Q mode on or off (CAT Q9). While it is on the USB audio carries raw I/Q
    /// for the waterfall instead of demodulated audio, so WSJT-X and similar programs can't use it.</summary>
    public async Task SetIqModeAsync(bool on, CancellationToken ct = default)
    {
        await SendAsync(CatCommandBuilder.SetIqMode(on), ct);
        Publish(_state with { IqMode = on });
    }

    public async Task SetRitAsync(bool on, CancellationToken ct = default)
    {
        await SendAsync(CatCommandBuilder.SetRit(on), ct);
        Publish(_state with { RitOn = on });
    }

    /// <summary>Set the RIT offset (−999…+999 Hz) and turn RIT on. Clears first (RC), then RU/RD, so the
    /// result is the same whether the radio's "CAT RU and RD" menu is absolute or relative.</summary>
    public async Task SetRitOffsetAsync(int hz, CancellationToken ct = default)
    {
        if (hz is < -999 or > 999) throw new ArgumentOutOfRangeException(nameof(hz), "RIT can move at most 999 Hz from the dial.");
        await SendAsync(CatCommandBuilder.ClearRit(), ct);
        if (hz != 0) await SendAsync(CatCommandBuilder.RitOffset(hz), ct);
        await SendAsync(CatCommandBuilder.SetRit(true), ct);
        Publish(_state with { RitOn = true, RitOffsetHz = hz });
    }

    public async Task SetAfGainAsync(double db, CancellationToken ct = default)
    {
        int steps = (int)Math.Round(db * 4);
        await SendAsync(CatCommandBuilder.SetAfGainSteps(steps), ct);
        Publish(_state with { AfGainDb = steps / 4.0 });
    }

    public async Task SetRfGainAsync(int db, CancellationToken ct = default)
    {
        RequireQmx(Capabilities.RfGain, "RF gain");
        await SendAsync(CatCommandBuilder.SetRfGain(db), ct);
        Publish(_state with { RfGainDb = db });
    }

    public async Task SetKeyerSpeedAsync(int wpm, CancellationToken ct = default)
    {
        RequireQmx(Capabilities.Cw, "Keyer speed");
        await SendAsync(CatCommandBuilder.SetKeyerSpeed(wpm), ct);
        Publish(_state with { KeyerWpm = wpm });
    }

    public Task BandUpAsync(CancellationToken ct = default)
    {
        RequireQmx(Capabilities.BandCommands, "Band up/down");
        return SendAsync(CatCommandBuilder.Get(CatCommands.BandUp), ct);
    }

    public Task BandDownAsync(CancellationToken ct = default)
    {
        RequireQmx(Capabilities.BandCommands, "Band up/down");
        return SendAsync(CatCommandBuilder.Get(CatCommands.BandDown), ct);
    }

    /// <summary>Key or unkey the transmitter. Unkeying is always allowed; keying needs
    /// <see cref="TransmitAllowed"/> (P8).</summary>
    public async Task SetTransmitAsync(bool transmit, CancellationToken ct = default)
    {
        if (transmit && !TransmitAllowed)
            throw new TransmitNotAllowedException();
        await SendAsync(CatCommandBuilder.SetTransmit(transmit), ct);
        Publish(_state with { Transmitting = transmit });
    }

    /// <summary>Send text as CW through the QMX's keyer (KY). Needs <see cref="TransmitAllowed"/>.</summary>
    public Task SendCwAsync(string text, CancellationToken ct = default)
    {
        RequireQmx(Capabilities.Cw, "CW sending");
        if (!TransmitAllowed)
            throw new TransmitNotAllowedException();
        return SendAsync(CatCommandBuilder.SendCw(text), ct);
    }

    // ---------------- Plumbing ----------------

    /// <summary>Send a set command. Sets give no reply unless they fail ("?;"), so each set is
    /// followed by an ID query: the radio answers in order, so an ID reply with no "?;" before it
    /// proves the set was accepted.</summary>
    private async Task SendAsync(byte[] command, CancellationToken ct)
    {
        await _requestGate.WaitAsync(ct);
        try
        {
            var pending = Begin(CatCommands.Identity);
            await _transport.WriteAsync(command, ct);
            await _transport.WriteAsync(CatCommandBuilder.Get(CatCommands.Identity), ct);
            var reply = await AwaitReply(pending, ct);
            if (reply.IsError)
                throw new CatException($"The radio refused \"{System.Text.Encoding.ASCII.GetString(command)}\".");
        }
        finally
        {
            _requestGate.Release();
        }
    }

    private async Task<CatResponse> RequestAsync(string command, CancellationToken ct)
    {
        await _requestGate.WaitAsync(ct);
        try
        {
            var pending = Begin(command);
            await _transport.WriteAsync(CatCommandBuilder.Get(command), ct);
            var reply = await AwaitReply(pending, ct);
            if (reply.IsError)
                throw new CatException($"The radio answered \"?;\" to {command}.");
            return reply;
        }
        finally
        {
            _requestGate.Release();
        }
    }

    private PendingRequest Begin(string expected)
    {
        var p = new PendingRequest(expected);
        lock (_pendingLock) _pending = p;
        return p;
    }

    private async Task<CatResponse> AwaitReply(PendingRequest pending, CancellationToken ct)
    {
        try
        {
            return await pending.Completion.Task.WaitAsync(_replyTimeout, ct);
        }
        catch (TimeoutException)
        {
            throw new CatException($"No reply to {pending.Expected} within {_replyTimeout.TotalMilliseconds:F0} ms.");
        }
        finally
        {
            lock (_pendingLock) if (ReferenceEquals(_pending, pending)) _pending = null;
        }
    }

    private void OnDataReceived(object? sender, byte[] data)
    {
        IReadOnlyList<CatResponse> messages;
        lock (_parser) messages = _parser.Feed(data);

        foreach (var msg in messages)
        {
            PendingRequest? p;
            lock (_pendingLock) p = _pending;

            if (p != null && (msg.IsError || msg.Command == p.Expected))
            {
                p.Completion.TrySetResult(msg);
                continue;
            }
            ApplyUnsolicited(msg);
        }
    }

    /// <summary>AI-mode and stray replies: fold what we recognise into State.</summary>
    private void ApplyUnsolicited(CatResponse msg)
    {
        switch (msg.Command)
        {
            case CatCommands.VfoA: Publish(_state with { VfoAHz = ParseLong(msg.Payload) }); break;
            case CatCommands.VfoB: Publish(_state with { VfoBHz = ParseLong(msg.Payload) }); break;
            case CatCommands.Mode when msg.Payload.Length > 0:
                Publish(_state with { Mode = OperatingModeExtensions.FromCatDigit(msg.Payload[0]) }); break;
            case CatCommands.TransmitState: Publish(_state with { Transmitting = msg.Payload == "1" }); break;
        }
    }

    private void Publish(RadioState next)
    {
        if (next == _state) return;
        _state = next;
        StateChanged?.Invoke(this, next);
    }

    private static void RequireQmx(bool capable, string what)
    {
        if (!capable) throw new NotSupportedException($"{what} is only available on the QMX/QMX+.");
    }

    internal static long ParseLong(string s) =>
        long.TryParse(s.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var v)
            ? v : throw new CatException($"Expected a number, got \"{s}\".");

    internal static int ParseInt(string s) =>
        int.TryParse(s.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var v)
            ? v : throw new CatException($"Expected a number, got \"{s}\".");

    /// <summary>QMX: "0nnn" in 0.25 dB steps. QDX: plain dB ("AG21;"). UNVERIFIED which form a QDX
    /// returns for a get — its manual's example is a set.</summary>
    internal static double ParseAfGain(string payload) =>
        payload.Length == 4 && payload[0] == '0' ? ParseInt(payload) / 4.0 : ParseInt(payload);

    /// <summary>TB payload "tnns": t = send status (1 digit), nn = count, s = text.</summary>
    internal static string ParseCwBuffer(string payload)
    {
        if (payload.Length < 3) return "";
        if (!int.TryParse(payload.AsSpan(1, 2), NumberStyles.None, CultureInfo.InvariantCulture, out int n)) return "";
        return payload.Length >= 3 + n ? payload.Substring(3, n) : payload[3..];
    }

    public async ValueTask DisposeAsync()
    {
        await StopPollingAsync();
        _transport.DataReceived -= OnDataReceived;
    }

    private sealed class PendingRequest(string expected)
    {
        public string Expected { get; } = expected;
        public TaskCompletionSource<CatResponse> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}

public class CatException(string message) : Exception(message);

public sealed class TransmitNotAllowedException()
    : InvalidOperationException("Transmit is locked. Unlock it before keying the radio.");
