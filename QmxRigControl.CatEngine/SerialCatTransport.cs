using System.IO.Ports;

namespace QmxRigControl.CatEngine;

/// <summary>
/// <see cref="ICatTransport"/> over the radio's USB virtual COM port.
/// The QMX/QMX+/QDX CAT port is a USB CDC virtual serial port, so the baud rate does not matter
/// (QDX operating manual 1.08, CAT section). 38400 8-N-1 is used because some USB stacks reject
/// "no rate"; any value works.
/// </summary>
public sealed class SerialCatTransport : ICatTransport
{
    /// <summary>Any value works on a USB CDC port (see the class summary).</summary>
    public const int DefaultBaudRate = 38400;

    private const int ReadTimeoutMs = 500;
    private const int WriteTimeoutMs = 500;
    private const int ReadBufferSize = 256;

    private readonly string _portName;
    private readonly int _baudRate;
    private SerialPort? _port;
    private CancellationTokenSource? _readCts;
    private Task? _readTask;

    // SerialPort.Write is not safe for concurrent writers: the poll loop and UI commands both write.
    private readonly SemaphoreSlim _writeGate = new(1, 1);

    public SerialCatTransport(string portName, int baudRate = DefaultBaudRate)
    {
        _portName = portName;
        _baudRate = baudRate;
    }

    public bool IsOpen => _port?.IsOpen ?? false;

    public event EventHandler<byte[]>? DataReceived;

    /// <summary>The serial ports the operating system reports, sorted.</summary>
    public static IReadOnlyList<string> AvailablePorts()
    {
        var names = SerialPort.GetPortNames();
        Array.Sort(names, StringComparer.Ordinal);
        return names;
    }

    public Task OpenAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _port = new SerialPort(_portName, _baudRate)
        {
            DataBits = 8,
            Parity = Parity.None,
            StopBits = StopBits.One,
            Handshake = Handshake.None,
            // The QMX keys on DTR/RTS only if its PTT/keying port options say so; leave both low so
            // opening the port can never key the transmitter (P8).
            DtrEnable = false,
            RtsEnable = false,
            ReadTimeout = ReadTimeoutMs,
            WriteTimeout = WriteTimeoutMs,
        };
        _port.Open();

        _readCts = new CancellationTokenSource();
        _readTask = Task.Run(() => ReadLoopAsync(_readCts.Token), CancellationToken.None);
        return Task.CompletedTask;
    }

    public async Task CloseAsync()
    {
        if (_readCts != null)
        {
            await _readCts.CancelAsync();
            if (_readTask != null)
            {
                try { await _readTask; } catch (OperationCanceledException) { }
            }
        }

        if (_port is { IsOpen: true })
            _port.Close();
        _port?.Dispose();
        _port = null;
        _readCts?.Dispose();
        _readCts = null;
    }

    public async Task WriteAsync(byte[] data, CancellationToken ct = default)
    {
        if (_port is not { IsOpen: true })
            throw new InvalidOperationException("Transport is not open.");

        await _writeGate.WaitAsync(ct);
        try
        {
            await _port.BaseStream.WriteAsync(data, ct);
            await _port.BaseStream.FlushAsync(ct);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private async Task ReadLoopAsync(CancellationToken ct)
    {
        var buffer = new byte[ReadBufferSize];
        while (!ct.IsCancellationRequested && _port is { IsOpen: true })
        {
            try
            {
                int read = _port.Read(buffer, 0, buffer.Length);
                if (read > 0)
                    DataReceived?.Invoke(this, buffer[..read]);
            }
            catch (TimeoutException)
            {
                // No data within ReadTimeout — expected; loop again.
            }
            catch (InvalidOperationException)
            {
                break; // Port closed underneath us.
            }
            catch (IOException)
            {
                break; // Device unplugged.
            }

            try { await Task.Delay(5, ct); } catch (OperationCanceledException) { break; }
        }
    }

    public async ValueTask DisposeAsync() => await CloseAsync();
}
