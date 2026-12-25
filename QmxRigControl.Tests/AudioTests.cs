using System.Runtime.InteropServices;
using QmxRigControl.Audio;
using QmxRigControl.Dsp;

namespace QmxRigControl.Tests;

/// <summary>
/// Real SDL3 capture, end to end, without a sound card: SDL's "disk" driver plays a file in as if it were
/// a microphone. Proves the package loads its native library on this system (CI runs Windows, macOS and
/// Linux) and that I/Q gets from SDL to the spectrum with the right sign.
/// </summary>
[Collection("SerialIo")]
public sealed class AudioTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"qmx-iq-{Guid.NewGuid():N}.raw");

    public void Dispose()
    {
        SdlAudio.Shutdown();
        File.Delete(_file);
    }

    [Fact]
    public void GuessesTheRadioByName()
    {
        var list = new List<AudioInputDevice> { new(1, "Built-in Microphone"), new(2, "QRP Labs USB Audio"), new(3, "QMX Transceiver Analog Stereo") };
        Assert.Equal(3u, SdlAudio.GuessRadio(list)!.Id);
        Assert.Equal(2u, SdlAudio.GuessRadio(list.Take(2).ToList())!.Id);
        Assert.Null(SdlAudio.GuessRadio(list.Take(1).ToList()));
    }

    [Fact]
    public async Task CapturesIqThroughSdl()
    {
        // 0.5 s of a +3 kHz complex tone, 48 kHz stereo float — what the radio's I/Q mode sends.
        var raw = new float[24_000 * 2];
        for (int n = 0; n < raw.Length / 2; n++)
        {
            double p = 2 * Math.PI * 3_000 * n / 48_000;
            raw[2 * n] = (float)(0.5 * Math.Cos(p));
            raw[2 * n + 1] = (float)(0.5 * Math.Sin(p));
        }
        File.WriteAllBytes(_file, MemoryMarshal.AsBytes(raw.AsSpan()).ToArray());

        SdlAudio.Shutdown();
        SdlAudio.EnsureStarted("disk", new Dictionary<string, string> { ["SDL_AUDIO_DISK_INPUT_FILE"] = _file });
        Assert.Equal("disk", SdlAudio.Driver);
        var inputs = SdlAudio.RecordingDevices();
        Assert.NotEmpty(inputs);

        var spectrum = new IqSpectrum(2048);
        float[]? line = null;
        spectrum.LineReady += l => Volatile.Write(ref line, l);
        using var source = new SdlIqSource(inputs[0]);
        source.Samples += block => spectrum.AddInterleaved(block);
        source.Start();
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (Volatile.Read(ref line) == null && DateTime.UtcNow < deadline) await Task.Delay(20);
        source.Stop();

        Assert.NotNull(line);
        int peak = Array.IndexOf(line!, line!.Max());
        var axis = new SpectrumAxis(0, 48_000, 2048);
        Assert.InRange(axis.BinToHz(peak), 3_000 - axis.HzPerBin, 3_000 + axis.HzPerBin);
    }
}
