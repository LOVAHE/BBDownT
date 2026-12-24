using System.Text.Json;
using BBDownT.Core;
using BBDownT.Core.Entity;
using BBDownT.Core.Fetcher;
using BBDownT.Core.Util;

namespace BBDownT.Tests;

public class NormalInfoFetcherTests
{
    private const string EdgeApi = "https://api.bilibili.com/x/stein/edgeinfo_v2?graph_version=9&bvid=BV1";

    [Fact]
    public async Task InteractiveVideo_ListsItsBranchesAfterTheFirstPart()
    {
        var (info, requests) = await FetchGraphAsync(_ => Node(1, (1, 71, " Left "), (1, 72, "Right")));

        Assert.True(info.IsSteinGate);
        Assert.Equal([(1, "70", "Start"), (2, "71", "Left"), (3, "72", "Right")], Parts(info));
        Assert.Equal([EdgeApi], requests);
    }

    [Fact]
    public async Task InteractiveVideo_WalksEveryEdgeOnceBreadthFirst()
    {
        var problems = Logger.CaptureProblems();
        var graph = new Dictionary<string, string>
        {
            [EdgeApi] = Node(1, (11, 71, "Left"), (12, 72, "Right")),
            [Edge(11)] = Node(11, (13, 73, "Deep"), (14, 72, "Shared")),
            [Edge(12)] = Node(12, (1, 70, "Restart"), (11, 71, "Back"), (15, 74, "Last")),
            [Edge(13)] = """{"code":0,"data":{"edge_id":13,"is_leaf":1,"edges":{"skin":{}}}}""",
            [Edge(14)] = Node(14),
            [Edge(15)] = Node(15, (12, 72, "Loop"))
        };

        var (info, requests) = await FetchGraphAsync(url => graph[url]);

        Assert.Equal([(1, "70", "Start"), (2, "71", "Left"), (3, "72", "Right"), (4, "73", "Deep"), (5, "74", "Last")], Parts(info));
        Assert.Equal([EdgeApi, Edge(11), Edge(12), Edge(13), Edge(14), Edge(15)], requests);
        Assert.Null(problems.Warning);
    }

    [Fact]
    public async Task InteractiveVideo_StopsAtTheRequestLimitAndKeepsWhatWasFound()
    {
        var problems = Logger.CaptureProblems();
        var next = 100;

        var (info, requests) = await FetchGraphAsync(_ => Node(next, (++next, next, "Next")));

        Assert.Equal(NormalInfoFetcher.MaxBranchRequests, requests.Count);
        Assert.Equal(NormalInfoFetcher.MaxBranchRequests + 1, info.PagesInfo.Count);
        Assert.Contains("分支过多", problems.Warning);
    }

    [Fact]
    public async Task InteractiveVideo_FailedDeeperRequestKeepsWhatWasFound()
    {
        var problems = Logger.CaptureProblems();

        var (info, requests) = await FetchGraphAsync(url => url == EdgeApi
            ? Node(1, (11, 71, "Left"), (12, 72, "Right"))
            : """{"code":-412,"message":"blocked"}""");

        Assert.Equal([(1, "70", "Start"), (2, "71", "Left"), (3, "72", "Right")], Parts(info));
        Assert.Equal([EdgeApi, Edge(11)], requests);
        Assert.Contains("-412", problems.Warning);
    }

    [Fact]
    public async Task InteractiveVideo_FailedFirstRequestIsReported()
    {
        var error = await Assert.ThrowsAsync<BilibiliApiException>(
            () => FetchGraphAsync(_ => """{"code":-404,"message":"missing"}"""));

        Assert.Equal(-404, error.Code);
    }

    private static string Edge(int id) => $"{EdgeApi}&edge_id={id}";

    private static string Node(int edgeId, params (int Id, int Cid, string Option)[] choices)
        => JsonSerializer.Serialize(new
        {
            code = 0,
            data = new
            {
                edge_id = edgeId,
                edges = new
                {
                    questions = new[]
                    {
                        new { choices = choices.Select(choice => new { id = choice.Id, cid = choice.Cid, option = choice.Option }) }
                    }
                }
            }
        });

    private static IEnumerable<(int, string, string)> Parts(VInfo info)
        => info.PagesInfo.Select(page => (page.index, page.cid, page.title));

    private static async Task<(VInfo Info, List<string> EdgeRequests)> FetchGraphAsync(Func<string, string> readEdge)
    {
        var requests = new List<string>();
        var responses = new Dictionary<string, string>
        {
            ["https://api.bilibili.com/x/web-interface/view?aid=7"] = """
                {"code":0,"data":{"title":"Game","desc":"","pic":"cover.jpg","owner":{"mid":8,"name":"Uploader"},"pubdate":100,
                "bvid":"BV1","cid":70,"rights":{"is_stein_gate":1},"pages":[{"page":1,"cid":70,"part":"Start","duration":30}]}}
                """,
            ["https://api.bilibili.com/x/player/wbi/v2?cid=70&aid=7"] = """
                {"code":0,"data":{"interaction":{"graph_version":9}}}
                """
        };

        var info = await NormalInfoFetcher.FetchAsync("7", url =>
        {
            if (responses.TryGetValue(url, out var response)) return Task.FromResult(response);
            requests.Add(url);
            return Task.FromResult(readEdge(url));
        });
        return (info, requests);
    }
}
