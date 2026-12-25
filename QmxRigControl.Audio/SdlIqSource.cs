using System.Diagnostics;
using QmxRigControl.Dsp;
using SDL;
using static SDL.SDL3;

namespace QmxRigControl.Audio;

/// <summary>
/// I/Q from a sound-card input through SDL3: asks for 48 kHz stereo float (SDL converts whatever the
/// device really sends) and hands blocks to <see cref="Samples"/> on its own thread. If no audio arrives
/// for <see cref="SilenceTimeout"/> (cable pulled, radio off) it raises <see cref="Failed"/> once and stops.
/// </summary>
public sealed unsafe class SdlIqSource : IIqSource
{
    public const int Rate = 48_000;
    private const int FramesPerRead = 1024;

    private readonly AudioInputDevice _device;
    private SDL_AudioStream* _stream;
    private Thread? _thread;
    private volatile bool _running;

    public SdlIqSource(AudioInputDevice device) => _device = device;

    public string Name => _device.Name;
    public int SampleRate => Rate;
    public TimeSpan SilenceTimeout { get; init; } = TimeSpan.FromSeconds(2);
    public event Action<float[]>? Samples;
    public event Action<Exception>? Failed;

    /// <exception cref="AudioException">The input could not be opened.</exception>
    public void Start()
    {
        if (_running) return;
        SdlAudio.EnsureStarted();
        var spec = new SDL_AudioSpec { format = SDL_AudioFormat.SDL_AUDIO_F32LE, channels = 2, freq = Rate };
        _stream = SDL_OpenAudioDeviceStream((SDL_AudioDeviceID)_device.Id, &spec, null, IntPtr.Zero);
        if (_stream == null) throw new AudioException($"Could not open \"{_device.Name}\": {SDL_GetError()}");
        if (!SDL_ResumeAudioStreamDevice(_stream))
        {
            string why = SDL_GetError() ?? "unknown";
            Close();
            throw new AudioException($"Could not start \"{_device.Name}\": {why}");
        }
        _running = true;
        _thread = new Thread(Run) { IsBackground = true, Name = "I/Q capture" };
        _thread.Start();
    }

    public void Stop()
    {
        _running = false;
        if (_thread != null && _thread != Thread.CurrentThread) _thread.Join(TimeSpan.FromSeconds(1));
        _thread = null;
        Close();
    }

    public void Dispose() => Stop();

    private void Close()
    {
        if (_stream != null)
        {
            SDL_DestroyAudioStream(_stream);
            _stream = null;
        }
    }

    private void Run()
    {
        var quiet = Stopwatch.StartNew();
        var buffer = new float[FramesPerRead * 2];
        while (_running)
        {
            int got;
            fixed (float* p = buffer) got = SDL_GetAudioStreamData(_stream, (IntPtr)p, buffer.Length * sizeof(float));
            if (got < 0)
            {
                Fail(new AudioException($"Audio from \"{_device.Name}\" stopped: {SDL_GetError()}"));
                return;
            }
            if (got == 0)
            {
                if (quiet.Elapsed > SilenceTimeout)
                {
                    Fail(new AudioException($"No audio from \"{_device.Name}\" for {SilenceTimeout.TotalSeconds:0} seconds. Is the USB cable in and the radio on?"));
                    return;
                }
                Thread.Sleep(5);
                continue;
            }
            quiet.Restart();
            int floats = got / sizeof(float) & ~1;
            var block = new float[floats];
            Array.Copy(buffer, block, floats);
            Samples?.Invoke(block);
        }
    }

    private void Fail(Exception ex)
    {
        _running = false;
        Failed?.Invoke(ex);
    }
}
