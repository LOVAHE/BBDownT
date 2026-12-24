using BBDownT.Core.Entity;
using static BBDownT.Core.Entity.Entity;

namespace BBDownT.Tests;

public class LinkRecognitionTests
{
    [Theory]
    [InlineData("https://www.bilibili.com/video/av170001?p=2", "170001")]
    [InlineData("https://www.bilibili.com/video/BV1xx411c7mD/?share_source=copy_web", "2")]
    [InlineData("https://www.bilibili.com/video/bv1xx411c7mD", "2")]
    [InlineData("HTTPS://m.bilibili.com/video/BV1xx411c7mD", "2")]
    [InlineData("https://www.bilibili.com/cheese/play/ep123?csource=share", "cheese:123")]
    [InlineData("https://www.bilibili.com/cheese/", "cheese:")]
    [InlineData("https://www.bilibili.com/bangumi/play/ep456?from=search", "ep:456")]
    [InlineData("https://www.bilibili.com/medialist/play/42?business=space_collection&business_id=456&desc=1", "listBizId:456")]
    [InlineData("https://www.bilibili.com/medialist/play/42?business=space_series&business_id=456", "seriesBizId:456")]
    [InlineData("https://space.bilibili.com/42/channel/collectiondetail?sid=2045", "listBizId:2045")]
    [InlineData("https://space.bilibili.com/42/channel/seriesdetail?sid=340933&ctype=0", "seriesBizId:340933")]
    [InlineData("https://space.bilibili.com/42/lists/1560264?type=season", "listBizId:1560264")]
    [InlineData("https://space.bilibili.com/42/lists/1560264?type=series", "seriesBizId:1560264")]
    [InlineData("https://space.bilibili.com/42/lists/1560264?type=SERIES", "seriesBizId:1560264")]
    [InlineData("https://space.bilibili.com/42/lists/1560264", "listBizId:1560264")]
    [InlineData("https://space.bilibili.com/42/favlist?fid=456&ftype=create", "favId:456:42")]
    [InlineData("https://space.bilibili.com/42/favlist", "favId::42")]
    [InlineData("https://space.bilibili.com/42", "mid:42")]
    [InlineData("https://space.bilibili.com/42/upload/video?tid=0", "mid:42")]
    [InlineData("https://www.bilibili.com/bangumi/play?ep_id=789&from=search", "ep:789")]
    [InlineData("BV1xx411c7mD", "2")]
    [InlineData("bv1xx411c7mD", "2")]
    [InlineData("av170001", "170001")]
    [InlineData("AV170001", "170001")]
    [InlineData("cheese/ep123", "cheese:123")]
    [InlineData("ep456", "ep:456")]
    public Task KnownInputs_KeepTheirIds(string input, string expected) => AssertId(input, expected);

    [Theory]
    [InlineData("https://www.bilibili.com/list/ml123?oid=2&bvid=BV1xx411c7mD&p=2", "2")]
    [InlineData("https://www.bilibili.com/list/42?sid=456&bvid=BV1xx411c7mD#reply", "2")]
    [InlineData("https://www.bilibili.com/list/watchlater?bvid=BV1xx411c7mD&oid=2", "2")]
    [InlineData("https://www.bilibili.com/list/ml123?spm_id_from=333.999", "favId:123:")]
    [InlineData("https://www.bilibili.com/list/42?sid=456&desc=1", "seriesBizId:456")]
    [InlineData("https://www.bilibili.com/list/42?sid=456#reply", "seriesBizId:456")]
    [InlineData("https://www.bilibili.com/list/42/", "mid:42")]
    [InlineData("https://m.bilibili.com/list/ml123", "favId:123:")]
    [InlineData("https://m.bilibili.com/list/42?bvid=BV1xx411c7mD", "2")]
    public Task ListLinks_OpenTheVideoFolderCollectionOrUploader(string input, string expected) => AssertId(input, expected);

    [Theory]
    [InlineData("https://space.bilibili.com/42/favlist?sid=456", "listBizId:456")]
    [InlineData("https://space.bilibili.com/42/favlist?sid=456&ctype=21#top", "listBizId:456")]
    [InlineData("https://space.bilibili.com/42/favlist?sid=456#top", "listBizId:456")]
    [InlineData("https://space.bilibili.com/42/favlist?fid=456&ftype=collect&ctype=21", "listBizId:456")]
    [InlineData("https://space.bilibili.com/42/favlist?fid=456&ftype=collect&ctype=11", "favId:456:42")]
    [InlineData("https://space.bilibili.com/42/favlist?fid=123&sid=456", "favId:123:42")]
    public Task FavoritesLinkWithOnlyASid_IsACollection(string input, string expected) => AssertId(input, expected);

    [Theory]
    [InlineData("https://www.bilibili.com/list/watchlater")]
    [InlineData("https://www.bilibili.com/list/watchlater?oid=2&p=1")]
    [InlineData("https://www.bilibili.com/list/")]
    [InlineData("https://www.bilibili.com/list/mlabc")]
    [InlineData("https://bilibili.com.evil.test/list/42")]
    [InlineData("not-a-link")]
    public async Task UnsupportedInputs_AreInvalidWithoutAnyRequest(string input)
    {
        var error = await Assert.ThrowsAsync<Exception>(() => BBDownTUtil.GetAvIdAsync(input,
            _ => throw new InvalidOperationException("Must not be fetched")));

        Assert.Equal("输入有误", error.Message);
    }

    [Fact]
    public void ListVideoLink_SelectsThePageInItsQuery()
    {
        var info = new VInfo
        {
            Title = "title", Desc = "", Pic = "", PubTime = 0,
            PagesInfo = [.. Enumerable.Range(1, 3).Select(index => new Page(index, "2", $"{index}", "", "part", 60, 0))]
        };

        Assert.Equal(new[] { "2" }, Program.GetSelectedPages(
            new MyOption { Url = "https://www.bilibili.com/list/ml123?bvid=BV1xx411c7mD&p=2#reply" }, info));
    }

    private static async Task AssertId(string input, string expected)
        => Assert.Equal(expected, await BBDownTUtil.GetAvIdAsync(input, url =>
        {
            Assert.Equal($"https://www.bilibili.com/video/av{expected}/", url);
            return Task.FromResult(url);
        }));
}
