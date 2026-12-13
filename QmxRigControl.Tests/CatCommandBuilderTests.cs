using System.Text;
using QmxRigControl.CatEngine;

namespace QmxRigControl.Tests;

public class CatCommandBuilderTests
{
    private static string S(byte[] b) => Encoding.ASCII.GetString(b);

    [Fact] public void FrequencyIsElevenDigits() => Assert.Equal("FA00007030000;", S(CatCommandBuilder.SetFrequency("FA", 7_030_000)));
    [Fact] public void VfoB() => Assert.Equal("FB00014074000;", S(CatCommandBuilder.SetFrequency("FB", 14_074_000)));
    [Fact] public void Mode() => Assert.Equal("MD3;", S(CatCommandBuilder.SetMode(OperatingMode.Cw)));
    [Fact] public void Transmit() => Assert.Equal("TQ1;", S(CatCommandBuilder.SetTransmit(true)));
    [Fact] public void Receive() => Assert.Equal("TQ0;", S(CatCommandBuilder.SetTransmit(false)));
    // QMX manual example: "AG091;" sets 22.75 dB — written by the builder in its 0nnn get form.
    [Fact] public void AfGain() => Assert.Equal("AG0091;", S(CatCommandBuilder.SetAfGainSteps(91)));
    [Fact] public void RfGain() => Assert.Equal("RG63;", S(CatCommandBuilder.SetRfGain(63)));
    [Fact] public void RitUp() => Assert.Equal("RU150;", S(CatCommandBuilder.RitOffset(150)));
    [Fact] public void RitDown() => Assert.Equal("RD200;", S(CatCommandBuilder.RitOffset(-200)));
    [Fact] public void Band() => Assert.Equal("BN2;", S(CatCommandBuilder.SetBand(2)));
    [Fact] public void Cw() => Assert.Equal("KY CQ DE KE4CON;", S(CatCommandBuilder.SendCw("cq de ke4con")));

    [Fact] public void RejectsNegativeFrequency() => Assert.Throws<ArgumentOutOfRangeException>(() => CatCommandBuilder.SetFrequency("FA", -1));
    [Fact] public void RejectsWrongVfoCode() => Assert.Throws<ArgumentException>(() => CatCommandBuilder.SetFrequency("MD", 7_000_000));
    [Fact] public void RejectsUnknownMode() => Assert.Throws<ArgumentOutOfRangeException>(() => CatCommandBuilder.SetMode(OperatingMode.Unknown));
    [Fact] public void RejectsSemicolonInCw() => Assert.Throws<ArgumentException>(() => CatCommandBuilder.SendCw("TEST;MD1"));
    [Fact] public void RejectsOverlongCw() => Assert.Throws<ArgumentOutOfRangeException>(() => CatCommandBuilder.SendCw(new string('E', 81)));
    [Fact] public void RejectsAfGainOverRange() => Assert.Throws<ArgumentOutOfRangeException>(() => CatCommandBuilder.SetAfGainSteps(800));
    [Fact] public void RejectsRitOver999() => Assert.Throws<ArgumentOutOfRangeException>(() => CatCommandBuilder.RitOffset(1000));
}
