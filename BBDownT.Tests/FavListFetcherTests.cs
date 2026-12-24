using System.Text.Json.Nodes;
using BBDownT.Core.Entity;
using BBDownT.Core.Fetcher;
using static BBDownT.Core.Entity.Entity;

namespace BBDownT.Tests;

public class FavListFetcherTests
{
    [Fact]
    public async Task Pagination_PreservesOrderFilteringDuplicatesAndMultiPageMetadata()
    {
        var responses = new Queue<string>([
            Response(41, Media(1), Media(99, attr: 1)),
            Response(41, Media(1), Media(2, pageCount: 2)),
            Response(41, Media(3))
        ]);
        var calls = new List<string>();
        var result = await FavListFetcher.FetchAsync("favId:42:7", url =>
        {
            calls.Add(url);
            return Task.FromResult(responses.Dequeue());
        }, aid =>
        {
            calls.Add("video:" + aid);
            return Task.FromResult(new VInfo
            {
                Title = "Video",
                Desc = "Video description",
                Pic = "multi-cover.jpg",
                PubTime = 120,
                PagesInfo = [
                    new Page(1, aid, "201", "", "First", 11, 120, "", "", "Author", "7"),
                    new Page(2, aid, "202", "", "Second", 12, 120, "", "", "Author", "7")
                ]
            });
        }, NoBangumi);

        Assert.Empty(responses);
        Assert.Equal(new[] { Url(1), Url(2), Url(3), "video:2" }, calls);
        Assert.Equal("Favorites", result.Title);
        Assert.Equal("Introduction", result.Desc);
        Assert.Equal("", result.Pic);
        Assert.Equal(100, result.PubTime);
        Assert.False(result.IsBangumi);
        Assert.Equal(new[] { "1", "2", "2", "3" }, result.PagesInfo.Select(page => page.aid));
        Assert.Equal(new[] { 1, 2, 3, 4 }, result.PagesInfo.Select(page => page.index));
        Assert.Equal(new[] { "Video 1", "Video 2_P1_First", "Video 2_P2_Second", "Video 3" },
            result.PagesInfo.Select(page => page.title));
        var multi = result.PagesInfo[1];
        Assert.Equal("201", multi.cid);
        Assert.Equal("multi-cover.jpg", multi.cover);
        Assert.Equal("Media description 2", multi.desc);
        Assert.Equal("Author", multi.ownerName);
        Assert.Equal("7", multi.ownerMid);
        Assert.Equal(11, multi.dur);
        Assert.Equal(120, multi.pubTime);
        var last = result.PagesInfo[^1];
        Assert.Equal("cover3.jpg", last.cover);
        Assert.Equal("Media description 3", last.desc);
        Assert.Equal("Uploader", last.ownerName);
        Assert.Equal("8", last.ownerMid);
        Assert.Equal(130, last.pubTime);
    }

    [Fact]
    public async Task DefaultFolder_IsResolvedBeforeReadingItsMedia()
    {
        var responses = new Queue<string>([
            """{"data":{"list":[{"id":42},{"id":43}]}}""",
            Response(0)
        ]);
        var calls = new List<string>();

        var result = await FavListFetcher.FetchAsync("favId::7", url =>
        {
            calls.Add(url);
            return Task.FromResult(responses.Dequeue());
        }, NoVideo, NoBangumi);

        Assert.Equal(new[] {
            "https://api.bilibili.com/x/v3/fav/folder/created/list-all?up_mid=7", Url(1)
        }, calls);
        Assert.Empty(result.PagesInfo);
    }

