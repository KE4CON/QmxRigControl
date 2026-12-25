using QmxRigControl.Dsp;

namespace QmxRigControl.Tests;

public class DspTests
{
    [Fact]
    public void FftMatchesNaiveDft()
    {
        const int n = 64;
        var rnd = new Random(1);
        var re = new double[n];
        var im = new double[n];
        for (int i = 0; i < n; i++) { re[i] = rnd.NextDouble() - 0.5; im[i] = rnd.NextDouble() - 0.5; }
        var (er, ei) = NaiveDft(re, im);
        new Fft(n).Forward(re, im);
        for (int k = 0; k < n; k++)
        {
            Assert.Equal(er[k], re[k], 9);
            Assert.Equal(ei[k], im[k], 9);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(100)]
    public void FftRejectsSizesThatAreNotPowersOfTwo(int size) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new Fft(size));

    [Theory]
    [InlineData(1_500.0)]
    [InlineData(-7_250.0)]
    [InlineData(20_000.0)]
    public void ToneAppearsInTheRightBin(double offsetHz)
    {
        // A complex tone at +offset must land at centre + offset; a negative offset below centre.
        var spec = new IqSpectrum(2048);
        float[]? line = null;
        spec.LineReady += l => line = l;
        spec.AddInterleaved(Tone(offsetHz, 2048, amplitude: 0.5));
        Assert.NotNull(line);
        var axis = new SpectrumAxis(7_030_000, 48_000, 2048);
        int peak = ArgMax(line!);
        Assert.InRange(axis.BinToHz(peak) - 7_030_000, offsetHz - axis.HzPerBin, offsetHz + axis.HzPerBin);
    }

    [Fact]
    public void SwapIqMirrorsTheSpectrum()
    {
        var spec = new IqSpectrum(2048) { SwapIq = true };
        float[]? line = null;
        spec.LineReady += l => line = l;
        spec.AddInterleaved(Tone(3_000, 2048, 0.5));
        var axis = new SpectrumAxis(0, 48_000, 2048);
        Assert.InRange(axis.BinToHz(ArgMax(line!)), -3_000 - axis.HzPerBin, -3_000 + axis.HzPerBin);
    }

    [Fact]
    public void FullScaleToneReadsNearZeroDbfs()
    {
        var spec = new IqSpectrum(2048);
        float[]? line = null;
        spec.LineReady += l => line = l;
        // Exactly on a bin centre so there is no scalloping loss.
        double hzPerBin = 48_000.0 / 2048;
        spec.AddInterleaved(Tone(hzPerBin * 64, 2048, 1.0));
        Assert.InRange(line!.Max(), -0.5f, 0.5f);
    }

    [Fact]
    public void OverlapAndAveragingProduceTheExpectedNumberOfLines()
    {
        var spec = new IqSpectrum(1024, hop: 512) { Averaging = 2 };
        int lines = 0;
        spec.LineReady += _ => lines++;
        // 1024 + 512*k samples -> 1+k FFTs; 5 FFTs averaged in twos -> 2 lines.
        spec.AddInterleaved(Tone(1_000, 1024 + 512 * 4, 0.1));
        Assert.Equal(2, lines);
    }

    [Fact]
    public void AxisRoundTripsAndMapsPixels()
    {
        var axis = new SpectrumAxis(14_060_000, 48_000, 2048);
        Assert.Equal(14_036_000, axis.LowHz);
        Assert.Equal(14_084_000, axis.HighHz);
        Assert.Equal(14_060_000, axis.BinToHz(1024));
        Assert.Equal(1024, axis.HzToBin(14_060_000), 9);
        Assert.Equal(14_048_000, SpectrumAxis.PixelToHz(250, 1000, 14_036_000, 14_084_000));
        Assert.Equal(250, SpectrumAxis.HzToPixel(14_048_000, 1000, 14_036_000, 14_084_000), 9);
        Assert.Equal(0, SpectrumAxis.HzToPixel(1, 1000, 5, 5));
    }

    [Fact]
    public void PaletteClampsAndOrdersBrightness()
    {
        var p = WaterfallPalette.Grey();
        p.FloorDb = -100; p.RangeDb = 50;
        Assert.Equal(0xFF000000u, p.ColorFor(-200));
        Assert.Equal(0xFFFFFFFFu, p.ColorFor(0));
        uint mid = p.ColorFor(-75);
        Assert.InRange((int)(mid & 0xFF), 120, 135);
        Assert.Equal(-90, WaterfallPalette.EstimateNoiseFloor([-90, -90, -90, -90, -20], 0.2));
    }

