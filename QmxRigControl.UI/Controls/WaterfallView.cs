using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using QmxRigControl.Dsp;
using QmxRigControl.Services;
using QmxRigControl.UI.ViewModels;

namespace QmxRigControl.UI.Controls;

/// <summary>
/// Draws the waterfall for a <see cref="WaterfallViewModel"/>: frequency scale, band-plan strip, the
/// latest spectrum as a line, then the waterfall. A tap or click anywhere tunes the radio there (touch
/// and mouse are the same pointer events, so it works on the Pi's touchscreen; nothing needs hover).
/// </summary>
public sealed class WaterfallView : Control
{
    public const double ScaleHeight = 22, StripHeight = 16;
    private const int RasterWidth = 1024, RasterRows = 300;

    private readonly WaterfallRaster _raster = new(RasterWidth, RasterRows);
    private WriteableBitmap? _bitmap;
    private WaterfallViewModel? _vm;
    private double? _cursorX;

    private Point? _pressedAt;
    private bool _pinched;
    private double _pinchBase = 1;

    public WaterfallView()
    {
        ClipToBounds = true;
        Cursor = new Cursor(StandardCursorType.Cross);
        // Two-finger pinch zooms (Touch Display 2); the mouse wheel does the same on a desktop.
        GestureRecognizers.Add(new PinchGestureRecognizer());
        AddHandler(InputElement.PinchEvent, OnPinch);
        AddHandler(InputElement.PinchEndedEvent, (_, _) => _pinchBase = 1);
    }

    private void OnPinch(object? sender, PinchEventArgs e)
    {
        if (_vm == null) return;
        _pinched = true;
        double rel = e.Scale / _pinchBase;
        if (rel is > 1.35 or < 0.74)
        {
            var (low, high) = View();
            double at = SpectrumAxis.PixelToHz(e.ScaleOrigin.X * Bounds.Width, Bounds.Width, low, high);
            _vm.Zoom(rel > 1 ? +1 : -1, at);
            _pinchBase = e.Scale;
        }
        e.Handled = true;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (_vm == null || e.Delta.Y == 0) return;
        var (low, high) = View();
        _vm.Zoom(e.Delta.Y > 0 ? +1 : -1, SpectrumAxis.PixelToHz(e.GetPosition(this).X, Bounds.Width, low, high));
        e.Handled = true;
    }

