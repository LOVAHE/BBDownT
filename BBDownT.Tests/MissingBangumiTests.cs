using BBDownT.Core.Util;

namespace BBDownT.Tests;

public class MissingBangumiTests
{
    private const string LockedPage =
        "<script>window.__playinfo__={\"plugins\":[{\"name\":\"AreaLimitPanel\",\"config\":{\"is_block\":true}}],\"play_check\":{\"play_detail\":\"PLAY_NONE\"}}</script>";
    private const string OpenPage =
        "<script>window.__playinfo__={\"plugins\":[{\"name\":\"AreaLimitPanel\",\"config\":{\"is_block\":false}}],\"play_check\":{\"play_detail\":\"PLAY_ALL\"}}</script>";

    private static readonly BilibiliApiException NotFound = new("获取番剧信息失败：啥都木有（错误码 -404）", -404);

    [Theory]
    [InlineData(LockedPage, true)]
    [InlineData(OpenPage, false)]
    [InlineData("<title>出错啦! - bilibili.com</title>", false)]
    public void RegionLockIsReadFromThePlayPage(string html, bool locked)
    {
        Assert.Equal(locked, BBDownTUtil.IsRegionLocked(html));
    }

    [Fact]
    public async Task RegionLockedEpisodeSaysSoWithoutSuggestingACourse()
    {
        var error = await BBDownTUtil.DescribeMissingBangumiAsync(NotFound, "https://www.bilibili.com/bangumi/play/ep717525", "717525",
            _ => Task.FromResult(LockedPage));

        Assert.Equal("当前网络所在地区无法观看（错误码 -404）", error.Message);
        Assert.Equal(-404, error.Code);
    }

    [Fact]
    public async Task MissingEpisodePointsToTheCourseFormInsteadOfGuessing()
    {
        var error = await BBDownTUtil.DescribeMissingBangumiAsync(NotFound, "https://www.bilibili.com/bangumi/play/ep422369", "422369",
            _ => Task.FromResult(OpenPage));

        Assert.Contains("找不到这部番剧", error.Message);
        Assert.DoesNotContain("地区限制", error.Message);
        Assert.Contains("cheese/ep422369", error.Message);
    }

    [Fact]
    public async Task UnreadablePageLeavesRegionLockAsAPossibility()
    {
        var error = await BBDownTUtil.DescribeMissingBangumiAsync(NotFound, "https://www.bilibili.com/bangumi/play/ss38433", null,
            _ => Task.FromException<string>(new HttpRequestException("offline")));

        Assert.Contains("地区限制", error.Message);
        Assert.Contains("找不到这部番剧", error.Message);
        Assert.DoesNotContain("cheese", error.Message);
    }
}
