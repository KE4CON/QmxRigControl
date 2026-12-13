using System.Text;
using QmxRigControl.CatEngine;

namespace QmxRigControl.Tests;

public class CatFrameParserTests
{
    private static IReadOnlyList<CatResponse> Feed(CatFrameParser p, string s) => p.Feed(Encoding.ASCII.GetBytes(s));

    [Fact]
    public void SplitsChainedReplies()
    {
        var r = Feed(new CatFrameParser(), "FA00007030000;MD3;");
        Assert.Equal(2, r.Count);
        Assert.Equal(new CatResponse("FA", "00007030000"), r[0]);
        Assert.Equal(new CatResponse("MD", "3"), r[1]);
    }

    [Fact]
    public void HoldsPartialMessageAcrossChunks()
    {
        var p = new CatFrameParser();
        Assert.Empty(Feed(p, "FA0000703"));
        var r = Feed(p, "0000;");
        Assert.Single(r);
        Assert.Equal("00007030000", r[0].Payload);
    }

    [Fact]
    public void RecognisesErrorReply()
    {
        var r = Feed(new CatFrameParser(), "?;");
        Assert.True(Assert.Single(r).IsError);
    }

    [Fact]
    public void DropsControlCharactersAndEmptyMessages()
    {
        var r = Feed(new CatFrameParser(), "\r\n;;SW;");
        var sw = Assert.Single(r);
        Assert.Equal("SW", sw.Command);
        Assert.Equal("", sw.Payload);
    }

    [Fact]
    public void ResynchronisesAfterRunawayGarbage()
    {
        var p = new CatFrameParser();
        Feed(p, new string('x', CatFrameParser.MaxMessageLength + 10));
        var r = Feed(p, ";ID020;");
        Assert.Contains(r, m => m.Command == "ID" && m.Payload == "020");
    }

    [Fact]
    public void KeepsLcdSpaces()
    {
        var r = Feed(new CatFrameParser(), "LC  7.030 CW   ;");
        Assert.Equal("  7.030 CW   ", Assert.Single(r).Payload);
    }
}
