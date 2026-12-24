using BBDownT.Core.Fetcher;

namespace BBDownT.Tests;

public class NormalInfoFetcherTests
{
    [Fact]
    public async Task InteractiveVideo_ListsItsBranchesAfterTheFirstPart()
    {
        var responses = new Dictionary<string, string>
        {
            ["https://api.bilibili.com/x/web-interface/view?aid=7"] = """
                {"code":0,"data":{"title":"Game","desc":"","pic":"cover.jpg","owner":{"mid":8,"name":"Uploader"},"pubdate":100,
                "bvid":"BV1","cid":70,"rights":{"is_stein_gate":1},"pages":[{"page":1,"cid":70,"part":"Start","duration":30}]}}
                """,
            ["https://api.bilibili.com/x/player/wbi/v2?cid=70&aid=7"] = """
                {"code":0,"data":{"interaction":{"graph_version":9}}}
                """,
            ["https://api.bilibili.com/x/stein/edgeinfo_v2?graph_version=9&bvid=BV1"] = """
                {"code":0,"data":{"edges":{"questions":[{"choices":[{"cid":71,"option":" Left "},{"cid":72,"option":"Right"}]}]}}}
                """
        };

        var info = await NormalInfoFetcher.FetchAsync("7", url => Task.FromResult(responses[url]));

        Assert.True(info.IsSteinGate);
        Assert.Equal([(1, "70", "Start"), (2, "71", "Left"), (3, "72", "Right")],
            info.PagesInfo.Select(page => (page.index, page.cid, page.title)));
    }
}
