using BBDownT.Core.Entity;
using BBDownT.Server;
using static BBDownT.Core.Entity.Entity;

namespace BBDownT.Tests;

public class VideoParserTests
{
    [Fact]
    public void Streams_ComeInDownloadOrder_AndTheirNamesSelectThem()
    {
        var tracks = new ParsedResult
        {
            VideoTracks =
            [
                Stream("80", "1080P 高清", "HEVC", bitrate: 2000),
                Stream("80", "1080P 高清", "AVC", bitrate: 1000, clean: true),
                Stream("64", "720P 高清", "AVC", size: 6 * 1024 * 1024)
            ],
            AudioTracks = [new Audio { id = "1", dfn = "1", baseUrl = "", codecs = "M4A", bandwith = 128, dur = 60 }]
        };

        var best = Describe(tracks, new MyOption());
        Assert.Equal([("1080P 高清", "HEVC"), ("1080P 高清", "AVC"), ("720P 高清", "AVC")], best.Videos.Select(v => (v.Quality, v.Codec)));
        Assert.Equal([null, true, null], best.Videos.Select(v => v.Unwatermarked));
        Assert.Equal([(2000, 15360000), (1000, 7680000), (819, 6291456)], best.Videos.Select(v => (v.Bitrate!.Value, v.Size!.Value)));
        Assert.Equal((128, 983040), (best.Audios.Single().Bitrate!.Value, best.Audios.Single().Size!.Value));

        foreach (var wanted in best.Videos)
        {
            var option = new MyOption { DfnPriority = wanted.Quality, EncodingPriority = wanted.Codec };
            var first = Describe(tracks, option).Videos[0];
            Assert.Equal((wanted.Quality, wanted.Codec), (first.Quality, first.Codec));
        }
    }

    [Fact]
    public void SegmentedStreams_ListEverySegment()
    {
        var tracks = new ParsedResult { VideoTracks = [Stream("64", "720P 高清", "AVC", size: 1024)], Clips = ["first", "second"] };

        Assert.Equal(["first", "second"], Describe(tracks, new MyOption()).Videos.Single().Urls);
    }

    [Fact]
    public void Subtitles_SayWhichOnesTheDownloadWouldKeep()
    {
        List<Subtitle> subtitles =
        [
            new() { lan = "zh-CN", lanDoc = "中文", url = "", path = "1.srt", type = 0 },
            new() { lan = "ai-en", url = "", path = "2.srt", type = 1, aiType = 1 }
        ];
        ParsedSubtitle[] Listed(MyOption option) => [.. Describe(new ParsedResult(), option, subtitles).Subtitles!];

        Assert.Equal([new("zh-CN", "中文", "srt", "cc", true), new("ai-en", "ai-en", "srt", "aiTranslation", false)], Listed(new MyOption()));
        Assert.Equal([true, true], Listed(new MyOption { SkipAi = false }).Select(s => s.Selected));
        Assert.Equal([false, false], Listed(new MyOption { SkipSubtitle = true }).Select(s => s.Selected));
        Assert.Null(Describe(new ParsedResult(), new MyOption()).Subtitles);
    }

    [Fact]
    public async Task SpaceLinks_AreRefusedBeforeAnythingIsExported()
    {
        using var state = new WorkStateScope();
        var option = new MyOption { Url = "https://space.bilibili.com/1" };

        await Assert.ThrowsAsync<ArgumentException>(() => VideoParser.ParseAsync(option, new DownloadTask("", option.Url, 0)));
    }

    [Fact]
    public void Uploader_IsOnlyNamedWhenEveryPartHasTheSameOne()
    {
        static Page By(int index, string? mid) => new(index, "1", "2", "", "part", 60, 0) { ownerMid = mid, ownerName = mid };
        static ParsedUploader? Uploader(params Page[] pages) => VideoParser.Describe("1",
            new VInfo { Title = "title", Desc = "", Pic = "", PubTime = 0, PagesInfo = [.. pages] }, null).Uploader;

        Assert.Equal(new ParsedUploader("7", "7"), Uploader(By(1, "7"), By(2, "7")));
        Assert.Null(Uploader(By(1, "7"), By(2, "8")));
        Assert.Null(Uploader(By(1, null)));
    }

    private static ParsedPart Describe(ParsedResult tracks, MyOption option, List<Subtitle>? subtitles = null)
        => VideoParser.Describe(new Page(1, "1", "2", "", "part", 60, 0), tracks, subtitles, [], [], option);

    private static Video Stream(string id, string quality, string codec, long bitrate = 0, double size = 0, bool clean = false)
        => new() { id = id, dfn = quality, baseUrl = "", codecs = codec, bandwith = bitrate, size = size, dur = 60, unwatermarked = clean };
}
