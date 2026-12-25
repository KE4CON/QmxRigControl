namespace QmxRigControl.Dsp;

/// <summary>
/// Display touches applied to each spectrum line before it is drawn (Tab5 ideas, our own code):
/// <list type="bullet">
/// <item><b>Smoothing</b>: each line is blended with the one before (0 = off, 0.9 = very smooth).</item>
/// <item><b>Flatten</b>: learns the shape of the noise floor across the band (a sound card is rarely flat)
/// and takes it out, so weak signals at the edges show as well as in the middle.</item>
/// <item><b>Peak hold</b>: a separate trace of the highest level seen in each bin, falling slowly.</item>
/// </list>
/// Not thread-safe; use on the thread that receives lines. Call <see cref="Reset"/> after a retune.
/// </summary>
public sealed class SpectrumProcessor
{
    private float[]? _smoothed, _baseline, _peak;

    /// <summary>0…0.95: how much of the previous line to keep.</summary>
    public double Smoothing { get; set; }
    public bool Flatten { get; set; }
    public bool PeakHold { get; set; }

    /// <summary>dB the peak trace falls per line.</summary>
    public float PeakDecayDb { get; set; } = 0.3f;

    /// <summary>The peak-hold trace (null when off or before the first line).</summary>
    public float[]? Peak => PeakHold ? _peak : null;

    public void Reset()
    {
        _smoothed = null;
        _peak = null;
        // The baseline is the receiver's shape, not the band's, so it survives a retune.
    }

    public float[] Process(float[] line)
    {
        int n = line.Length;
        var output = (float[])line.Clone();

        if (Flatten)
        {
            if (_baseline == null || _baseline.Length != n) _baseline = (float[])line.Clone();
            // Falls quickly to the noise, rises slowly, so signals barely lift it.
            for (int i = 0; i < n; i++)
            {
                float d = line[i] - _baseline[i];
                _baseline[i] += d < 0 ? d * 0.3f : d * 0.005f;
            }
            // Smooth the baseline across frequency so a steady carrier isn't learned away.
            var wide = BoxBlur(_baseline, 32);
            float level = Median(wide);
            for (int i = 0; i < n; i++) output[i] = line[i] - wide[i] + level;
        }

        double keep = Math.Clamp(Smoothing, 0, 0.95);
        if (keep > 0)
        {
            if (_smoothed == null || _smoothed.Length != n) _smoothed = (float[])output.Clone();
            for (int i = 0; i < n; i++) _smoothed[i] = (float)(_smoothed[i] * keep + output[i] * (1 - keep));
            output = (float[])_smoothed.Clone();
        }
        else _smoothed = null;

        if (PeakHold)
        {
            if (_peak == null || _peak.Length != n) _peak = (float[])output.Clone();
            for (int i = 0; i < n; i++) _peak[i] = Math.Max(output[i], _peak[i] - PeakDecayDb);
        }
        else _peak = null;

        return output;
    }

    internal static float[] BoxBlur(float[] a, int radius)
    {
        int n = a.Length;
        var prefix = new double[n + 1];
        for (int i = 0; i < n; i++) prefix[i + 1] = prefix[i] + a[i];
        var r = new float[n];
        for (int i = 0; i < n; i++)
        {
            int lo = Math.Max(0, i - radius), hi = Math.Min(n, i + radius + 1);
            r[i] = (float)((prefix[hi] - prefix[lo]) / (hi - lo));
        }
        return r;
    }

    private static float Median(float[] a)
    {
        var c = (float[])a.Clone();
        Array.Sort(c);
        return c[c.Length / 2];
    }
}

/// <summary>Finding signals in a line, for "snap to the nearest CW signal".</summary>
public static class SignalFinder
{
    /// <summary>
    /// The strongest signal within <paramref name="searchHz"/> of <paramref name="hz"/> that stands at least
    /// <paramref name="minAboveNoiseDb"/> above the line's noise floor, to a fraction of a bin (parabolic
    /// fit through the peak and its neighbours). Null if nothing qualifies (then tune where clicked).
    /// </summary>
    public static double? NearestSignal(float[] line, SpectrumAxis axis, double hz, double searchHz = 300, double minAboveNoiseDb = 10)
    {
        if (line.Length < 3) return null;
        double noise = WaterfallPalette.EstimateNoiseFloor(line, 0.5);
        int lo = Math.Max(1, (int)Math.Floor(axis.HzToBin(hz - searchHz)));
        int hi = Math.Min(line.Length - 2, (int)Math.Ceiling(axis.HzToBin(hz + searchHz)));
        int best = -1;
        for (int b = lo; b <= hi; b++)
        {
            if (line[b] < noise + minAboveNoiseDb || line[b] < line[b - 1] || line[b] < line[b + 1]) continue;
            if (best < 0 || line[b] > line[best]) best = b;
        }
        if (best < 0) return null;
        double y0 = line[best - 1], y1 = line[best], y2 = line[best + 1];
        double denom = y0 - 2 * y1 + y2;
        double frac = Math.Abs(denom) < 1e-9 ? 0 : Math.Clamp(0.5 * (y0 - y2) / denom, -0.5, 0.5);
        return axis.BinToHz(best + frac);
    }
}
