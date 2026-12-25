using System.Diagnostics;

namespace QmxRigControl.Dsp;

/// <summary>
/// Somewhere I/Q samples come from: the radio's USB sound card, or the simulator in demo mode.
/// <see cref="Samples"/> is raised on a background thread with interleaved stereo floats (−1…1); the
/// array is the receiver's to keep. <see cref="Failed"/> is raised (once) if capture stops by itself,
/// for example when the USB cable is pulled (P17: say what stopped, never crash).
/// </summary>
public interface IIqSource : IDisposable
{
    string Name { get; }
    int SampleRate { get; }
    event Action<float[]>? Samples;
    event Action<Exception>? Failed;
    void Start();
    void Stop();
}

/// <summary>
/// The simulator delivered in real time, in blocks of about 21 ms, so demo mode looks and costs like a
/// real radio. <see cref="Simulator"/>'s CenterHz follows the dial (set it from the UI thread; a torn
/// read only shifts one block).
/// </summary>
public sealed class PacedSimulatedIqSource : IIqSource
{
    private const int FramesPerBlock = 1024;
    private Thread? _thread;
    private volatile bool _running;

    public PacedSimulatedIqSource(SimulatedIqSource simulator) => Simulator = simulator;

    public SimulatedIqSource Simulator { get; }
    public string Name => "Demo I/Q (simulated)";
    public int SampleRate => Simulator.SampleRate;
    public event Action<float[]>? Samples;
#pragma warning disable CS0067 // The simulator never fails; the event is part of the interface.
    public event Action<Exception>? Failed;
#pragma warning restore CS0067

    public void Start()
    {
        if (_running) return;
        _running = true;
        _thread = new Thread(Run) { IsBackground = true, Name = "Simulated I/Q" };
        _thread.Start();
    }

    public void Stop()
    {
        _running = false;
        if (_thread != null && _thread != Thread.CurrentThread) _thread.Join(TimeSpan.FromSeconds(1));
        _thread = null;
    }

    public void Dispose() => Stop();

    private void Run()
    {
        var clock = Stopwatch.StartNew();
        long framesSent = 0;
        while (_running)
        {
            var block = new float[FramesPerBlock * 2];
            Simulator.Read(block);
            Samples?.Invoke(block);
            framesSent += FramesPerBlock;
            double dueMs = framesSent * 1000.0 / SampleRate;
            int wait = (int)(dueMs - clock.Elapsed.TotalMilliseconds);
            if (wait > 0) Thread.Sleep(wait);
        }
    }
}