    [Theory]
    [InlineData("""{"code":0,"data":null}""")]
    [InlineData("""{"code":0,"data":{"list":[]}}""")]
    public async Task UserWithoutPublicFavorites_IsReportedAsSuch(string response)
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => FavListFetcher.FetchAsync("favId::7",
            _ => Task.FromResult(response), NoVideo, NoBangumi));

        Assert.Equal("该用户没有公开的收藏夹", error.Message);
    }

    [Fact]
    public async Task BangumiEntries_AddTheFavoritedEpisodesInFolderOrder()
    {
        var calls = new List<string>();
        var unknown = Bangumi(50);
        unknown["type"] = 12;

        var result = await FavListFetcher.FetchAsync("favId:42:7",
            _ => Task.FromResult(Response(7, Media(1), Bangumi(12), unknown, Media(2), Bangumi(11), Bangumi(12), Bangumi(21))),
            NoVideo, id => FetchSeason(id, calls));

        Assert.Equal(["ep:12", "ep:21"], calls);
        Assert.Equal([1, 2, 3, 4, 5], result.PagesInfo.Select(page => page.index));
        Assert.Equal(["", "12", "", "11", "21"], result.PagesInfo.Select(page => page.epid));
        Assert.Equal(["1", "1012", "2", "1011", "1021"], result.PagesInfo.Select(page => page.aid));
        Assert.Equal(["Video 1", "Season 2 Second", "Video 2", "Season 1 First", "Season[Extras] PV Trailer"],
            result.PagesInfo.Select(page => page.title));
        var episode = result.PagesInfo[1];
        Assert.Equal("2012", episode.cid);
        Assert.Equal("cover12.jpg", episode.cover);
        Assert.Equal("Media description 12", episode.desc);
        Assert.Equal(1012, episode.pubTime);
        Assert.False(result.IsBangumi);
    }

    [Fact]
    public async Task BangumiTitle_DoesNotRepeatTheSeasonTitle()
    {
        var result = await FavListFetcher.FetchAsync("favId:42:7", _ => Task.FromResult(Response(1, Bangumi(11))), NoVideo,
            _ => Task.FromResult(new VInfo
            {
                Title = "Movie",
                Desc = "",
                Pic = "",
                PubTime = 0,
                PagesInfo = [new Page(1, "1011", "2011", "11", "Movie", 0, 0)]
            }));

        Assert.Equal("Movie", Assert.Single(result.PagesInfo).title);
    }

    [Fact]
    public async Task BangumiCancellation_StopsTheFolder()
    {
        await Assert.ThrowsAsync<OperationCanceledException>(() => FavListFetcher.FetchAsync("favId:42:7",
            _ => Task.FromResult(Response(2, Bangumi(11), Media(1))), NoVideo, _ => throw new OperationCanceledException()));
    }

    [Theory]
    [InlineData("""{"code":-404,"message":"啥都木有"}""", "啥都木有")]
    [InlineData(null, "请求超时")]
    [InlineData("season", "")]
    public async Task UnavailableBangumi_IsSkippedWithANoticeAndKeepsTheRest(string? response, string reason)
    {
        var bangumi = Bangumi(9);
        var console = Console.Out;
        using var output = new StringWriter();
        Console.SetOut(output);
        try
        {
            var result = await FavListFetcher.FetchAsync("favId:42:7",
                _ => Task.FromResult(Response(4, Media(1), bangumi, Bangumi(11), Media(3))), NoVideo,
                id => id != "ep:9" || response == "season" ? FetchSeason(id, [])
                    : response is null ? throw new TaskCanceledException("timeout", new TimeoutException())
                    : BangumiInfoFetcher.FetchAsync(id, _ => Task.FromResult(response)));

            Assert.Equal(["1", "1011", "3"], result.PagesInfo.Select(page => page.aid));
            Assert.Equal([1, 2, 3], result.PagesInfo.Select(page => page.index));
        }
        finally
        {
            Console.SetOut(console);
        }

        Assert.Contains("无法获取收藏夹中的番剧，已跳过：Video 9", output.ToString());
        Assert.Contains(reason, output.ToString());
    }

    [Fact]
    public async Task LaterPageFailure_DoesNotStartVideoExpansion()
    {
        var requests = 0;
        var expected = new InvalidOperationException("fixture failure");

        var actual = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            FavListFetcher.FetchAsync("favId:42:7", _ =>
            {
                if (++requests == 2) throw expected;
                return Task.FromResult(Response(21, Media(2, pageCount: 2)));
            }, _ => throw new InvalidOperationException("Video expansion must wait for pagination"), NoBangumi));

        Assert.Same(expected, actual);
        Assert.Equal(2, requests);
    }

    private static Task<VInfo> NoVideo(string id) => throw new InvalidOperationException("No video expansion expected");

    private static Task<VInfo> NoBangumi(string id) => throw new InvalidOperationException("No bangumi request expected");

    private static Task<VInfo> FetchSeason(string id, List<string> calls)
    {
        calls.Add(id);
        return BangumiInfoFetcher.FetchAsync(id, _ => Task.FromResult(new JsonObject
        {
            ["result"] = new JsonObject
            {
                ["title"] = "Season",
                ["evaluate"] = "Season description",
                ["cover"] = "season.jpg",
                ["publish"] = new JsonObject { ["pub_time"] = "2024-01-01 08:00:00" },
                ["episodes"] = new JsonArray(Episode(11, "1", "First"), Episode(12, "2", "Second")),
                ["section"] = new JsonArray(new JsonObject
                {
                    ["title"] = "Extras",
                    ["episodes"] = new JsonArray(Episode(21, "PV", "Trailer"))
                })
            }
        }.ToJsonString()));
    }

    private static JsonObject Episode(int id, string title, string longTitle) => new()
    {
        ["id"] = id,
        ["aid"] = 1000 + id,
        ["cid"] = 2000 + id,
        ["title"] = title,
        ["long_title"] = longTitle,
        ["pub_time"] = 1000 + id
    };

    private static JsonObject Bangumi(int id)
    {
        var media = Media(id);
        media["type"] = 24;
        media["ugc"] = null;
        media["ogv"] = new JsonObject { ["type_name"] = "番剧", ["season_id"] = 7 };
        return media;
    }

    private static string Url(int page) =>
        $"https://api.bilibili.com/x/v3/fav/resource/list?media_id=42&pn={page}&ps=20&order=mtime&type=2&tid=0&platform=web";

    private static string Response(int count, params JsonNode[] medias) => new JsonObject
    {
        ["data"] = new JsonObject
        {
            ["info"] = new JsonObject
            {
                ["media_count"] = count,
                ["title"] = " Favorites ",
                ["intro"] = " Introduction ",
                ["ctime"] = 100,
                ["upper"] = new JsonObject { ["name"] = "Owner" }
            },
            ["medias"] = new JsonArray(medias)
        }
    }.ToJsonString();

    private static JsonObject Media(int id, int pageCount = 1, int attr = 0) => new()
    {
        ["id"] = id,
        ["attr"] = attr,
        ["page"] = pageCount,
        ["title"] = $"Video {id}",
        ["intro"] = $"Media description {id}",
        ["ugc"] = new JsonObject { ["first_cid"] = id * 100 },
        ["duration"] = 10,
        ["pubtime"] = 130,
        ["cover"] = $"cover{id}.jpg",
        ["upper"] = new JsonObject { ["name"] = "Uploader", ["mid"] = 8 }
    };
}
