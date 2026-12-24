using BBDownT.Core.Entity;
using BBDownT.Core.Util;
using System.Text.Json;
using System.Text.RegularExpressions;
using static BBDownT.Core.Entity.Entity;
using static BBDownT.Core.Logger;
using static BBDownT.Core.Util.HTTPUtil;
using static BBDownT.Core.Util.JsonFields;
using static BBDownT.Core.UiText;

namespace BBDownT.Core.Fetcher;

public partial class NormalInfoFetcher : IFetcher
{
    internal const int MaxBranchRequests = 100;

    public Task<VInfo> FetchAsync(string id) => FetchAsync(id, GetWebSourceAsync);

    internal static async Task<VInfo> FetchAsync(string id, Func<string, Task<string>> fetch)
    {
        string api = $"https://api.bilibili.com/x/web-interface/view?aid={id}";
        string json = await fetch(api);
        using var infoJson = JsonDocument.Parse(json);
        var data = BilibiliApi.ReadPayload(infoJson.RootElement, T("获取视频信息", "Fetching video info"));
        string title = data.GetProperty("title").ToString();
        string desc = data.GetProperty("desc").ToString();
        string pic = data.GetProperty("pic").ToString();
        var owner = data.GetProperty("owner");
        string ownerMid = owner.GetProperty("mid").ToString();
        string ownerName = owner.GetProperty("name").ToString();
        long pubTime = data.GetProperty("pubdate").GetInt64();
        bool bangumi = false;
        var bvid = data.GetProperty("bvid").ToString();
        var cid = data.GetProperty("cid").GetInt64();

        // 互动视频 1:是 0:否
        var isSteinGate = data.GetProperty("rights").GetProperty("is_stein_gate").GetInt16();

        Page CreatePage(int index, string pageCid, string part, int duration) => new(index,
            id,
            pageCid,
            "", //epid
            part.Trim(),
            duration,
            pubTime, //分p视频没有发布时间
            "",
            "",
            ownerName,
            ownerMid);

        // 分p信息
        var pages = data.GetProperty("pages").EnumerateArray().ToList();
        var pagesInfo = pages.Select(page => CreatePage(page.GetProperty("page").GetInt32(),
            page.GetProperty("cid").ToString(),
            page.GetProperty("part").ToString(),
            page.GetProperty("duration").GetInt32())).ToList();

        if (isSteinGate == 1) // 互动视频获取分P信息
        {
            using var playerJson = JsonDocument.Parse(await fetch($"https://api.bilibili.com/x/player/wbi/v2?cid={cid}&aid={id}"));
            var player = BilibiliApi.ReadPayload(playerJson.RootElement, T("获取互动视频分支", "Fetching interactive video branches"));

            if (!TryGet(player, "interaction", JsonValueKind.Object, out var interaction))
                throw new Exception(T("互动视频获取分P信息失败", "Couldn't fetch parts for the interactive video"));

            var graphVersion = interaction.GetProperty("graph_version").GetInt64();
            var edgeInfoApi = $"https://api.bilibili.com/x/stein/edgeinfo_v2?graph_version={graphVersion}&bvid={bvid}";
            var index = 2; // 互动视频分P索引从2开始
            foreach (var (branchCid, option) in await FetchBranchesAsync(edgeInfoApi, pagesInfo.Select(p => p.cid), fetch))
                pagesInfo.Add(CreatePage(index++, branchCid, option, 0));
        }

        if (data.TryGetProperty("redirect_url", out var redirect) && redirect.ValueKind == JsonValueKind.String
            && redirect.GetString() is { } redirectUrl && redirectUrl.Contains("bangumi"))
        {
            bangumi = true;
            string epId = EpIdRegex().Match(redirectUrl).Groups[1].Value;
            //番剧内容通常不会有分P，如果有分P则不需要epId参数
            if (pages.Count == 1)
            {
                pagesInfo.ForEach(p => p.epid = epId);
            }
        }

        var info = new VInfo
        {
            Title = title.Trim(),
            Desc = desc.Trim(),
            Pic = pic,
            PubTime = pubTime,
            PagesInfo = pagesInfo,
            IsBangumi = bangumi,
            IsSteinGate = isSteinGate == 1
        };

        return info;
    }

    private static async Task<List<(string Cid, string Option)>> FetchBranchesAsync(
        string edgeInfoApi, IEnumerable<string> listedCids, Func<string, Task<string>> fetch)
    {
        var branches = new List<(string Cid, string Option)>();
        var seenCids = listedCids.ToHashSet();
        var seenEdges = new HashSet<string>();
        var pending = new Queue<string>([edgeInfoApi]);
        for (var requests = 0; pending.TryDequeue(out var api); requests++)
        {
            if (requests == MaxBranchRequests)
            {
                LogWarn(T("互动视频分支过多，仅列出已找到的部分", "Too many interactive video branches; listing only those found"));
                break;
            }
            try
            {
                using var document = JsonDocument.Parse(await fetch(api));
                var data = BilibiliApi.ReadPayload(document.RootElement, T("获取互动视频分支", "Fetching interactive video branches"));
                seenEdges.Add(ReadText(data, "edge_id"));
                if (!TryGet(data.GetProperty("edges"), "questions", JsonValueKind.Array, out var questions)) continue;
                var choices = questions.EnumerateArray().SelectMany(question => question.GetProperty("choices").EnumerateArray());
                foreach (var choice in choices)
                {
                    var cid = choice.GetProperty("cid").ToString();
                    if (seenCids.Add(cid)) branches.Add((cid, choice.GetProperty("option").ToString()));
                    var edgeId = ReadText(choice, "id");
                    if (edgeId.Length > 0 && seenEdges.Add(edgeId)) pending.Enqueue($"{edgeInfoApi}&edge_id={edgeId}");
                }
            }
            catch (Exception error) when (requests > 0)
            {
                LogWarn(T($"互动视频分支不完整，仅列出已找到的部分：{ErrorText.Describe(error)}",
                    $"Interactive video branches are incomplete; listing only those found: {ErrorText.Describe(error)}"));
                break;
            }
        }
        return branches;
    }

    [GeneratedRegex("ep(\\d+)")]
    private static partial Regex EpIdRegex();
}
