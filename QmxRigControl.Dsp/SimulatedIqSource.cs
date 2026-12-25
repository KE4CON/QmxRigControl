namespace QmxRigControl.Dsp;

/// <summary>
/// A pretend I/Q signal for demo mode and tests: noise plus a few carriers at fixed RF frequencies, some
/// keyed like CW. Tuning the (pretend) radio moves the centre, so signals move across the waterfall just
/// as on a real radio. Produces interleaved stereo floats (I left, Q right).
/// </summary>
public sealed class SimulatedIqSource
{
    public sealed record Carrier(long FrequencyHz, double AmplitudeDb, bool KeyedCw = false, double Wpm = 18);

    private readonly Random _random;
    private readonly List<Carrier> _carriers = new();
    private long _sampleIndex;
    private readonly Dictionary<Carrier, double> _envelope = new();

    public SimulatedIqSource(int sampleRate = 48_000, int seed = 7)
    {
        SampleRate = sampleRate;
        _random = new Random(seed);
    }

    public int SampleRate { get; }

    /// <summary>RF frequency at the centre of the I/Q band (follow the radio's dial with this).</summary>
    public long CenterHz { get; set; }

    public double NoiseDb { get; set; } = -100;

    public IReadOnlyList<Carrier> Carriers => _carriers;

    public void Add(Carrier c) => _carriers.Add(c);

    /// <summary>A believable 40 m and 20 m CW/FT8 scene around the demo radio's frequencies.</summary>
    public static SimulatedIqSource DemoScene()
    {
        var s = new SimulatedIqSource();
        long[] cw40 = [7_021_300, 7_025_800, 7_028_400, 7_030_000, 7_031_700, 7_036_200, 7_040_900];
        for (int i = 0; i < cw40.Length; i++) s.Add(new Carrier(cw40[i], -40 - i * 4, KeyedCw: i % 2 == 0, Wpm: 14 + i * 3));
        for (int i = 0; i < 12; i++) s.Add(new Carrier(7_074_300 + i * 210, -55 - (i % 4) * 5));
        long[] cw20 = [14_052_000, 14_058_500, 14_060_000, 14_062_200];
        for (int i = 0; i < cw20.Length; i++) s.Add(new Carrier(cw20[i], -42 - i * 5, KeyedCw: i != 2));
        for (int i = 0; i < 10; i++) s.Add(new Carrier(14_074_400 + i * 230, -58 - (i % 3) * 6));
        return s;
    }

    /// <summary>Fill <paramref name="stereo"/> (even length) with the next samples.</summary>
    public void Read(Span<float> stereo)
    {
        double noise = Math.Pow(10, NoiseDb / 20);
        int frames = stereo.Length / 2;
        // Keying is shaped (about 4 ms rise and fall, like a real transmitter) so the simulator
        // doesn't splatter clicks across the whole band.
        double attack = 1 - Math.Exp(-1.0 / (0.004 * SampleRate / 3));
        var active = new List<(double Omega, double Amp, Carrier C)>();
        foreach (var c in _carriers)
        {
            double offset = c.FrequencyHz - CenterHz;
            if (Math.Abs(offset) >= SampleRate / 2.0) continue;
            active.Add((2 * Math.PI * offset / SampleRate, Math.Pow(10, c.AmplitudeDb / 20), c));
        }
        for (int f = 0; f < frames; f++)
        {
            long n = _sampleIndex + f;
            double i = Gaussian() * noise, q = Gaussian() * noise;
            foreach (var (omega, amp, c) in active)
            {
                double a = amp;
                if (c.KeyedCw)
                {
                    double env = _envelope.GetValueOrDefault(c);
                    env += ((KeyDown(n, c) ? 1.0 : 0.0) - env) * attack;
                    _envelope[c] = env;
                    if (env < 1e-4) continue;
                    a *= env;
                }
                double phase = omega * n;
                i += a * Math.Cos(phase);
                q += a * Math.Sin(phase);
            }
            stereo[2 * f] = (float)i;
            stereo[2 * f + 1] = (float)q;
        }
        _sampleIndex += frames;
    }

    // A dot is 1.2/WPM seconds (PARIS). The key follows a fixed pseudo-random dit/dah pattern per carrier.
    private bool KeyDown(long n, Carrier c)
    {
        long unit = (long)(SampleRate * 1.2 / c.Wpm);
        long u = n / unit + c.FrequencyHz % 97;
        return ((u * 2654435761L) >> 7 & 3) != 0 && (u % 11) != 0;
    }

    private double Gaussian()
    {
        double u1 = 1.0 - _random.NextDouble(), u2 = _random.NextDouble();
        return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
    }
}
