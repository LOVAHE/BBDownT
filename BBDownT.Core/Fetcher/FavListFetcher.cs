using BBDownT.Core.Entity;
using BBDownT.Core.Util;
using System.Text.Json;
using static BBDownT.Core.Entity.Entity;
using static BBDownT.Core.Logger;
using static BBDownT.Core.Util.HTTPUtil;
using static BBDownT.Core.UiText;


namespace BBDownT.Core.Fetcher;

/// <summary>
/// 收藏夹解析
/// https://space.bilibili.com/3/favlist
///
/// </summary>
public class FavListFetcher : IFetcher
{
    public Task<VInfo> FetchAsync(string id) => FetchAsync(
        id,
        url => GetWebSourceAsync(url),
        aid => new NormalInfoFetcher().FetchAsync(aid),
        epId => new BangumiInfoFetcher().FetchAsync(epId));

    internal static async Task<VInfo> FetchAsync(
        string id,
        Func<string, Task<string>> fetch,
        Func<string, Task<VInfo>> fetchVideo,
        Func<string, Task<VInfo>> fetchBangumi)
    {
        id = id[6..];
        var favId = id.Split(':')[0];
        var mid = id.Split(':')[1];
        //查找默认收藏夹
        if (favId == "")
        {
            var favListApi = $"https://api.bilibili.com/x/v3/fav/folder/created/list-all?up_mid={mid}";
            using var folders = JsonDocument.Parse(await fetch(favListApi));
            BilibiliApi.ThrowIfError(folders.RootElement, T("获取收藏夹列表", "Fetching favorites folders"));
            if (!folders.RootElement.TryGetProperty("data", out var folderList) || folderList.ValueKind != JsonValueKind.Object
                || !folderList.TryGetProperty("list", out var list) || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() == 0)
                throw new InvalidOperationException(T("该用户没有公开的收藏夹", "This user has no public favorites"));
            favId = list[0].GetProperty("id").ToString();
        }

        int pageSize = 20;
        int index = 1;
        List<Page> pagesInfo = new();

        var api = $"https://api.bilibili.com/x/v3/fav/resource/list?media_id={favId}&pn=1&ps={pageSize}&order=mtime&type=2&tid=0&platform=web";
        var json = await fetch(api);
        using var infoJson = JsonDocument.Parse(json);
        var data = BilibiliApi.ReadPayload(infoJson.RootElement, T("获取收藏夹内容", "Fetching favorites"));
        int totalCount = data.GetProperty("info").GetProperty("media_count").GetInt32();
        int totalPage = (int)Math.Ceiling((double)totalCount / pageSize);
        var title = data.GetProperty("info").GetProperty("title").GetString()!;
        var intro = data.GetProperty("info").GetProperty("intro").GetString()!;
        long pubTime = data.GetProperty("info").GetProperty("ctime").GetInt64();
        var medias = MediaEntries(data).ToList();

        for (int page = 2; page <= totalPage; page++)
        {
            api = $"https://api.bilibili.com/x/v3/fav/resource/list?media_id={favId}&pn={page}&ps={pageSize}&order=mtime&type=2&tid=0&platform=web";
            json = await fetch(api);
            using var jsonDoc = JsonDocument.Parse(json);
            var pageData = BilibiliApi.ReadPayload(jsonDoc.RootElement, T("获取收藏夹内容", "Fetching favorites"));
            // JsonElement retains its document; clone entries used after this page is disposed.
            medias.AddRange(MediaEntries(pageData).Select(media => media.Clone()));
        }

        List<VInfo> seasons = [];
        foreach (var m in medias)
        {
            //只处理未失效视频
            if (m.GetProperty("attr").GetInt32() != 0) continue;
            if (!m.TryGetProperty("ugc", out var ugc) || ugc.ValueKind != JsonValueKind.Object)
            {
                if (!m.TryGetProperty("type", out var type) || type.GetInt32() != 24) continue;
                var episode = await FindEpisodeAsync(m.GetProperty("id").ToString(), seasons, fetchBangumi);
                if (episode is null)
                {
                    var skipped = m.GetProperty("title").ToString();
                    LogWarn(T($"无法获取收藏夹中的番剧，已跳过：{skipped}", $"Couldn't fetch bangumi in favorites, skipped: {skipped}"));
                    continue;
                }
                Page p = new(index, episode)
                {
                    cover = m.GetProperty("cover").ToString(),
                    desc = m.GetProperty("intro").ToString()
                };
                if (!pagesInfo.Contains(p))
                {
                    pagesInfo.Add(p);
                    index++;
                }
                continue;
            }

            var pageCount = m.GetProperty("page").GetInt32();
            if (pageCount > 1)
            {
                var tmpInfo = await fetchVideo(m.GetProperty("id").ToString());
                foreach (var item in tmpInfo.PagesInfo)
                {
                    Page p = new(index, item)
                    {
                        title = m.GetProperty("title").ToString() + $"_P{item.index}_{item.title}",
                        cover = tmpInfo.Pic,
                        desc = m.GetProperty("intro").ToString()
                    };
                    if (!pagesInfo.Contains(p))
                    {
                        pagesInfo.Add(p);
                        index++;
                    }
                }
            }
            else
            {
                Page p = new(index,
                    m.GetProperty("id").ToString(),
                    ugc.GetProperty("first_cid").ToString(),
                    "", //epid
                    m.GetProperty("title").ToString(),
                    m.GetProperty("duration").GetInt32(),
                    m.GetProperty("pubtime").GetInt64(),
                    m.GetProperty("cover").ToString(),
                    m.GetProperty("intro").ToString(),
                    m.GetProperty("upper").GetProperty("name").ToString(),
                    m.GetProperty("upper").GetProperty("mid").ToString());
                if (!pagesInfo.Contains(p))
                {
                    pagesInfo.Add(p);
                    index++;
                }
            }
        }

        var info = new VInfo
        {
            Title = title.Trim(),
            Desc = intro.Trim(),
            Pic = "",
            PubTime = pubTime,
            PagesInfo = pagesInfo,
            IsBangumi = false
        };

        return info;
    }

    private static async Task<Page?> FindEpisodeAsync(string epId, List<VInfo> seasons, Func<string, Task<VInfo>> fetchBangumi)
    {
        var season = seasons.Find(info => info.PagesInfo.Any(page => page.epid == epId));
        if (season is null)
        {
            try
            {
                season = await fetchBangumi("ep:" + epId);
            }
            catch (Exception error) when (error is not OperationCanceledException || NetworkRetry.IsTransient(error))
            {
                LogWarn(ErrorText.Describe(error));
                return null;
            }
            seasons.Add(season);
        }

        var episode = season.PagesInfo.Find(page => page.epid == epId);
        if (episode is null) return null;
        return new Page(episode.index, episode)
        {
            title = episode.title.StartsWith(season.Title, StringComparison.Ordinal)
                ? episode.title : $"{season.Title} {episode.title}".Trim()
        };
    }

    private static IEnumerable<JsonElement> MediaEntries(JsonElement data)
        => data.TryGetProperty("medias", out var medias) && medias.ValueKind == JsonValueKind.Array
            ? medias.EnumerateArray() : [];
}
