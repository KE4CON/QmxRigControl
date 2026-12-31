using QmxRigControl.CatEngine;
using QmxRigControl.RigModel;

namespace QmxRigControl.Tests;

public class ParsingTests
{
    // TS-480 layout (see IfStatus). Built field by field so the test documents the layout.
    private const string SampleIf =
        "00007030000" + "     " + "+0200" + "1" + "0" + "0" + "00" + "1" + "3" + "0" + "0" + "1" + "0" + "00" + " ";

    [Fact]
    public void IfParsesEveryField()
    {
        Assert.Equal(IfStatus.PayloadLength, SampleIf.Length);
        Assert.True(IfStatus.TryParse(SampleIf, out var s));
        Assert.Equal(7_030_000, s.FrequencyHz);
        Assert.Equal(200, s.RitOffsetHz);
        Assert.True(s.RitOn);
        Assert.True(s.Transmitting);
        Assert.Equal(OperatingMode.Cw, s.Mode);
        Assert.False(s.ReceiveOnVfoB);
        Assert.True(s.Split);
    }

    [Fact]
    public void IfNegativeRit()
    {
        var p = SampleIf.Remove(16, 5).Insert(16, "-0150");
        Assert.True(IfStatus.TryParse(p, out var s));
        Assert.Equal(-150, s.RitOffsetHz);
    }

    [Theory]
    [InlineData("")]
    [InlineData("00007030000")]
    [InlineData("0000703000X     +0200100001300010000 ")]
    public void IfRejectsMalformed(string payload) => Assert.False(IfStatus.TryParse(payload, out _));

    [Theory]
    [InlineData("1_00_021QMX", RadioFamily.Qmx, "1.00.021")] // QMX CAT manual example
    [InlineData("1_04_003QMX", RadioFamily.Qmx, "1.04.003")]
    [InlineData("1_05", RadioFamily.Qdx, "1.05")]            // QDX manual example
    [InlineData("", RadioFamily.Unknown, "")]
    // Guesses at variants (none confirmed): all must still count as the QMX family.
    [InlineData("1_04_017QMX+", RadioFamily.Qmx, "1.04.017")]
    [InlineData("1_04_017QMX2", RadioFamily.Qmx, "1.04.017")]
    [InlineData("1_04_017QMXP2", RadioFamily.Qmx, "1.04.017")]
    [InlineData("1_08QDX", RadioFamily.Qdx, "1.08")]
    [InlineData("1_00XYZ", RadioFamily.Unknown, "1.00")]
    public void FirmwareFamily(string payload, RadioFamily family, string version)
    {
        var f = FirmwareInfo.Parse(payload);
        Assert.Equal(family, f.Family);
        Assert.Equal(version, f.Version);
    }

    [Theory]
    [InlineData("0091", 22.75)] // QMX manual: AG0091 = 22.75 dB
    [InlineData("21", 21.0)]     // QDX manual: AG21 = 21 dB
    public void AfGain(string payload, double db) => Assert.Equal(db, Transceiver.ParseAfGain(payload));

    [Theory]
    [InlineData("005CQ CQ", "CQ CQ")]
    [InlineData("000", "")]
    [InlineData("", "")]
    [InlineData("203ABCDEF", "ABC")]
    public void CwBuffer(string payload, string text) => Assert.Equal(text, Transceiver.ParseCwBuffer(payload));

    [Fact]
    public void ModeDigits()
    {
        Assert.Equal(OperatingMode.Usb, OperatingModeExtensions.FromCatDigit('2'));
        Assert.Equal(OperatingMode.Unknown, OperatingModeExtensions.FromCatDigit('4'));
        Assert.Equal(OperatingMode.Unknown, OperatingModeExtensions.FromCatDigit('x'));
        Assert.Equal("SSB", OperatingMode.Usb.AdifMode());
        Assert.Equal("CW", OperatingMode.CwReverse.AdifMode());
    }
}
