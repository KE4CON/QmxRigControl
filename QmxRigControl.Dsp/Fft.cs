namespace QmxRigControl.Dsp;

/// <summary>
/// In-place iterative radix-2 complex FFT (Cooley–Tukey, decimation in time). Written for this project;
/// textbook algorithm (e.g. Cormen et al., "Introduction to Algorithms", ch. 30). Size must be a power of two.
/// Twiddle factors and the bit-reversal table are computed once per size.
/// </summary>
public sealed class Fft
{
    private readonly int _n;
    private readonly int[] _reverse;
    private readonly double[] _cos;
    private readonly double[] _sin;

    public Fft(int size)
    {
        if (size < 2 || (size & (size - 1)) != 0)
            throw new ArgumentOutOfRangeException(nameof(size), "FFT size must be a power of two, at least 2.");
        _n = size;
        int bits = System.Numerics.BitOperations.Log2((uint)size);
        _reverse = new int[size];
        for (int i = 0; i < size; i++)
        {
            int r = 0;
            for (int b = 0; b < bits; b++) r |= ((i >> b) & 1) << (bits - 1 - b);
            _reverse[i] = r;
        }
        _cos = new double[size / 2];
        _sin = new double[size / 2];
        for (int k = 0; k < size / 2; k++)
        {
            double a = -2 * Math.PI * k / size;
            _cos[k] = Math.Cos(a);
            _sin[k] = Math.Sin(a);
        }
    }

    public int Size => _n;

    /// <summary>Forward transform of (re, im), in place.</summary>
    public void Forward(Span<double> re, Span<double> im)
    {
        if (re.Length != _n || im.Length != _n) throw new ArgumentException($"Both arrays must have {_n} elements.");
        for (int i = 0; i < _n; i++)
        {
            int j = _reverse[i];
            if (j > i)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }
        for (int len = 2; len <= _n; len <<= 1)
        {
            int half = len >> 1, step = _n / len;
            for (int start = 0; start < _n; start += len)
            {
                for (int k = 0; k < half; k++)
                {
                    double wr = _cos[k * step], wi = _sin[k * step];
                    int a = start + k, b = a + half;
                    double tr = re[b] * wr - im[b] * wi;
                    double ti = re[b] * wi + im[b] * wr;
                    re[b] = re[a] - tr;
                    im[b] = im[a] - ti;
                    re[a] += tr;
                    im[a] += ti;
                }
            }
        }
    }
}
