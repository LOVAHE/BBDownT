using static BBDownT.Core.Entity.Entity;

namespace BBDownT.Tests;

public class PreferredVideoTests
{
    private static Video Track(string dfn, string codecs) =>
        new() { id = dfn, dfn = dfn, baseUrl = "", codecs = codecs, bandwith = 100, dur = 1 };

    [Fact]
    public void ChosenQualityAndCodecMoveToTheFront()
    {
        var tracks = new List<Video> { Track("1080P 高清", "AVC"), Track("720P 高清", "AVC"), Track("720P 高清", "AV1") };

        var sorted = Program.PreferVideo(tracks, "720P 高清", "AV1");

        Assert.Equal(("720P 高清", "AV1"), (sorted[0].dfn, sorted[0].codecs));
        Assert.Equal(3, sorted.Count);
    }

    [Fact]
    public void MissingChoiceOrNoChoiceKeepsTheOrder()
    {
        var tracks = new List<Video> { Track("1080P 高清", "AVC"), Track("720P 高清", "AVC") };

        Assert.Same(tracks, Program.PreferVideo(tracks, null, null));
        Assert.Same(tracks, Program.PreferVideo(tracks, "4K 超清", "HEVC"));
    }

    [Fact]
    public void SameQualityIsKeptWhenTheChosenCodecIsMissing()
    {
        var tracks = new List<Video> { Track("1080P 高清", "AVC"), Track("720P 高清", "HEVC") };

        Assert.Equal("720P 高清", Program.PreferVideo(tracks, "720P 高清", "AV1")[0].dfn);
    }

    [Fact]
    public void BatchCopiesDoNotInheritPageChoices()
    {
        var option = new MyOption { Url = "https://space.bilibili.com/1", PageTracks = new() { [2] = new("360P 流畅", "AVC", null, 0) } };

        Assert.Null(option.ForBatchVideo("https://www.bilibili.com/video/BV1xx", "out").PageTracks);
    }
}
