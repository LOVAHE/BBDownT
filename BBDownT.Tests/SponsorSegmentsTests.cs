using static BBDownT.Core.Entity.Entity;

namespace BBDownT.Tests;

public class SponsorSegmentsTests
{
    private const string Response = """
        [
          {"videoID":"BV1other","segments":[{"segment":[1,9],"category":"sponsor","actionType":"skip","cid":"1"}]},
          {"videoID":"BV1L1p16UEof","segments":[
            {"segment":[470.8,566],"category":"sponsor","actionType":"skip","cid":"501"},
            {"segment":[881.865,898.074],"category":"sponsor","actionType":"skip","cid":"501"},
            {"segment":[1100,1180],"category":"outro","actionType":"skip","cid":"501"},
            {"segment":[50.6,50.6],"category":"poi_highlight","actionType":"poi","cid":"501"},
            {"segment":[10,20],"category":"selfpromo","actionType":"skip","cid":"502"},
            {"segment":[30,40],"category":"sponsor","actionType":"mute","cid":"501"}
          ]}
        ]
        """;

    private static Page Part(string cid, int dur) => new(1, "2", cid, "", "part", dur, 0);

    [Fact]
    public void Parse_KeepsSkipSegmentsOfTheRequestedVideoAndCategories()
    {
        var byCid = SponsorSegments.Parse(Response, "BV1L1p16UEof", SponsorSegments.Split(null));

        Assert.Equal(2, byCid["501"].Count);
        Assert.All(byCid["501"], segment => Assert.Equal("sponsor", segment.Category));
        Assert.Equal("selfpromo", Assert.Single(byCid["502"]).Category);
        Assert.False(byCid.ContainsKey("1"));
    }

    [Fact]
    public void Parse_IncludesExtraCategoriesWhenAsked()
    {
        var byCid = SponsorSegments.Parse(Response, "BV1L1p16UEof", SponsorSegments.Split("sponsor,outro"));

        Assert.Equal(3, byCid["501"].Count);
        Assert.False(byCid.ContainsKey("502"));
    }

    [Fact]
    public void HashPrefix_IsTheFirstFourHexOfSha256()
    {
        Assert.Equal("2208", SponsorSegments.HashPrefix("BV1hUvpewEYD"));
    }

    [Fact]
    public void Normalize_ClampsMergesAndDropsTinySegments()
    {
        var merged = SponsorSegments.Normalize(
            [new(90, 130, "sponsor"), new(10, 20, "sponsor"), new(15, 25, "selfpromo"), new(40, 40.2, "sponsor")], 100);

        Assert.Equal([new SkipSegment(10, 25, "sponsor"), new SkipSegment(90, 100, "sponsor")], merged);
    }

    [Fact]
    public void KeptRanges_AreTheGapsBetweenSegments()
    {
        var kept = SponsorSegments.KeptRanges([new(0, 5, "sponsor"), new(30, 40, "sponsor")], 60);

        Assert.Equal([(5.0, 30.0), (40.0, 60.0)], kept);
    }

    [Fact]
    public void MergeIntoChapters_SplitsExistingChaptersAroundSegments()
    {
        List<ViewPoint> chapters =
        [
            new() { title = "开场", start = 0, end = 100 },
            new() { title = "正文", start = 100, end = 300 }
        ];

        var merged = SponsorSegments.MergeIntoChapters(chapters, [new(80, 120, "sponsor")], 300);

        Assert.Equal(["开场", "恰饭", "正文"], merged.Select(p => p.title));
        Assert.Equal([0, 80, 120], merged.Select(p => p.start));
        Assert.Equal([80, 120, 300], merged.Select(p => p.end));
    }

    [Fact]
    public void MergeIntoChapters_CreatesMainChaptersWhenNoneExist()
    {
        var merged = SponsorSegments.MergeIntoChapters([], [new(10, 20, "sponsor")], 60);

        Assert.Equal(["正片", "恰饭", "正片"], merged.Select(p => p.title));
        Assert.Equal(60, merged[^1].end);
    }

    [Fact]
    public void ShiftChapters_MovesChaptersOntoTheCutTimeline()
    {
        List<ViewPoint> chapters =
        [
            new() { title = "开场", start = 0, end = 100 },
            new() { title = "正文", start = 100, end = 300 }
        ];
        var kept = SponsorSegments.KeptRanges([new(80, 120, "sponsor")], 300);

        var shifted = SponsorSegments.ShiftChapters(chapters, kept);

        Assert.Equal([(0, 80), (80, 260)], shifted.Select(p => (p.start, p.end)));
    }

