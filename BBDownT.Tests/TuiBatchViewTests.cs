using System.Text.RegularExpressions;
using static BBDownT.Core.Entity.Entity;

namespace BBDownT.Tests;

public class TuiBatchViewTests
{
    private static List<TuiApp.ItemState> States(int count) =>
        Enumerable.Range(1, count)
            .Select(i => new TuiApp.ItemState(new Page(i, $"{100 + i}", $"{200 + i}", "", $"视频 {i}", 60, 0)))
            .ToList();

    private static string Plain(IEnumerable<string> lines) =>
        string.Join("\n", lines.Select(line => Regex.Replace(line.Replace("[[", "\u0001").Replace("]]", "\u0002"), @"\[[^\]]*\]", "")
            .Replace("\u0001", "[").Replace("\u0002", "]")));

    [Fact]
    public void ListView_CollapsesFinishedItemsAndKeepsFailures()
    {
        var states = States(10);
        states[0].Status = TuiApp.ItemStatus.Done;
        states[0].Size = 1024 * 1024;
        states[1].Status = TuiApp.ItemStatus.Exists;
        states[2].Status = TuiApp.ItemStatus.Failed;
        states[2].Error = "需要大会员";
        states[3].Status = TuiApp.ItemStatus.Running;

        var view = Plain(TuiApp.BatchLines("示例合集", "1080P 高清 HEVC", states, true, "个视频", 0.5, 2 * 1024 * 1024));

        Assert.Contains("已完成 2 个", view);
        Assert.Contains("✗ 视频 3  需要大会员", view);
        Assert.Contains("↓ 4  视频 4", view);
        Assert.Contains("50%", view);
        Assert.Contains("还有 6 个", view);
        Assert.Contains("3 / 10", view);
        Assert.DoesNotContain("视频 5", view);
    }

    [Fact]
    public void MultiPartView_ListsEveryPartWithItsState()
    {
        var states = States(3);
        states[0].Status = TuiApp.ItemStatus.Done;
        states[0].Size = 1024 * 1024;
        states[1].Status = TuiApp.ItemStatus.Running;

        var view = Plain(TuiApp.BatchLines("合集标题", "480P 清晰 HEVC", states, false, "P", 0.25, 0));

        Assert.Contains("✓ P1  视频 1  1.0 MB", view);
        Assert.Contains("↓ P2  视频 2", view);
        Assert.Contains("○ P3  视频 3", view);
        Assert.Contains("第 2 / 3 个", view);
        Assert.Contains("连接中", view);
    }
}
