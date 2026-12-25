namespace QmxRigControl.Dsp;

/// <summary>
/// Turns a stream of I/Q samples into spectrum lines for the waterfall. Each line covers the whole
/// I/Q bandwidth (the sample rate, e.g. 48 kHz), lowest frequency first: bin 0 is centre − rate/2, the
/// middle bin is the centre (the radio's I/Q centre frequency). Values are dB relative to full scale.
///
/// Feed it interleaved stereo samples (left, right, left, right, …). Which channel is I and which is Q
/// on a real QMX/QDX is UNVERIFIED (CLAUDE.md), so <see cref="SwapIq"/> exists: swapping I and Q mirrors
/// the spectrum. Not thread-safe; use from one audio thread.
/// </summary>
public sealed class IqSpectrum
{
    private readonly Fft _fft;
    private readonly double[] _window;
    private readonly double[] _re, _im;
    private readonly double[] _iBuf, _qBuf;
    private readonly float[] _average;
    private readonly double _windowPowerGain;
    private int _filled;
    private int _linesSinceAverageStart;

    /// <param name="fftSize">Power of two. 2048 at 48 kHz gives 23.4 Hz per bin.</param>
    /// <param name="hop">New samples between lines (≤ fftSize). fftSize/2 = 50 % overlap.</param>
    public IqSpectrum(int fftSize = 2048, int? hop = null)
    {
        _fft = new Fft(fftSize);
        Hop = hop ?? fftSize / 2;
        if (Hop < 1 || Hop > fftSize) throw new ArgumentOutOfRangeException(nameof(hop));
        _window = Windows.BlackmanHarris(fftSize);
        _windowPowerGain = _window.Sum() is var s ? s * s : 1;
        _re = new double[fftSize];
        _im = new double[fftSize];
        _iBuf = new double[fftSize];
        _qBuf = new double[fftSize];
        _average = new float[fftSize];
    }

    public int Size => _fft.Size;
    public int Hop { get; }

    /// <summary>Mirror the spectrum (I and Q the other way round).</summary>
    public bool SwapIq { get; set; }

    /// <summary>Average this many FFTs into each line (1 = none). Smooths the noise.</summary>
    public int Averaging { get; set; } = 1;

    /// <summary>Raised with each finished line (a new array each time; Size values, dBFS).</summary>
    public event Action<float[]>? LineReady;

    /// <summary>Add interleaved stereo samples (−1…1).</summary>
    public void AddInterleaved(ReadOnlySpan<float> stereo)
    {
        for (int i = 0; i + 1 < stereo.Length; i += 2)
        {
            float a = stereo[i], b = stereo[i + 1];
            _iBuf[_filled] = SwapIq ? b : a;
            _qBuf[_filled] = SwapIq ? a : b;
            if (++_filled == Size)
            {
                Transform();
                // Keep the overlap: shift the last (Size − Hop) samples to the front.
                int keep = Size - Hop;
                Array.Copy(_iBuf, Hop, _iBuf, 0, keep);
                Array.Copy(_qBuf, Hop, _qBuf, 0, keep);
                _filled = keep;
            }
        }
    }

    private void Transform()
    {
        int n = Size;
        for (int k = 0; k < n; k++)
        {
            _re[k] = _iBuf[k] * _window[k];
            _im[k] = _qBuf[k] * _window[k];
        }
        _fft.Forward(_re, _im);

        // FFT shift: output bin 0 = most negative frequency.
        int half = n / 2;
        int avg = Math.Max(1, Averaging);
        bool first = _linesSinceAverageStart == 0;
        for (int k = 0; k < n; k++)
        {
            int src = (k + half) % n;
            double power = (_re[src] * _re[src] + _im[src] * _im[src]) / _windowPowerGain;
            float db = (float)(10 * Math.Log10(power + 1e-20));
            _average[k] = first ? db : _average[k] + db;
        }
        if (++_linesSinceAverageStart >= avg)
        {
            var line = new float[n];
            for (int k = 0; k < n; k++) line[k] = _average[k] / _linesSinceAverageStart;
            _linesSinceAverageStart = 0;
            LineReady?.Invoke(line);
        }
    }
}

public static class Windows
{
    /// <summary>4-term Blackman–Harris window (Harris 1978, "On the use of windows for harmonic analysis
    /// with the discrete Fourier transform", Proc. IEEE 66(1)): −92 dB side lobes.</summary>
    public static double[] BlackmanHarris(int n)
    {
        const double a0 = 0.35875, a1 = 0.48829, a2 = 0.14128, a3 = 0.01168;
        var w = new double[n];
        for (int i = 0; i < n; i++)
        {
            double x = 2 * Math.PI * i / (n - 1);
            w[i] = a0 - a1 * Math.Cos(x) + a2 * Math.Cos(2 * x) - a3 * Math.Cos(3 * x);
        }
        return w;
    }
}
