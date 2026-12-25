namespace QmxRigControl.Dsp;

/// <summary>
/// Maps between spectrum bins, screen pixels and radio frequencies for one waterfall line.
/// <see cref="CenterHz"/> is the RF frequency at the middle of the I/Q band (bin Size/2); how that relates
/// to the radio's dial on a real QMX/QDX is UNVERIFIED, which is why it is a separate input.
/// </summary>
public readonly record struct SpectrumAxis(long CenterHz, int SampleRate, int Bins)
{
    public double HzPerBin => (double)SampleRate / Bins;
    public double LowHz => CenterHz - SampleRate / 2.0;
    public double HighHz => CenterHz + SampleRate / 2.0;

    public double BinToHz(double bin) => LowHz + bin * HzPerBin;
    public double HzToBin(double hz) => (hz - LowHz) / HzPerBin;

    /// <summary>Frequency under pixel <paramref name="x"/> of a view <paramref name="width"/> wide showing
    /// <paramref name="viewLowHz"/>…<paramref name="viewHighHz"/>.</summary>
    public static double PixelToHz(double x, double width, double viewLowHz, double viewHighHz) =>
        width <= 0 ? viewLowHz : viewLowHz + x / width * (viewHighHz - viewLowHz);

    public static double HzToPixel(double hz, double width, double viewLowHz, double viewHighHz) =>
        viewHighHz <= viewLowHz ? 0 : (hz - viewLowHz) / (viewHighHz - viewLowHz) * width;
}