    [Fact]
    public void SimulatedSourceShowsOnlyCarriersInsideTheBand()
    {
        var src = new SimulatedIqSource(seed: 3) { CenterHz = 7_030_000, NoiseDb = -110 };
        src.Add(new SimulatedIqSource.Carrier(7_035_000, -30));
        src.Add(new SimulatedIqSource.Carrier(7_100_000, -10)); // outside ±24 kHz: must not alias in
        var spec = new IqSpectrum(2048);
        float[]? line = null;
        spec.LineReady += l => line = l;
        var buf = new float[2048 * 2];
        src.Read(buf);
        spec.AddInterleaved(buf);
        var axis = new SpectrumAxis(src.CenterHz, src.SampleRate, 2048);
        int peak = ArgMax(line!);
        Assert.InRange(axis.BinToHz(peak), 7_035_000 - 30, 7_035_000 + 30);
        Assert.InRange(line![peak], -34f, -26f);
        Assert.True(WaterfallPalette.EstimateNoiseFloor(line, 0.5) < -90);
    }

    [Fact]
    public void DemoSceneHasSignalsNearTheDemoFrequencies()
    {
        var scene = SimulatedIqSource.DemoScene();
        Assert.Contains(scene.Carriers, c => Math.Abs(c.FrequencyHz - 7_030_000) < 24_000);
        Assert.Contains(scene.Carriers, c => Math.Abs(c.FrequencyHz - 7_074_000) < 24_000);
        Assert.Contains(scene.Carriers, c => Math.Abs(c.FrequencyHz - 14_060_000) < 24_000);
    }

    private static float[] Tone(double hz, int frames, double amplitude)
    {
        var s = new float[frames * 2];
        for (int n = 0; n < frames; n++)
        {
            double ph = 2 * Math.PI * hz * n / 48_000;
            s[2 * n] = (float)(amplitude * Math.Cos(ph));
            s[2 * n + 1] = (float)(amplitude * Math.Sin(ph));
        }
        return s;
    }

    private static int ArgMax(float[] a)
    {
        int best = 0;
        for (int i = 1; i < a.Length; i++) if (a[i] > a[best]) best = i;
        return best;
    }

    private static (double[] Re, double[] Im) NaiveDft(double[] re, double[] im)
    {
        int n = re.Length;
        var or = new double[n];
        var oi = new double[n];
        for (int k = 0; k < n; k++)
            for (int t = 0; t < n; t++)
            {
                double a = -2 * Math.PI * k * t / n;
                or[k] += re[t] * Math.Cos(a) - im[t] * Math.Sin(a);
                oi[k] += re[t] * Math.Sin(a) + im[t] * Math.Cos(a);
            }
        return (or, oi);
    }
}

public class WaterfallRasterTests
{
    private static float[] LineWithPeakAt(int bin, int bins = 16)
    {
        var l = Enumerable.Repeat(-120f, bins).ToArray();
        l[bin] = 0;
        return l;
    }

    private static WaterfallPalette Grey()
    {
        var p = WaterfallPalette.Grey();
        p.FloorDb = -120; p.RangeDb = 120;
        return p;
    }

    [Fact]
    public void HistoryKeepsNewestFirstAndWraps()
    {
        var h = new WaterfallHistory(3);
        for (int i = 0; i < 5; i++) h.Add([i], i);
        Assert.Equal(3, h.Count);
        Assert.Equal(4, h[0].CenterHz);
        Assert.Equal(2, h[2].CenterHz);
        Assert.Throws<ArgumentOutOfRangeException>(() => h[3]);
        h.Clear();
        Assert.Null(h.Newest);
    }

    [Fact]
    public void NewLinesScrollDownAndRetuneShiftsOldLines()
    {
        var h = new WaterfallHistory(10);
        var r = new WaterfallRaster(16, 4);
        var p = Grey();
        h.Add(LineWithPeakAt(5), 1_000);
        Assert.True(r.Update(h, 1_000 - 800, 1_000 + 800, 100, p));
        Assert.Equal(0xFFFFFFFFu, r.Pixels[5]);
        Assert.False(r.Update(h, 1_000 - 800, 1_000 + 800, 100, p));

        h.Add(LineWithPeakAt(9), 1_000);
        r.Update(h, 1_000 - 800, 1_000 + 800, 100, p);
        Assert.Equal(0xFFFFFFFFu, r.Pixels[9]);          // newest on top
        Assert.Equal(0xFFFFFFFFu, r.Pixels[16 + 5]);     // older one row down

        // Radio moves up 200 Hz (2 bins): the same signals now sit 2 pixels further left.
        r.Update(h, 1_200 - 800, 1_200 + 800, 100, p);
        Assert.Equal(0xFFFFFFFFu, r.Pixels[7]);
        Assert.Equal(0xFFFFFFFFu, r.Pixels[16 + 3]);
        Assert.Equal(0xFF000000u, r.Pixels[16 + 5]);
    }

