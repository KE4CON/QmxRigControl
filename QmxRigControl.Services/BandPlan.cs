using QmxRigControl.CatEngine;

namespace QmxRigControl.Services;

/// <summary>An amateur HF/6 m band with the frequencies a band button jumps to the first time.</summary>
/// <param name="Name">"40m".</param>
/// <param name="LowHz">Band edge (ITU Region 2 / US allocation).</param>
/// <param name="HighHz">Band edge.</param>
/// <param name="CwHz">QRP CW activity frequency (community convention).</param>
/// <param name="DigitalHz">FT8 dial frequency (community convention, WSJT-X defaults).</param>
public sealed record Band(string Name, long LowHz, long HighHz, long CwHz, long DigitalHz)
{
    public bool Contains(long hz) => hz >= LowHz && hz <= HighHz;
}

/// <summary>
/// The bands the QMX/QMX+/QDX family can cover. Which of them a particular radio actually covers
/// depends on its model and band configuration; the radio refuses a frequency it cannot use, and the
/// program shows that refusal. Band edges: US allocations (FCC Part 97.301). CW and FT8 frequencies are
/// community conventions (QRP CW activity centres; WSJT-X FT8 defaults) — labelled "community" (P2).
/// </summary>
public static class BandPlan
{
    public static IReadOnlyList<Band> Bands { get; } =
    [
        new("160m", 1_800_000, 2_000_000, 1_810_000, 1_840_000),
        new("80m", 3_500_000, 4_000_000, 3_560_000, 3_573_000),
        // 60 m is channelised in the US; 5.3305 MHz is channel 1 (USB dial for data/phone).
        new("60m", 5_330_500, 5_406_500, 5_332_000, 5_357_000),
        new("40m", 7_000_000, 7_300_000, 7_030_000, 7_074_000),
        new("30m", 10_100_000, 10_150_000, 10_106_000, 10_136_000),
        new("20m", 14_000_000, 14_350_000, 14_060_000, 14_074_000),
        new("17m", 18_068_000, 18_168_000, 18_086_000, 18_100_000),
        new("15m", 21_000_000, 21_450_000, 21_060_000, 21_074_000),
        new("12m", 24_890_000, 24_990_000, 24_906_000, 24_915_000),
        new("10m", 28_000_000, 29_700_000, 28_060_000, 28_074_000),
        new("6m", 50_000_000, 54_000_000, 50_060_000, 50_313_000),
    ];

    public static Band? Find(long hz) => Bands.FirstOrDefault(b => b.Contains(hz));

    public static Band? ByName(string name) =>
        Bands.FirstOrDefault(b => string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Where a band button goes: the remembered frequency for that band if there is one, else
    /// the CW or FT8 frequency depending on the mode in use.</summary>
    public static long StartFrequency(Band band, OperatingMode mode, IReadOnlyDictionary<string, long> memory)
    {
        if (memory.TryGetValue(band.Name, out long remembered) && band.Contains(remembered))
            return remembered;
        return mode is OperatingMode.Cw or OperatingMode.CwReverse ? band.CwHz : band.DigitalHz;
    }
}
