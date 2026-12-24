using System.Collections.Concurrent;
using BBDownT.Core;
using BBDownT.Core.Protobuf;

namespace BBDownT.Tests;

public class DanmakuSupplementTests
{
    private const string Known = "<d p=\"1.00000,1,25,16777215,9,0,aa,11,1\">一</d><d p=\"2.00000,1,25,16777215,9,0,bb,12,1\">二</d>";

    [Theory]
    [InlineData("<maxlimit>3</maxlimit>")]
    [InlineData("")]
    public async Task CompleteOrUnlimitedFile_IsLeftUntouched(string limit)
    {
        using var files = new MediaTestDirectory();
        var xml = $"<i>{limit}{Known}</i>";
        var path = files.Write("danmaku.xml", xml);

        await DanmakuSupplement.ApplyAsync(path, "7", 400, (_, _) => throw new Exception("Must not run"));

        Assert.Equal(xml, File.ReadAllText(path));
    }

    [Fact]
    public async Task TruncatedFile_GainsOnlyMissingEntriesFromEverySegment()
    {
        using var files = new MediaTestDirectory();
        var path = files.Write("danmaku.xml", $"<i><maxlimit>2</maxlimit>{Known}</i>");
        var requested = new ConcurrentBag<(string, int)>();

        await DanmakuSupplement.ApplyAsync(path, "7", 721, (cid, segment) =>
        {
            requested.Add((cid, segment));
            if (segment == 2) throw new InvalidDataException("broken");
            return Task.FromResult<IEnumerable<DanmakuEntry>>(segment == 1
                ? [Entry(12, 2000, "二"), Entry(13, 1510, "a<b>&\u0001\"c\"")]
                : [Entry(14, 720500, "尾"), Entry(13, 1510, "重复")]);
        });

        Assert.Equal([("7", 1), ("7", 2), ("7", 3)], requested.Order());
        var danmakus = DanmakuUtil.ParseXml(path)!;
        Assert.Equal(["一", "二", "a<b>&\"c\"", "尾"], danmakus.Select(danmaku => danmaku.Content));
        Assert.Equal([1, 2, 1.51, 720.5], danmakus.Select(danmaku => danmaku.Second));
        Assert.Contains("<d p=\"1.51000,5,25,255,1500000000,0,cc,13,10\">", File.ReadAllText(path));
    }

    private static DanmakuEntry Entry(long id, int progress, string content) => new()
    {
        Id = id, Progress = progress, Mode = 5, FontSize = 25, Color = 255, SenderHash = "cc", Content = content,
        SentAt = 1500000000, Weight = 10
    };
}