    [Fact]
    public void SnapToKeyframes_StartsEachLaterPieceAtTheNextKeyframe()
    {
        var snapped = SponsorSegments.SnapToKeyframes([(0.0, 104.8), (132.466, 2387.0)], [0, 100, 130, 134.5, 140]);

        Assert.Equal([(0.0, 104.8), (134.5, 2387.0)], snapped);
        Assert.Equal([(0.0, 50.0), (60.0, 70.0)], SponsorSegments.SnapToKeyframes([(0.0, 50.0), (60.0, 70.0)], []));
    }

    [Fact]
    public void MergeIntoChapters_AbsorbsSlivesLeftNextToASegment()
    {
        List<ViewPoint> chapters =
        [
            new() { title = "引言", start = 0, end = 105 },
            new() { title = "得物", start = 105, end = 133 },
            new() { title = "春季赛", start = 133, end = 300 }
        ];

        var merged = SponsorSegments.MergeIntoChapters(chapters, [new(104.8, 132.466, "sponsor")], 300);

        Assert.Equal(["引言", "恰饭", "春季赛"], merged.Select(p => p.title));
        Assert.Equal([0, 105, 133], merged.Select(p => p.start));
    }

    [Fact]
    public void ForPage_UsesUnscopedSegmentsOnlyForSinglePageVideos()
    {
        var byCid = new Dictionary<string, List<SkipSegment>>
        {
            ["7"] = [new(1, 5, "sponsor")],
            [""] = [new(10, 15, "sponsor")]
        };

        Assert.Equal(2, SponsorSegments.ForPage(byCid, Part("7", 60), onlyPage: true).Count);
        Assert.Single(SponsorSegments.ForPage(byCid, Part("7", 60), onlyPage: false));
        Assert.Empty(SponsorSegments.ForPage(byCid, Part("8", 60), onlyPage: false));
    }

    [Fact]
    public void PieceArgs_CopyOnlyRealStreamsOfOneRange()
    {
        Assert.Equal(["-loglevel", "error", "-y", "-i", "in.mp4", "-t", "104.802", "-map", "0:V?", "-map", "0:a?", "-map", "0:s?",
            "-c", "copy", "-avoid_negative_ts", "make_zero", "p0.mp4"], BBDownTMuxer.PieceArgs("in.mp4", 0, 104.802, "p0.mp4"));
        Assert.Equal(["-loglevel", "error", "-y", "-ss", "135", "-i", "in.mp4", "-map", "0:V?", "-map", "0:a?", "-map", "0:s?",
            "-c", "copy", "-avoid_negative_ts", "make_zero", "p1.mp4"], BBDownTMuxer.PieceArgs("in.mp4", 135, double.MaxValue, "p1.mp4"));
    }

    [Fact]
    public void JoinList_QuotesEachPiece()
    {
        Assert.Equal("ffconcat version 1.0\nfile '/tmp/a.cut0.mp4'\nfile '/tmp/it'\\''s.cut1.mp4'\n",
            BBDownTMuxer.JoinList(["/tmp/a.cut0.mp4", "/tmp/it's.cut1.mp4"]));
    }

    [Fact]
    public void JoinArgs_CarryMetadataChaptersAndCover()
    {
        Assert.Equal(["-loglevel", "warning", "-y", "-f", "concat", "-safe", "0", "-i", "list", "-i", "in.mp4", "-i", "meta",
            "-map", "0", "-map", "1:2", "-map_metadata", "1", "-map_chapters", "2", "-c", "copy",
            "-disposition:v:1", "attached_pic", "-movflags", "+faststart", "out.mp4"],
            BBDownTMuxer.JoinArgs("list", "in.mp4", "meta", "2", "out.mp4"));
        var plain = BBDownTMuxer.JoinArgs("list", "in.mkv", null, null, "out.mkv");
        Assert.Contains("-1", plain);
        Assert.DoesNotContain("-movflags", plain);
    }

    [Theory]
    [InlineData("ask", "Ask")]
    [InlineData("Chapter", "Chapter")]
    [InlineData("cut", "Cut")]
    [InlineData("none", "None")]
    [InlineData("", "None")]
    public void ParseAction_AcceptsTheFourActions(string value, string expected)
    {
        Assert.Equal(expected, SponsorSegments.ParseAction(value)?.ToString());
        Assert.Null(SponsorSegments.ValidateAction(value));
    }

    [Theory]
    [InlineData("--sponsor-server", "ftp://x")]
    [InlineData("--sponsor-action", "delete")]
    [InlineData("--sponsor-categories", "ads")]
    public async Task InvalidValues_AreRejected(string option, string value)
    {
        var command = CommandLineInvoker.GetRootCommand(_ => throw new Exception("Must not run"));

        Assert.NotEqual(0, await command.InvokeAsync(["BV1xx411c7mD", option, value]));
    }
}
