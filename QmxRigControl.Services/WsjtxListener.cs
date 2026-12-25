using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace QmxRigControl.Services;

/// <summary>
/// Receives contacts that WSJT-X (or JTDX) logs, over its UDP "NetworkMessage" protocol, and logs them
/// here. Only message type 12, "Logged ADIF", is used: it carries the contact as ADIF text, which this
/// program already reads. Listening only — nothing is ever sent to WSJT-X.
///
/// Wire format (WSJT-X Network/NetworkMessage.hpp; also the TR4W "WSJT-X UDP Interface API" notes —
/// two sources agree, community): big-endian; quint32 magic 0xADBCCBDA, quint32 schema, quint32 message
/// type, then the Id as utf8 (quint32 byte length, 0xFFFFFFFF = null), then for type 12 the ADIF text as
/// utf8. Default port 2237 (WSJT-X Settings → Reporting → UDP Server).
/// </summary>
public sealed class WsjtxListener : IAsyncDisposable
{
    public const int DefaultPort = 2237;
    public const uint Magic = 0xADBCCBDA;
    public const uint LoggedAdifType = 12;

    private readonly QsoLogger _logger;
    private UdpClient? _udp;
    private CancellationTokenSource? _cts;
    private Task? _loop;

    public WsjtxListener(QsoLogger logger) => _logger = logger;

    public bool IsListening => _udp != null;
    public int Port { get; private set; }

    /// <summary>A contact arrived and was logged (or was a duplicate: Logged is false).</summary>
    public event EventHandler<(QsoRecord Qso, bool Logged)>? ContactReceived;

    /// <summary>Something went wrong (bad packet, socket error) — surfaced, never thrown (P6).</summary>
    public event EventHandler<string>? Problem;

    /// <summary>Start listening on 127.0.0.1:<paramref name="port"/>. Throws <see cref="SocketException"/>
    /// if another program already has the port (the caller explains that in plain language).</summary>
    public void Start(int port = DefaultPort)
    {
        if (_udp != null) return;
        var udp = new UdpClient(AddressFamily.InterNetwork);
        udp.Client.Bind(new IPEndPoint(IPAddress.Loopback, port));
        _udp = udp;
        Port = ((IPEndPoint)udp.Client.LocalEndPoint!).Port;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _loop = Task.Run(() => ReceiveLoopAsync(udp, token), CancellationToken.None);
    }

    public async Task StopAsync()
    {
        if (_udp == null) return;
        await _cts!.CancelAsync();
        _udp.Dispose();
        try { if (_loop != null) await _loop; } catch (OperationCanceledException) { }
        _cts.Dispose();
        _udp = null;
        _cts = null;
        _loop = null;
    }

    private async Task ReceiveLoopAsync(UdpClient udp, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            UdpReceiveResult packet;
            try
            {
                packet = await udp.ReceiveAsync(ct);
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (SocketException ex)
            {
                Problem?.Invoke(this, $"WSJT-X link error: {ex.Message}");
                continue;
            }
            Handle(packet.Buffer);
        }
    }

    internal void Handle(byte[] datagram)
    {
        try
        {
            if (!TryParseLoggedAdif(datagram, out string? adif) || adif == null) return; // other message types
            var read = Adif.Read(adif);
            foreach (var p in read.Problems) Problem?.Invoke(this, $"WSJT-X sent a contact that could not be read: {p}");
            foreach (var q in read.Records)
            {
                var stored = _logger.LogUnlessDuplicate(q with { Source = QsoSource.Wsjtx });
                ContactReceived?.Invoke(this, (stored ?? q, stored != null));
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
        {
            Problem?.Invoke(this, $"A contact from WSJT-X could not be saved: {ex.Message}");
        }
    }

    /// <summary>True for a well-formed type-12 packet; <paramref name="adif"/> gets its ADIF text.
    /// False (and no exception) for anything else, including other message types.</summary>
    public static bool TryParseLoggedAdif(ReadOnlySpan<byte> d, out string? adif)
    {
        adif = null;
        if (d.Length < 12) return false;
        if (BinaryPrimitives.ReadUInt32BigEndian(d) != Magic) return false;
        uint type = BinaryPrimitives.ReadUInt32BigEndian(d[8..]);
        if (type != LoggedAdifType) return false;
        int pos = 12;
        if (!TryReadUtf8(d, ref pos, out _)) return false;          // Id
        if (!TryReadUtf8(d, ref pos, out adif)) return false;       // ADIF text
        return adif != null;
    }

    private static bool TryReadUtf8(ReadOnlySpan<byte> d, ref int pos, out string? value)
    {
        value = null;
        if (pos + 4 > d.Length) return false;
        uint len = BinaryPrimitives.ReadUInt32BigEndian(d[pos..]);
        pos += 4;
        if (len == 0xFFFFFFFF) return true; // null
        if (len > d.Length - pos) return false;
        value = Encoding.UTF8.GetString(d.Slice(pos, (int)len));
        pos += (int)len;
        return true;
    }

    /// <summary>Build a type-12 packet (tests and the demo).</summary>
    public static byte[] BuildLoggedAdif(string id, string adif, uint schema = 3)
    {
        byte[] idBytes = Encoding.UTF8.GetBytes(id), adifBytes = Encoding.UTF8.GetBytes(adif);
        var buf = new byte[12 + 4 + idBytes.Length + 4 + adifBytes.Length];
        var s = buf.AsSpan();
        BinaryPrimitives.WriteUInt32BigEndian(s, Magic);
        BinaryPrimitives.WriteUInt32BigEndian(s[4..], schema);
        BinaryPrimitives.WriteUInt32BigEndian(s[8..], LoggedAdifType);
        BinaryPrimitives.WriteUInt32BigEndian(s[12..], (uint)idBytes.Length);
        idBytes.CopyTo(s[16..]);
        int p = 16 + idBytes.Length;
        BinaryPrimitives.WriteUInt32BigEndian(s[p..], (uint)adifBytes.Length);
        adifBytes.CopyTo(s[(p + 4)..]);
        return buf;
    }

    public async ValueTask DisposeAsync() => await StopAsync();
}
