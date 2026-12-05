using static BBDownT.Core.Entity.Entity;

namespace BBDownT.Tests;

public class PreferredAudioTests
{
    private static Audio Track(string codecs, long bandwidth) =>
        new() { id = codecs + bandwidth, dfn = "", baseUrl = "https://cdn.test/" + bandwidth, codecs = codecs, bandwith = bandwidth, dur = 10 };

    [Fact]
    public void PreferredTrack_MovesToTheFront()
    {
        var tracks = new List<Audio> { Track("M4A", 192), Track("M4A", 132), Track("M4A", 64), Track("E-AC-3", 448) };

        var sorted = Program.PreferAudio(tracks, "M4A", 132);

        Assert.Equal(132, sorted[0].bandwith);
        Assert.Equal(4, sorted.Count);
    }

    [Fact]
    public void ClosestBitrateOfTheSameCodec_IsUsedWhenTheExactOneIsGone()
    {
        var tracks = new List<Audio> { Track("M4A", 192), Track("M4A", 64), Track("E-AC-3", 448) };

        Assert.Equal(64, Program.PreferAudio(tracks, "M4A", 70)[0].bandwith);
        Assert.Equal("EAC3", Program.PreferAudio(tracks, "EAC3", 640)[0].shortCodecs);
    }

    [Fact]
    public void NoPreference_KeepsTheOrder()
    {
        var tracks = new List<Audio> { Track("M4A", 64), Track("M4A", 192) };

        Assert.Same(tracks, Program.PreferAudio(tracks, null, 0));
        Assert.Equal(64, Program.PreferAudio(tracks, "FLAC", 900)[0].bandwith);
    }
}