    [Fact]
    public void ShrinkingKeepsNarrowPeaks()
    {
        var h = new WaterfallHistory(2);
        var r = new WaterfallRaster(4, 1);
        h.Add(LineWithPeakAt(13), 0); // 16 bins into 4 pixels: bin 13 is in pixel 3
        r.Update(h, -8, 8, 1, Grey());
        Assert.Equal(0xFFFFFFFFu, r.Pixels[3]);
        Assert.Equal(0xFF000000u, r.Pixels[2]);
    }

    [Fact]
    public void ZoomShowsPartOfTheLine()
    {
        var h = new WaterfallHistory(2);
        var r = new WaterfallRaster(8, 1);
        h.Add(LineWithPeakAt(10), 0); // 16 bins of 1 Hz: bin 10 covers +2…+3 Hz
        r.Update(h, 0, 4, 1, Grey()); // view 0…4 Hz, half a bin per pixel
        Assert.Equal(0xFFFFFFFFu, r.Pixels[4]);
        Assert.Equal(0xFFFFFFFFu, r.Pixels[5]);
        Assert.Equal(0xFF000000u, r.Pixels[3]);
        Assert.Equal(0xFF000000u, r.Pixels[6]);
    }

    [Fact]
    public void ChangingLevelsRedraws()
    {
        var h = new WaterfallHistory(2);
        var r = new WaterfallRaster(16, 1);
        var p = Grey();
        h.Add(Enumerable.Repeat(-60f, 16).ToArray(), 0);
        r.Update(h, -8, 8, 1, p);
        uint before = r.Pixels[0];
        p.FloorDb = -60;
        Assert.True(r.Update(h, -8, 8, 1, p));
        Assert.NotEqual(before, r.Pixels[0]);
        Assert.Equal(0xFF000000u, r.Pixels[0]);
    }
}

public class SpectrumProcessorTests
{
    [Fact]
    public void FlattenRemovesASlopedNoiseFloor()
    {
        var proc = new SpectrumProcessor { Flatten = true };
        float[] Sloped() => Enumerable.Range(0, 512).Select(i => -120f + i * 0.05f).ToArray(); // 25 dB tilt
        float[] last = [];
        for (int k = 0; k < 200; k++) last = proc.Process(Sloped());
        Assert.InRange(last[^40] - last[40], -2f, 2f);
    }

    [Fact]
    public void FlattenKeepsASignal()
    {
        var proc = new SpectrumProcessor { Flatten = true };
        float[] Line() { var l = Enumerable.Repeat(-120f, 512).ToArray(); l[256] = -60; return l; }
        float[] last = [];
        for (int k = 0; k < 200; k++) last = proc.Process(Line());
        Assert.True(last[256] - last[100] > 50);
    }

    [Fact]
    public void SmoothingBlendsAndPeakHoldDecays()
    {
        var proc = new SpectrumProcessor { Smoothing = 0.5, PeakHold = true, PeakDecayDb = 1 };
        proc.Process([0f]);
        var smoothed = proc.Process([-10f]);
        Assert.Equal(-5f, smoothed[0], 3);
        Assert.Equal(-1f, proc.Peak![0], 3);
        proc.PeakHold = false;
        proc.Process([0f]);
        Assert.Null(proc.Peak);
    }

    [Fact]
    public void SnapFindsTheNearbySignalToAFractionOfABin()
    {
        var axis = new SpectrumAxis(7_030_000, 48_000, 2048);
        var spec = new IqSpectrum(2048);
        float[]? line = null;
        spec.LineReady += l => line = l;
        var src = new SimulatedIqSource(seed: 5) { CenterHz = 7_030_000, NoiseDb = -110 };
        src.Add(new SimulatedIqSource.Carrier(7_030_437, -40));
        src.Add(new SimulatedIqSource.Carrier(7_031_500, -30)); // stronger, but too far away
        var buf = new float[4096];
        src.Read(buf);
        spec.AddInterleaved(buf);
        double? hz = SignalFinder.NearestSignal(line!, axis, 7_030_300);
        Assert.NotNull(hz);
        Assert.InRange(hz!.Value, 7_030_437 - 4, 7_030_437 + 4);
        Assert.Null(SignalFinder.NearestSignal(line!, axis, 7_040_000));
    }
}
