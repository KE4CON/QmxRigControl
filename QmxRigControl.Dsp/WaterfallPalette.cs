namespace QmxRigControl.Dsp;

/// <summary>
/// dB → colour for the waterfall. <see cref="FloorDb"/> maps to the darkest colour ("black level") and
/// <see cref="FloorDb"/> + <see cref="RangeDb"/> to the brightest ("contrast" = smaller range).
/// Colours are BGRA32 packed in a uint (0xAARRGGBB), ready for a bitmap.
/// </summary>
public sealed class WaterfallPalette
{
    private readonly uint[] _lut;

    public WaterfallPalette(IReadOnlyList<uint> stops, int size = 256)
    {
        if (stops.Count < 2) throw new ArgumentException("At least two colour stops.", nameof(stops));
        _lut = new uint[size];
        for (int i = 0; i < size; i++)
        {
            double t = (double)i / (size - 1) * (stops.Count - 1);
            int a = Math.Min((int)t, stops.Count - 2);
            _lut[i] = Lerp(stops[a], stops[a + 1], t - a);
        }
    }

    public double FloorDb { get; set; } = -120;
    public double RangeDb { get; set; } = 60;

    public uint ColorFor(float db)
    {
        double t = (db - FloorDb) / RangeDb;
        int i = (int)(Math.Clamp(t, 0, 1) * (_lut.Length - 1));
        return _lut[i];
    }

    /// <summary>Black → blue → cyan → yellow → red → white: the usual SDR look.</summary>
    public static WaterfallPalette Classic() =>
        new([0xFF000000, 0xFF00007F, 0xFF0060FF, 0xFF00E0E0, 0xFFFFFF00, 0xFFFF3000, 0xFFFFFFFF]);

    /// <summary>Black → amber → white, matching the app's amber theme.</summary>
    public static WaterfallPalette Amber() =>
        new([0xFF0A0804, 0xFF3A2A08, 0xFFB07A10, 0xFFF5B324, 0xFFFFF4D0]);

    /// <summary>Plain greyscale.</summary>
    public static WaterfallPalette Grey() => new([0xFF000000, 0xFFFFFFFF]);

    private static uint Lerp(uint c0, uint c1, double t)
    {
        static byte Ch(uint c, int shift) => (byte)(c >> shift);
        byte Mix(int shift) => (byte)Math.Round(Ch(c0, shift) + (Ch(c1, shift) - Ch(c0, shift)) * t);
        return (uint)(Mix(24) << 24 | Mix(16) << 16 | Mix(8) << 8 | Mix(0));
    }

    /// <summary>A starting floor: a low percentile of the line (the noise), minus a little.</summary>
    public static double EstimateNoiseFloor(ReadOnlySpan<float> line, double percentile = 0.2)
    {
        if (line.IsEmpty) return -120;
        var copy = line.ToArray();
        Array.Sort(copy);
        return copy[(int)Math.Clamp(percentile * (copy.Length - 1), 0, copy.Length - 1)];
    }
}
