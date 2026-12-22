using BBDownT.Core;
using BBDownT.Core.Entity;
using Spectre.Console;
using static BBDownT.Core.Entity.Entity;

namespace BBDownT.Tests;

public class TuiInfoTests
{
    private static TuiApp.InfoData Sample(string desc) => new(
        "一个非常非常长的视频标题，用来测试窄终端下标题会不会被正确截断而不是换行",
        null,
        desc,
        new Page(1, "170001", "279786", "", "P1", 754, 1_700_000_000, ownerName: "UP主"),
        new ParsedResult
        {
            VideoTracks =
            [
                new Video { id = "80", dfn = "1080P 高清", baseUrl = "https://cdn.test/" + new string('v', 300), res = "1920x1080", fps = "29.970", codecs = "AVC", bandwith = 2000, dur = 754 }
            ],
            AudioTracks = [new Audio { id = "30280", dfn = "30280", baseUrl = "https://cdn.test/audio", codecs = "M4A", bandwith = 192, dur = 754 }],
            AudioLanguages = [new AudioLanguageInfo("zh-Hans", "中文", false), new AudioLanguageInfo("en", "English", true)],
            DefaultAudioLanguage = "zh-Hans"
        },
        [new Subtitle { lan = "zh-CN", lanDoc = "中文", url = "", path = "", type = 0 }, new Subtitle { lan = "ai-zh", lanDoc = "中文", url = "", path = "", type = 1 }],
        [new ViewPoint { title = "开场", start = 0, end = 60 }, new ViewPoint { title = "正题", start = 60, end = 754 }],
        [new SkipSegment(105, 132.4, "sponsor")]);

    private static string Plain(string line) => Markup.Remove(line);

    [Theory]
    [InlineData(40)]
    [InlineData(100)]
    public void EveryLineFitsTheTerminalWidth(int width)
    {
        var lines = TuiApp.InfoLines(Sample(string.Join('\n', Enumerable.Range(1, 12).Select(i => $"第 {i} 行简介"))), true, true, width);
        Assert.All(lines, line => Assert.True(Cells(Plain(line)) < width, line));
    }

    private static int Cells(string text)
    {
        var total = 0;
        var elements = System.Globalization.StringInfo.GetTextElementEnumerator(text);
        while (elements.MoveNext()) total += TuiApp.Cells((string)elements.Current);
        return total;
    }

    [Fact]
    public void WrapBreaksEnglishAtSpaces()
    {
        Assert.Equal(["Title not", "found: it may", "not exist"], TuiApp.Wrap("Title not found: it may not exist", 14));
    }

    [Fact]
    public void EmojiAndTabsCountTheirRealWidthWhenWrapping()
    {
        var lines = TuiApp.Wrap("abc\tdef " + string.Concat(Enumerable.Repeat("🎉", 30)) + " ❤️❤️❤️", 20);
        Assert.All(lines, line => Assert.True(new Spectre.Console.Rendering.Segment(line).CellCount() <= 20 && Cells(line) <= 20, line));
        Assert.DoesNotContain(lines, line => line.Contains('\t'));
    }

    [Fact]
    public void LongDescriptionCollapsesUntilExpanded()
    {
        var data = Sample(string.Join('\n', Enumerable.Range(1, 12).Select(i => $"line {i}")));
        var previous = UiText.English;
        try
        {
            UiText.English = true;
            var collapsed = TuiApp.InfoLines(data, false, false, 100).Select(Plain).ToList();
            Assert.Contains(collapsed, l => l.Contains("line 5"));
            Assert.DoesNotContain(collapsed, l => l.Contains("line 6"));
            Assert.Contains(collapsed, l => l.Contains("7 more lines"));
            var expanded = TuiApp.InfoLines(data, true, false, 100).Select(Plain).ToList();
            Assert.Contains(expanded, l => l.Contains("line 12"));
        }
        finally
        {
            UiText.English = previous;
        }
    }

    [Fact]
    public void ShowsEverySectionAndUrlsOnlyWhenAsked()
    {
        var previous = UiText.English;
        try
        {
            UiText.English = true;
            var text = string.Join('\n', TuiApp.InfoLines(Sample("short"), false, false, 100).Select(Plain));
            Assert.Contains("BV", text);
            Assert.Contains("av170001 · cid 279786", text);
            Assert.Contains("1080P", text);
            Assert.Contains("1920×1080", text);
            Assert.Contains("29.97", text);
            Assert.Contains("AAC", text);
            Assert.Contains("Subtitles · 2", text);
            Assert.Contains("AI", text);
            Assert.Contains("Dubbing · 2", text);
            Assert.Contains("default", text);
            Assert.Contains("00:00", text);
            Assert.Contains("01:00", text);
            Assert.Contains("01:45 – 02:12", text);
            Assert.DoesNotContain("cdn.test", text);
            var withUrls = string.Join("", TuiApp.InfoLines(Sample("short"), false, true, 100).Select(Plain));
            Assert.Contains("https://cdn.test/" + new string('v', 300), withUrls.Replace("\n", ""));
        }
        finally
        {
            UiText.English = previous;
        }
    }

    [Theory]
    [InlineData(false, "无水印")]
    [InlineData(true, "no watermark")]
    public void OnlyConfirmedStreamsAreLabelledUnwatermarked(bool english, string label)
    {
        var previous = UiText.English;
        try
        {
            UiText.English = english;
            var data = Sample("short");
            Assert.DoesNotContain(TuiApp.InfoLines(data, false, false, 100), line => line.Contains(label));
            Assert.DoesNotContain(label, Program.DescribeVideo(data.Tracks.VideoTracks[0], 754), StringComparison.OrdinalIgnoreCase);

            data.Tracks.VideoTracks[0].unwatermarked = true;
            Assert.Contains(TuiApp.InfoLines(data, false, false, 100), line => line.Contains($"1080P 高清 · {label}") || line.Contains($"1080P · {label}"));
            Assert.EndsWith($"[{label}]", Program.DescribeVideo(data.Tracks.VideoTracks[0], 754), StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            UiText.English = previous;
        }
    }

    [Fact]
    public void MissingSubtitlesAreReported()
    {
        var data = Sample("") with { Subtitles = null };
        Assert.Contains(TuiApp.InfoLines(data, false, false, 100), line => line.Contains(UiText.T("读取失败", "Couldn't load")));
    }
}
