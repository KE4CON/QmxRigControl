using QmxRigControl.CatEngine;
using QmxRigControl.RigModel;

namespace QmxRigControl.Services;

/// <summary>
/// Protects the radio and the operator when transmitting (Tab5 ideas, our own code; P8):
/// <list type="bullet">
/// <item><b>High-SWR cutoff</b> (radios that report SWR, i.e. QMX/QMX+): two readings in a row at or above
/// <see cref="SwrCutoff"/> while transmitting trip it. Tripped means "unkey now and stay locked" until the
/// operator clears it — it never clears by itself.</item>
/// <item><b>Band check</b>: before keying, the whole transmitted signal must be inside one band — the dial in
/// CW, and the dial plus up to <see cref="AudioWidthHz"/> of audio in USB/LSB/digital (an FT8 tone can be
/// 3 kHz above the dial).</item>
/// </list>
/// It can only stop what this program keys or can see: a paddle or key plugged into the radio keys the
/// radio directly, and the cutoff can then only send RX (whether that stops a paddle is UNVERIFIED).
/// </summary>
public sealed class TransmitGuard
{
    public const double MinCutoff = 1.5, MaxCutoff = 10;
    private int _highReadings;

    public TransmitGuard(AppSettings settings) => Settings = settings;

    public AppSettings Settings { get; }

    public double SwrCutoff => Math.Clamp(Settings.SwrCutoff, MinCutoff, MaxCutoff);

    /// <summary>Widest audio a USB/LSB/digital transmission puts above (or below) the dial.</summary>
    public int AudioWidthHz { get; init; } = 3_000;

    public bool SwrTripped { get; private set; }

    /// <summary>The reading that tripped the cutoff.</summary>
    public double? TrippedSwr { get; private set; }

    /// <summary>Feed every radio state. True means: unkey the radio now (and keep transmit locked).</summary>
    public bool Observe(RadioState s)
    {
        if (!s.Transmitting)
        {
            _highReadings = 0;
            return false;
        }
        if (SwrTripped) return true; // keyed again from the radio itself: unkey again
        if (s.Swr is { } swr && swr >= SwrCutoff)
        {
            if (++_highReadings >= 2)
            {
                SwrTripped = true;
                TrippedSwr = swr;
                return true;
            }
        }
        else _highReadings = 0;
        return false;
    }

    /// <summary>The operator has checked the antenna.</summary>
    public void ClearSwrTrip()
    {
        SwrTripped = false;
        TrippedSwr = null;
        _highReadings = 0;
    }

    /// <summary>Why the radio must not be keyed now, or null if it may.</summary>
    public string? CheckBeforeTransmit(RadioState s)
    {
        if (SwrTripped)
            return $"Transmit was stopped by high SWR ({TrippedSwr:0.0}:1). Check the antenna and feed line, then press Clear SWR stop.";
        if (!Settings.BandCheck) return null;

        long tx = QsoLogger.TransmitFrequency(s);
        (long low, long high) = s.Mode switch
        {
            OperatingMode.Usb or OperatingMode.Fsk => (tx, tx + AudioWidthHz),
            OperatingMode.Lsb => (tx - AudioWidthHz, tx),
            OperatingMode.FskReverse => (tx - AudioWidthHz, tx),
            OperatingMode.Am => (tx - AudioWidthHz, tx + AudioWidthHz),
            _ => (tx, tx),
        };
        var band = BandPlan.Find(tx) ?? BandPlan.Find(low) ?? BandPlan.Find(high);
        string where = MhzText(tx);
        if (band == null)
            return $"{where} is outside the amateur bands, so transmit is refused. (Band check can be turned off in settings.)";
        if (!band.Contains(low) || !band.Contains(high))
            return $"At {where} part of the signal would be outside the {band.Name} band ({MhzText(band.LowHz)}–{MhzText(band.HighHz)}). Move further in.";
        return null;
    }

    private static string MhzText(long hz) => (hz / 1e6).ToString("0.000000", System.Globalization.CultureInfo.InvariantCulture) + " MHz";
}
