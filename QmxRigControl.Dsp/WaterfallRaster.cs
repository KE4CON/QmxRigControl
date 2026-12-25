namespace QmxRigControl.Dsp;

/// <summary>
/// The waterfall picture as plain pixels (0xAARRGGBB, newest line at the top), kept up to date from a
/// <see cref="WaterfallHistory"/>. New lines scroll the picture down by one row each; a retune or a
/// change of colours redraws it, shifting each old line by how far the radio has moved since it was
/// captured, so signals stay where they really are. Platform-free so it can be tested; the view copies
/// <see cref="Pixels"/> into its bitmap.
/// </summary>
public sealed class WaterfallRaster
{
    private long _drawnVersion = -1;
    private long _drawnCenterHz;
    private object? _drawnPalette;
    private double _drawnFloor, _drawnRange;

    public WaterfallRaster(int width, int height)
    {
        if (width < 1 || height < 1) throw new ArgumentOutOfRangeException(nameof(width));
        Width = width;
        Height = height;
        Pixels = new uint[width * height];
        Array.Fill(Pixels, 0xFF000000);
    }

    public int Width { get; }
    public int Height { get; }
    public uint[] Pixels { get; }

    /// <summary>Bring the picture up to date. Returns true if any pixel changed.</summary>
    /// <param name="centerHz">The I/Q centre now (the picture is drawn relative to this).</param>
    /// <param name="hzPerBin">Width of one spectrum bin, Hz.</param>
    public bool Update(WaterfallHistory history, long centerHz, double hzPerBin, WaterfallPalette palette)
    {
        bool restyled = !ReferenceEquals(palette, _drawnPalette) || palette.FloorDb != _drawnFloor || palette.RangeDb != _drawnRange;
        long added = history.Version - _drawnVersion;
        if (added == 0 && !restyled && centerHz == _drawnCenterHz) return false;

        bool incremental = !restyled && centerHz == _drawnCenterHz && _drawnVersion >= 0
                           && added > 0 && added <= Math.Min(Height, history.Count);
        if (incremental)
        {
            int n = (int)added;
            Array.Copy(Pixels, 0, Pixels, n * Width, (Height - n) * Width);
            for (int age = 0; age < n; age++) DrawRow(age, history[age], centerHz, hzPerBin, palette);
        }
        else
        {
            int rows = Math.Min(Height, history.Count);
            for (int age = 0; age < rows; age++) DrawRow(age, history[age], centerHz, hzPerBin, palette);
            Array.Fill(Pixels, 0xFF000000, rows * Width, (Height - rows) * Width);
        }
        _drawnVersion = history.Version;
        _drawnCenterHz = centerHz;
        _drawnPalette = palette;
        _drawnFloor = palette.FloorDb;
        _drawnRange = palette.RangeDb;
        return true;
    }

    private void DrawRow(int row, WaterfallHistory.Line line, long centerHz, double hzPerBin, WaterfallPalette palette)
    {
        var db = line.Db;
        int bins = db.Length;
        // A line captured at a higher centre sits further right now.
        double shiftBins = (line.CenterHz - centerHz) / hzPerBin;
        int offset = row * Width;
        double binsPerPixel = (double)bins / Width;
        for (int x = 0; x < Width; x++)
        {
            // Peak of the bins under this pixel, so narrow CW signals don't vanish when shrunk.
            double from = x * binsPerPixel - shiftBins;
            int b0 = (int)Math.Floor(from);
            int b1 = Math.Max(b0 + 1, (int)Math.Floor(from + binsPerPixel));
            if (b1 <= 0 || b0 >= bins) { Pixels[offset + x] = 0xFF000000; continue; }
            float peak = float.MinValue;
            for (int b = Math.Max(0, b0); b < Math.Min(bins, b1); b++) if (db[b] > peak) peak = db[b];
            Pixels[offset + x] = palette.ColorFor(peak);
        }
    }
}
