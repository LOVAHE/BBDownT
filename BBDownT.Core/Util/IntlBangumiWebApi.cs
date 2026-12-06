using System.Globalization;
using System.Text.Json;
using BBDownT.Core.Entity;
using static BBDownT.Core.Entity.Entity;
using static BBDownT.Core.UiText;

namespace BBDownT.Core.Util;

internal static class IntlBangumiWebApi
{
    internal static async Task<VInfo> FetchInfoAsync(
        string seasonId, string? episodeId, Func<string, Task<string>> fetch)
    {
        var seasonData = ReadData(await fetch(BuildUrl(
            "v2/ogv/play/season_info", $"season_id={Uri.EscapeDataString(seasonId)}")));
        if (!seasonData.TryGetProperty("season", out var season) || season.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException(T("国际站未返回番剧资料", "The international site returned no bangumi details"));

        var episodeData = ReadData(await fetch(BuildUrl(
            "v2/ogv/play/episodes", $"season_id={Uri.EscapeDataString(seasonId)}")));
        if (!episodeData.TryGetProperty("sections", out var sections) || sections.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException(T("国际站未返回分集列表", "The international site returned no episode list"));

        List<Page> pages = [];
        HashSet<string> seen = [];
        foreach (var section in sections.EnumerateArray())
        {
            if (!section.TryGetProperty("episodes", out var episodes) || episodes.ValueKind != JsonValueKind.Array)
                continue;
            foreach (var episode in episodes.EnumerateArray())
            {
                var epId = ReadText(episode, "episode_id");
                if (epId.Length == 0 || !epId.All(char.IsAsciiDigit) || !seen.Add(epId)) continue;
                var title = ReadText(episode, "title_display");
                if (title.Length == 0)
                    title = (ReadText(episode, "short_title_display") + " " + ReadText(episode, "long_title_display")).Trim();
                var pubTime = PublishTime.Parse(ReadText(episode, "publish_time"));

                // WEB episodes have no domestic AID/CID. Keep those absent;
                // Page.DownloadId supplies a separate, namespaced cache key.
                pages.Add(new Page(pages.Count + 1, "", "", epId, title, 0, pubTime,
                    ReadText(episode, "cover")));
            }
        }
        if (pages.Count == 0) throw new InvalidDataException(T("国际站没有可用分集", "No episodes are available on the international site"));

        if (string.IsNullOrEmpty(episodeId))
        {
            episodeId = season.TryGetProperty("first_episode", out var first)
                && first.ValueKind == JsonValueKind.Object ? ReadText(first, "episode_id") : "";
            if (!pages.Any(page => page.epid == episodeId)) episodeId = pages[0].epid;
        }
        var selected = pages.Find(page => page.epid == episodeId)
            ?? throw new InvalidDataException(T("指定的国际站分集不在此番剧中", "The requested episode is not part of this bangumi"));

        var cover = ReadText(season, "horizontal_cover");
        if (cover.Length == 0) cover = ReadText(season, "vertical_cover");
        return new VInfo
        {
            IntlSeasonId = seasonId,
            Title = ReadText(season, "title").Trim(),
            Desc = ReadText(season, "description").Trim(),
            Pic = cover,
            PubTime = 0,
            IsBangumi = true,
            IsBangumiEnd = season.TryGetProperty("is_finished", out var finished) && finished.ValueKind == JsonValueKind.True,
            Index = selected.index.ToString(CultureInfo.InvariantCulture),
            PagesInfo = pages
        };
    }

    internal static Task<string> GetPlayJsonAsync(string episodeId, string quality, Func<string, Task<string>> fetch)
        => fetch(BuildUrl("playurl", $"ep_id={Uri.EscapeDataString(episodeId)}&qn={(quality == "0" ? "64" : Uri.EscapeDataString(quality))}&type=0&device=wap&tf=0"));

    private static string BuildUrl(string route, string query)
        => $"https://{IntlGateway.Host("api.bilibili.tv")}/intl/gateway/web/{route}?{query}&s_locale=en_US&platform=web"
            + (Config.TOKEN.Length == 0 ? "" : $"&access_key={Uri.EscapeDataString(Config.TOKEN)}");

    private static JsonElement ReadData(string json)
    {
        using var document = JsonDocument.Parse(json);
        EnsureSuccess(document.RootElement);
        if (!document.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException(T("国际站接口未返回有效数据", "The international API returned no valid data"));
        return data.Clone();
    }

    internal static void EnsureSuccess(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException(T("国际站接口返回了无效数据", "The international API returned invalid data"));
        if (!root.TryGetProperty("code", out var codeNode)) return;
        if (!int.TryParse(codeNode.ToString(), out var code))
            throw new InvalidDataException(T("国际站接口返回了无效状态码", "The international API returned an invalid status code"));
        if (code == 0) return;

        if (ErrorDescription(code) is { } knownMessage) throw IntlApiException.FromCode(code, knownMessage);
        var error = T("国际站请求失败", "International request failed") + (ReadText(root, "message") is { Length: > 0 } detail && detail != code.ToString()
            ? T($"：{detail}", $": {detail}") : "") + T($"（错误码 {code}）", $" (code {code})");
        throw new BilibiliApiException(error, code);
    }

    internal static void EnsurePlaybackSuccess(JsonElement root)
    {
        EnsureSuccess(root);
        if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object
            || !data.TryGetProperty("video_info", out var video) || video.ValueKind == JsonValueKind.Object)
            return;
        if (data.TryGetProperty("dialog", out var dialog) && dialog.ValueKind == JsonValueKind.Object
            && ReadText(dialog, "action") == "2" && ReadText(dialog, "type") == "3")
            throw IntlApiException.RegionRestricted();
        throw new InvalidDataException(T("国际站 App 未返回可用音视频流，请检查内容权限", "The international app returned no playable streams. Check that you have access to this content"));
    }

    internal static string? ErrorDescription(int code)
        => code switch
        {
            10004001 or 10015001 => T("国际站版权地区限制，当前网络出口无法播放该内容", "This content is region-locked on the international site and can't be played from your current network"),
            10004004 or 10004006 => T("该国际站视频需要 Premium 会员权限", "This international video requires Premium"),
            10004005 or -101 => T("该国际站视频需要登录，请通过 -c 提供国际站 Cookie", "This international video requires login. Provide an international cookie with -c"),
            10023006 => T("国际站缺少设备凭证，请通过 -c 提供完整的国际站 Cookie", "The international site is missing device credentials. Provide the full international cookie with -c"),
            10023014 => T("当前内容仅在国际版 App 提供", "This content is only available in the international (Bstation) app"),
            10015002 => T("国际站请求失败：访问权限不足", "International request failed: access denied"),
            -404 or 10004003 or 10015404 => T("国际站番剧或分集不存在", "The bangumi or episode doesn't exist on the international site"),
            _ => null
        };

    private static string ReadText(JsonElement node, string property)
        => node.TryGetProperty(property, out var value) && value.ValueKind != JsonValueKind.Null ? value.ToString() : "";
}

internal sealed class IntlApiException : InvalidOperationException
{
    private IntlApiException(string description, int? code)
        : base(description + (code is null ? "" : T($"（错误码 {code}）", $" (code {code})"))) { }

    internal static IntlApiException FromCode(int code, string description) => new(description, code);

    internal static IntlApiException RegionRestricted()
        => new(T("国际站版权地区限制，当前网络出口无法播放该内容", "This content is region-locked on the international site and can't be played from your current network"), null);
}