    /// <summary>Spectrum part's share of the height below the strip.</summary>
    public double SpectrumFraction { get; set; } = 0.28;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm != null) _vm.Changed -= OnChanged;
        _vm = DataContext as WaterfallViewModel;
        if (_vm != null) _vm.Changed += OnChanged;
        InvalidateVisual();
    }

    private void OnChanged(object? sender, EventArgs e) => InvalidateVisual();

    private (double Low, double High) View() => (_vm!.ViewLowHz, _vm.ViewHighHz);

    // A tap (press and release without sliding or pinching) tunes; so a pinch never retunes by accident.
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        _pressedAt = e.GetPosition(this);
        _pinched = false;
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_vm == null || _pressedAt is not { } start) return;
        _pressedAt = null;
        var at = e.GetPosition(this);
        if (_pinched || Math.Abs(at.X - start.X) > 12 || Math.Abs(at.Y - start.Y) > 12) return;
        var (low, high) = View();
        e.Handled = true;
        _ = _vm.TuneToAsync(SpectrumAxis.PixelToHz(at.X, Bounds.Width, low, high));
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_vm == null) return;
        _cursorX = e.GetPosition(this).X;
        var (low, high) = View();
        _vm.ShowCursor(SpectrumAxis.PixelToHz(_cursorX.Value, Bounds.Width, low, high));
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _cursorX = null;
        _vm?.ShowCursor(null);
        InvalidateVisual();
    }

    public override void Render(DrawingContext ctx)
    {
        var bounds = new Rect(Bounds.Size);
        ctx.FillRectangle(Brushes.Black, bounds);
        if (_vm == null || bounds.Width < 10 || bounds.Height < 60) return;

        var text = Brush("ThemeSubtext", Colors.LightGray);
        var accent = Brush("ThemeAccent", Colors.Orange);
        var panel = Brush("ThemePanel", Color.FromRgb(30, 30, 30));
        var (low, high) = View();
        double w = bounds.Width;
        double X(double hz) => SpectrumAxis.HzToPixel(hz, w, low, high);

        // 1. Scale.
        ctx.FillRectangle(panel, new Rect(0, 0, w, ScaleHeight));
        double stepHz = NiceStep((high - low) / Math.Max(1, w / 90));
        var tickPen = new Pen(text, 1);
        for (double f = Math.Ceiling(low / stepHz) * stepHz; f <= high; f += stepHz)
        {
            double x = X(f);
            ctx.DrawLine(tickPen, new Point(x, ScaleHeight - 5), new Point(x, ScaleHeight));
            var label = new FormattedText((f / 1e6).ToString(stepHz >= 1000 ? "0.000" : "0.0000", CultureInfo.InvariantCulture),
                CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, 11, text);
            ctx.DrawText(label, new Point(x - label.Width / 2, 2));
        }

        // 2. Band-plan strip: in band, out of band, community CW / FT8 spots.
        double stripTop = ScaleHeight;
        var stripRect = new Rect(0, stripTop, w, StripHeight);
        ctx.FillRectangle(new SolidColorBrush(Color.FromRgb(110, 30, 30)), stripRect); // out of band
        foreach (var band in BandPlan.Bands)
        {
            if (band.HighHz < low || band.LowHz > high) continue;
            double x0 = Math.Max(0, X(band.LowHz)), x1 = Math.Min(w, X(band.HighHz));
            ctx.FillRectangle(new SolidColorBrush(Color.FromRgb(30, 70, 40)), new Rect(x0, stripTop, x1 - x0, StripHeight));
            Marker(ctx, X(band.CwHz), stripTop, "CW", text);
            Marker(ctx, X(band.DigitalHz), stripTop, "FT8", text);
        }

        // 3. Spectrum line.
        double specTop = stripTop + StripHeight;
        double specHeight = Math.Round((bounds.Height - specTop) * SpectrumFraction);
        double fallTop = specTop + specHeight;
        var palette = _vm.Palette;
        if (_vm.History.Newest is { } newest && specHeight > 4)
        {
            var lineAxis = new SpectrumAxis(newest.CenterHz, _vm.SampleRate, newest.Db.Length);
            if (_vm.PeakLine is { } peak && peak.Length == newest.Db.Length)
                DrawTrace(ctx, peak, lineAxis, X, low, high, palette, fallTop, specHeight, new SolidColorBrush(Color.FromRgb(0xC0, 0x40, 0x40)));
            DrawTrace(ctx, newest.Db, lineAxis, X, low, high, palette, fallTop, specHeight, new SolidColorBrush(Color.FromRgb(0xF5, 0xD0, 0x60)));
        }

        // 4. Waterfall picture.
        if (_raster.Update(_vm.History, low, high, _vm.Axis.HzPerBin, palette) || _bitmap == null) CopyToBitmap();
        if (_bitmap != null)
        {
            using (ctx.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.LowQuality }))
                ctx.DrawImage(_bitmap, new Rect(0, 0, RasterWidth, RasterRows), new Rect(0, fallTop, w, bounds.Height - fallTop));
        }

        // 5. Dial and cursor.
        double dial = X(_vm.DialHz);
        ctx.DrawLine(new Pen(accent, 2), new Point(dial, stripTop), new Point(dial, bounds.Height));
        if (_cursorX is { } cx)
            ctx.DrawLine(new Pen(new SolidColorBrush(Colors.White, 0.5), 1), new Point(cx, specTop), new Point(cx, bounds.Height));
    }

    /// <summary>One spectrum trace, only the bins in view (at most a couple of points per pixel).</summary>
    private static void DrawTrace(DrawingContext ctx, float[] db, SpectrumAxis axis, Func<double, double> x,
        double low, double high, WaterfallPalette palette, double bottom, double height, IBrush brush)
    {
        int b0 = Math.Max(0, (int)Math.Floor(axis.HzToBin(low)));
        int b1 = Math.Min(db.Length - 1, (int)Math.Ceiling(axis.HzToBin(high)));
        if (b1 <= b0) return;
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            for (int b = b0; b <= b1; b++)
            {
                double t = Math.Clamp((db[b] - palette.FloorDb) / palette.RangeDb, 0, 1);
                var pt = new Point(x(axis.BinToHz(b)), bottom - 1 - t * (height - 2));
                if (b == b0) g.BeginFigure(pt, false); else g.LineTo(pt);
            }
        }
        ctx.DrawGeometry(null, new Pen(brush, 1), geo);
    }

    private static void Marker(DrawingContext ctx, double x, double top, string name, IBrush brush)
    {
        ctx.DrawLine(new Pen(brush, 1), new Point(x, top), new Point(x, top + StripHeight));
        var t = new FormattedText(name, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, 10, brush);
        ctx.DrawText(t, new Point(x + 3, top + (StripHeight - t.Height) / 2));
    }

    private unsafe void CopyToBitmap()
    {
        _bitmap ??= new WriteableBitmap(new PixelSize(RasterWidth, RasterRows), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using var fb = _bitmap.Lock();
        var src = _raster.Pixels.AsSpan();
        for (int y = 0; y < RasterRows; y++)
        {
            var dst = new Span<uint>((byte*)fb.Address + (long)y * fb.RowBytes, RasterWidth);
            src.Slice(y * RasterWidth, RasterWidth).CopyTo(dst);
        }
    }

    private IBrush Brush(string key, Color fallback) =>
        this.TryFindResource(key, ActualThemeVariant, out var r) && r is IBrush b ? b
        : r is Color c ? new SolidColorBrush(c) : new SolidColorBrush(fallback);

    /// <summary>1, 2 or 5 × a power of ten, at least <paramref name="rough"/>.</summary>
    internal static double NiceStep(double rough)
    {
        if (rough <= 0) return 1;
        double p = Math.Pow(10, Math.Floor(Math.Log10(rough)));
        foreach (var m in new[] { 1.0, 2.0, 5.0, 10.0 }) if (m * p >= rough) return m * p;
        return 10 * p;
    }
}
