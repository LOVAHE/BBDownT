using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web;
using static BBDownT.Core.Entity.Entity;
using static BBDownT.Core.Logger;
using static BBDownT.Core.Util.HTTPUtil;
using BBDownT.Core.Util;
using static BBDownT.Core.UiText;

namespace BBDownT;

static partial class BBDownTUtil
{
    public static async Task CheckUpdateAsync()
    {
        try
        {
            var current = BBDownTSelfUpdater.CurrentVersion();
            if (current is null) return;
            string redirectUrl = await GetWebLocationAsync(AppHttpClient,
                "https://github.com/LOVAHE/BBDownT/releases/latest",
                sendCookie: false, log: message => LogDebug("{0}", message));
            string latestVer = redirectUrl.Replace("https://github.com/LOVAHE/BBDownT/releases/tag/", "");
            latestVer = latestVer.TrimStart('v', 'V');
            if (IsNewerVersion(current, latestVer))
            {
                Console.Title = T($"发现新版本：{latestVer}", $"New version available: {latestVer}");
                LogColor(T($"发现新版本：{latestVer}", $"New version available: {latestVer}"));
            }
        }
        catch (Exception)
        {
            ;
        }
    }

    internal static bool IsNewerVersion(BBDownTSelfUpdater.ReleaseVersion current, string candidateVersion)
        => BBDownTSelfUpdater.ReleaseVersion.TryParse(candidateVersion, out var candidate) && candidate > current;

    public static Task<string> GetAvIdAsync(string input)
        => GetAvIdAsync(input, GetWebLocationAsync);

    internal static async Task<string> GetAvIdAsync(string input, Func<string, Task<string>> fetchLocation)
    {
        if (IntlBangumiUrl.TryParse(input, out var internationalId)) return internationalId;
        var avid = input;
        if (input.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            input = await ResolveShortLinkAsync(input, fetchLocation);
            if (IntlBangumiUrl.TryParse(input, out internationalId))
            {
                avid = internationalId;
            }
            else if (input.Contains("video/av"))
            {
                avid = AvRegex().Match(input).Groups[1].Value;
            }
            else if (input.ToLower().Contains("video/bv"))
            {
                avid = GetAidByBV(BVRegex().Match(input).Groups[1].Value);
            }
            else if (input.Contains("/cheese/"))
            {
                string epId = "";
                if (input.Contains("/ep"))
                {
                    epId = EpRegex().Match(input).Groups[1].Value;
                }
                else if (input.Contains("/ss"))
                {
                    epId = await GetEpidBySSIdAsync(SsRegex().Match(input).Groups[1].Value);
                }
                avid = $"cheese:{epId}";
            }
            else if (input.Contains("/ep"))
            {
                string epId = EpRegex().Match(input).Groups[1].Value;
                avid = $"ep:{epId}";
            }
            else if (input.Contains("/ss"))
            {
                string epId = await GetEpIdByBangumiSSIdAsync(SsRegex().Match(input).Groups[1].Value);
                avid = $"ep:{epId}";
            }
            else if (input.Contains("/medialist/") && input.Contains("business_id=") && input.Contains("business=space_collection")) // 列表类型是合集
            {
                string bizId = GetQueryString("business_id", input);
                avid = $"listBizId:{bizId}";
            }
            else if (input.Contains("/medialist/") && input.Contains("business_id=") && input.Contains("business=space_series")) // 列表类型是系列
            {
                string bizId = GetQueryString("business_id", input);
                avid = $"seriesBizId:{bizId}";
            }
            else if (input.Contains("/channel/collectiondetail?sid="))
            {
                string bizId = GetQueryString("sid", input);
                avid = $"listBizId:{bizId}";
            }
            else if (input.Contains("/channel/seriesdetail?sid="))
            {
                string bizId = GetQueryString("sid", input);
                avid = $"seriesBizId:{bizId}";
            }
            // 新版个人空间合集/系列链接兼容：
            // 例如：
            //   合集: https://space.bilibili.com/392959666/lists/1560264?type=season
            //   系列: https://space.bilibili.com/392959666/lists/1560264?type=series
            else if (input.Contains("/space.bilibili.com/") && input.Contains("/lists/"))
            {
                var type = GetQueryString("type", input).ToLower();
                // path 最后一个 / 后到 ? 前即为 sid
                var path = input.Split('?', '#')[0];
                var sidPart = path[(path.LastIndexOf('/') + 1)..];

                if (type == "season")
                {
                    avid = $"listBizId:{sidPart}";
                }
                else if (type == "series")
                {
                    avid = $"seriesBizId:{sidPart}";
                }
                else
                {
                    // 未知类型按合集处理，至少不会识别失败
                    avid = $"listBizId:{sidPart}";
                }
            }
            else if (input.Contains("/space.bilibili.com/") && input.Contains("/favlist"))
            {
                string mid = UidRegex().Match(input).Groups[1].Value;
                string fid = GetQueryString("fid", input);
                avid = $"favId:{fid}:{mid}";
            }
            else if (input.Contains("/space.bilibili.com/"))
            {
                string mid = UidRegex().Match(input).Groups[1].Value;
                avid = $"mid:{mid}";
            }
            else if (input.Contains("ep_id="))
            {
                string epId = GetQueryString("ep_id", input);
                avid = $"ep:{epId}";
            }
            else if (BangumiMdRegex().Match(input).Success)
            {
                string mdId = BangumiMdRegex().Match(input).Groups[1].Value;
                string epId = await GetEpIdByMDAsync(mdId);
                avid = $"ep:{epId}";
            }
            else
            {
                if (!IsBilibiliUrl(input)) throw new Exception(T("输入有误", "Invalid input"));
                string web = await GetWebSourceAsync(input);
                Regex regex = StateRegex();
                string json = regex.Match(web).Groups[1].Value;
                using var jDoc = JsonDocument.Parse(json);
                string epId = jDoc.RootElement.GetProperty("epList").EnumerateArray().First().GetProperty("id").ToString();
                avid = $"ep:{epId}";
            }
        }
        else if (input.ToLower().StartsWith("bv"))
        {
            avid = GetAidByBV(input[3..]);
        }
        else if (input.ToLower().StartsWith("av")) // av
        {
            avid = input.ToLower()[2..];
        }
        else if (input.StartsWith("cheese/")) // ^cheese/(ep|ss)\d+ 格式
        {
            string epId = "";
            if (input.Contains("/ep"))
            {
                epId = EpRegex().Match(input).Groups[1].Value;
            }
            else if (input.Contains("/ss"))
            {
                epId = await GetEpidBySSIdAsync(SsRegex().Match(input).Groups[1].Value);
            }
            avid = $"cheese:{epId}";
        }
        else if (input.StartsWith("ep"))
        {
            string epId = input[2..];
            avid = $"ep:{epId}";
        }
        else if (input.StartsWith("ss"))
        {
            string epId = await GetEpIdByBangumiSSIdAsync(input[2..]);
            avid = $"ep:{epId}";
        }
        else if (input.StartsWith("md"))
        {
            string mdId = MdRegex().Match(input).Groups[1].Value;
            string epId = await GetEpIdByMDAsync(mdId);
            avid = $"ep:{epId}";
        }
        else
        {
            throw new Exception(T("输入有误", "Invalid input"));
        }
        return await FixAvidAsync(avid, fetchLocation);
    }

    internal static Task<string> ResolveShortLinkAsync(string input)
        => ResolveShortLinkAsync(input, GetWebLocationAsync);

    internal static async Task<string> ResolveShortLinkAsync(string input, Func<string, Task<string>> fetchLocation)
    {
        if (!IsShortLinkUri(input)) return input;
        string location = await fetchLocation(input);
        if (location == input) throw new Exception(T("无限重定向", "Redirect loop"));
        return location;
    }

    internal static string WithPageQuery(string url, string page)
    {
        int fragmentStart = url.IndexOf('#');
        string fragment = fragmentStart < 0 ? "" : url[fragmentStart..];
        string target = fragmentStart < 0 ? url : url[..fragmentStart];
        int queryStart = target.IndexOf('?');
        string path = queryStart < 0 ? target : target[..queryStart];
        var kept = (queryStart < 0 ? [] : target[(queryStart + 1)..].Split('&'))
            .Where(part => part.Split('=', 2)[0] != "p")
            .Concat(page.Length == 0 ? [] : ["p=" + page])
            .ToArray();
        return path + (kept.Length == 0 ? "" : "?" + string.Join('&', kept)) + fragment;
    }

    internal static bool IsShortLinkUri(string input)
        => Uri.TryCreate(input, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            && uri.UserInfo.Length == 0
            && uri.Host.ToLowerInvariant() is "b23.tv" or "www.b23.tv" or "bili.im" or "www.bili.im" or "bili2233.cn";

    private static readonly string[] BilibiliWebDomains = ["bilibili.com", "bilibili.tv", "biliintl.com", "b23.tv", "bili.im", "bili2233.cn"];

    internal static bool IsBilibiliUrl(string input)
        => Uri.TryCreate(input, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            && uri.UserInfo.Length == 0
            && BilibiliWebDomains.Any(domain => uri.Host.Equals(domain, StringComparison.OrdinalIgnoreCase)
                || uri.Host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase));

    public static string FormatFileSize(double fileSize)
    {
        return fileSize switch
        {
            < 0 => throw new ArgumentOutOfRangeException(nameof(fileSize)),
            >= 1024 * 1024 * 1024 => $"{fileSize / (1024 * 1024 * 1024):########0.00} GB",
            >= 1024 * 1024 => $"{fileSize / (1024 * 1024):####0.00} MB",
            >= 1024 => $"{fileSize / 1024:####0.00} KB",
            _ => $"{fileSize} bytes"
        };
    }

    public static string FormatTime(int time, bool absolute = false)
    {
        var ts = TimeSpan.FromSeconds(time);
        var totalHours = (int)ts.TotalHours;
        var minutes = ts.Minutes;
        var seconds = ts.Seconds;

        if (absolute)
        {
            return $"{totalHours:D2}:{minutes:D2}:{seconds:D2}";
        }

        return totalHours == 0 ? $"{minutes:D2}m{seconds:D2}s" : $"{totalHours}h{minutes:D2}m{seconds:D2}s";
    }

    /// <summary>
    /// 通过avid检测是否为版权内容, 如果是的话返回ep:xx格式
    /// </summary>
    /// <param name="avid"></param>
    /// <returns></returns>
    private static async Task<string> FixAvidAsync(string avid, Func<string, Task<string>> fetchLocation)
    {
        if (!avid.All(char.IsDigit))
            return avid;
        string api = $"https://www.bilibili.com/video/av{avid}/";
        string location = await fetchLocation(api);
        return location.Contains("/ep") ? $"ep:{EpRegex().Match(location).Groups[1].Value}" : avid;
    }

    private static string GetAidByBV(string bv)
    {
        // 能在本地就在本地
        return Core.Util.BilibiliBvConverter.Decode(bv).ToString();
    }

    private static async Task<string> GetEpidBySSIdAsync(string ssid)
    {
        string api = $"https://api.bilibili.com/pugv/view/web/season?season_id={ssid}";
        string json = await GetWebSourceAsync(api);
        using var jDoc = JsonDocument.Parse(json);
        string epId = FirstEpisodeId(BilibiliApi.ReadPayload(jDoc.RootElement, T("获取课程信息", "Fetching course info")), T("课程", "course"));
        return epId;
    }

    private static async Task<string> GetEpIdByBangumiSSIdAsync(string ssId)
    {
        string api = $"https://{Core.Config.EPHOST}/pgc/view/web/season?season_id={ssId}";
        string json = await GetWebSourceAsync(api);
        using var jDoc = JsonDocument.Parse(json);
        try
        {
            return FirstEpisodeId(BilibiliApi.ReadPayload(jDoc.RootElement, T("获取番剧信息", "Fetching bangumi info"), "result"), T("番剧", "bangumi"));
        }
        catch (BilibiliApiException e) when (e.Code == NotFoundCode)
        {
            throw await DescribeMissingBangumiAsync(e, $"https://www.bilibili.com/bangumi/play/ss{ssId}", null, GetWebSourceAsync);
        }
    }

    private static async Task<string> GetEpIdByMDAsync(string mdId)
    {
        string api = $"https://api.bilibili.com/pgc/review/user?media_id={mdId}";
        string json = await GetWebSourceAsync(api);
        using var jDoc = JsonDocument.Parse(json);
        try
        {
            return BilibiliApi.ReadPayload(jDoc.RootElement, T("获取番剧信息", "Fetching bangumi info"), "result")
                .GetProperty("media").GetProperty("new_ep").GetProperty("id").ToString();
        }
        catch (BilibiliApiException e) when (e.Code == NotFoundCode)
        {
            throw await DescribeMissingBangumiAsync(e, null, null, GetWebSourceAsync);
        }
    }

    internal const int NotFoundCode = -404;

    internal static async Task<BilibiliApiException> DescribeMissingBangumiAsync(BilibiliApiException error, string? playPage,
        string? epId, Func<string, Task<string>> fetch)
    {
        bool? locked = null;
        if (playPage is not null)
        {
            try { locked = IsRegionLocked(await fetch(playPage)); }
            catch (Exception e) when (e is System.Net.Http.HttpRequestException or IOException or TaskCanceledException) { }
        }
        var message = locked == true
            ? T("当前网络所在地区无法观看", "Not available in your current region")
            : locked == false
                ? T("找不到这部番剧：可能不存在、尚未上线或已下架", "Title not found: it may not exist, not be out yet, or have been removed")
                : T("找不到这部番剧：可能不存在、尚未上线、已下架，或有地区限制", "Title not found: it may not exist, not be out yet, have been removed, or be region-locked");
        if (locked != true && epId is not null)
            message += T($"。如果这是课程，请使用课程链接或 cheese/ep{epId}", $". If this is a course, use the course link or cheese/ep{epId}");
        return new BilibiliApiException(T($"{message}（错误码 {error.Code}）", $"{message} (code {error.Code})"), error.Code);
    }

    internal static bool IsRegionLocked(string html) => AreaLimitRegex().IsMatch(html);

    private static string FirstEpisodeId(JsonElement season, string kind)
        => season.TryGetProperty("episodes", out var episodes) && episodes.ValueKind == JsonValueKind.Array
            && episodes.GetArrayLength() > 0
            ? episodes[0].GetProperty("id").ToString()
            : throw new InvalidOperationException(T($"该{kind}没有可下载的分集", $"This {kind} has no downloadable episodes"));

    /// <summary>
    /// 输入一堆已存在的文件, 合并到新文件
    /// </summary>
    /// <param name="files"></param>
    /// <param name="outputFilePath"></param>
    public static void CombineMultipleFilesIntoSingleFile(string[] files, string outputFilePath)
    {
        if (files.Length == 0) return;
        if (!MediaOutput.Write(outputFilePath, staged =>
        {
            using var outputStream = File.Create(staged);
            foreach (var inputFilePath in files)
            {
                using var inputStream = File.OpenRead(inputFilePath);
                inputStream.CopyTo(outputStream);
            }
            return 0;
        })) throw new IOException(T("合并分片未生成有效文件", "Merging segments didn't produce a valid file"));
    }

    private static readonly char[] InvalidChars = "34,60,62,124,0,1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19,20,21,22,23,24,25,26,27,28,29,30,31,58,42,63,92,47"
        .Split(',').Select(s => (char)byte.Parse(s)).ToArray();

    public static string GetValidFileName(string input)
    {
        string title = input;

        foreach (char invalidChar in InvalidChars)
        {
            title = title.Replace(invalidChar.ToString(), "_");
        }
        return title;
    }


    /// <summary>
    /// 获取url字符串参数, 返回参数值字符串
    /// </summary>
    /// <param name="name">参数名称</param>
    /// <param name="url">url字符串</param>
    /// <returns></returns>
    public static string GetQueryString(string name, string url)
    {
        Regex re = QueryRegex();
        MatchCollection mc = re.Matches(url);
        foreach (Match m in mc.Cast<Match>())
        {
            if (m.Result("$2").Equals(name))
            {
                return m.Result("$3");
            }
        }
        return "";
    }

    //https://stackoverflow.com/questions/1344221/how-can-i-generate-random-alphanumeric-strings
    private static readonly Random random = new();
    public static string GetRandomString(int length)
    {
        const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz_0123456789";
        return new string(Enumerable.Repeat(chars, length)
            .Select(s => s[random.Next(s.Length)]).ToArray());
    }

    //https://stackoverflow.com/a/45088333
    public static string ToQueryString(NameValueCollection nameValueCollection)
    {
        NameValueCollection httpValueCollection = HttpUtility.ParseQueryString(string.Empty);
        httpValueCollection.Add(nameValueCollection);
        return httpValueCollection.ToString()!;
    }

    public static Dictionary<string, string> ToDictionary(this NameValueCollection nameValueCollection)
    {
        var dict = new Dictionary<string, string>();
        foreach (var key in nameValueCollection.AllKeys)
        {
            dict[key!] = nameValueCollection[key]!;
        }
        return dict;
    }

    public static NameValueCollection GetTVLoginParms()
    {
        NameValueCollection sb = new();
        DateTime now = DateTime.Now;
        string deviceId = GetRandomString(20);
        string buvid = GetRandomString(37);
        string fingerprint = $"{now:yyyyMMddHHmmssfff}{GetRandomString(45)}";
        sb.Add("appkey", AppKeys.TvAndroid.Key);
        sb.Add("auth_code", "");
        sb.Add("bili_local_id", deviceId);
        sb.Add("build", "102801");
        sb.Add("buvid", buvid);
        sb.Add("channel", "master");
        sb.Add("device", "OnePlus");
        sb.Add($"device_id", deviceId);
        sb.Add("device_name", "OnePlus7TPro");
        sb.Add("device_platform", "Android10OnePlusHD1910");
        sb.Add($"fingerprint", fingerprint);
        sb.Add($"guid", buvid);
        sb.Add($"local_fingerprint", fingerprint);
        sb.Add($"local_id", buvid);
        sb.Add("mobi_app", "android_tv_yst");
        sb.Add("networkstate", "wifi");
        sb.Add("platform", "android");
        sb.Add("sys_ver", "29");
        sb.Add($"ts", AppKeys.UnixSeconds());
        sb.Add($"sign", AppKeys.TvAndroid.Sign(ToQueryString(sb)));

        return sb;
    }

    /// <summary>
    /// 检测ffmpeg是否识别杜比视界
    /// </summary>
    /// <returns></returns>
    public static bool CheckFFmpegDOVI()
    {
        try
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = BBDownTMuxer.FFMPEG,
                    Arguments = "-version",
                    UseShellExecute = false,
                    RedirectStandardError = true,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true
                }
            };
            process.Start();
            string info = process.StandardOutput.ReadToEnd() + Environment.NewLine + process.StandardError.ReadToEnd();
            process.WaitForExit();
            return SupportsDolbyVision(info);
        }
        catch (Exception)
        {
        }
        return false;
    }

    /// <summary>
    /// 获取章节信息
    /// </summary>
    /// <param name="cid"></param>
    /// <param name="aid"></param>
    /// <returns></returns>
    public static async Task<List<ViewPoint>> FetchPointsAsync(string cid, string aid)
    {
        var ponints = new List<ViewPoint>();
        try
        {
            string api = $"https://api.bilibili.com/x/player/wbi/v2?cid={cid}&aid={aid}";
            string json = await GetWebSourceAsync(api);
            using var infoJson = JsonDocument.Parse(json);
            if (infoJson.RootElement.GetProperty("data").TryGetProperty("view_points", out JsonElement vPoint))
            {
                foreach (var point in vPoint.EnumerateArray())
                {
                    ponints.Add(new ViewPoint()
                    {
                        title = point.GetProperty("content").GetString()!,
                        start = int.Parse(point.GetProperty("from").ToString()),
                        end = int.Parse(point.GetProperty("to").ToString())
                    });
                }
            }
        }
        catch (Exception) { }
        return ponints;
    }

    /// <summary>
    /// 生成metadata文件, 用于ffmpeg混流章节信息
    /// </summary>
    /// <param name="points"></param>
    /// <returns></returns>
    public static string GetFFmpegMetaString(List<ViewPoint> points)
    {
        StringBuilder sb = new();
        sb.AppendLine(";FFMETADATA1");
        foreach (var p in points)
        {
            var time = 1000; //固定 1000
            sb.AppendLine("[CHAPTER]");
            sb.AppendLine($"TIMEBASE=1/{time}");
            sb.AppendLine($"START={(long)p.start * time}");
            sb.AppendLine($"END={(long)p.end * time}");
            sb.AppendLine($"title={EscapeFFmpegMetadata(p.title)}");
            sb.AppendLine();
        }
        return sb.ToString();
    }

    private static string EscapeFFmpegMetadata(string? value)
    {
        var escaped = new StringBuilder();
        foreach (var character in (value ?? "").Replace("\r\n", "\n").Replace('\r', '\n'))
        {
            if (character is '=' or ';' or '#' or '\\' or '\n')
                escaped.Append('\\');
            escaped.Append(character);
        }
        return escaped.ToString();
    }

    /// <summary>
    /// 生成metadata文件, 用于mp4box混流章节信息
    /// </summary>
    /// <param name="points"></param>
    /// <returns></returns>
    public static string GetMp4boxMetaString(List<ViewPoint> points)
    {
        StringBuilder sb = new();
        foreach (var p in points)
        {
            sb.AppendLine($"{FormatTime(p.start, true)} {p.title}");
        }
        return sb.ToString();
    }

    public static string? FindExecutable(string name)
    {
        var fileExt = OperatingSystem.IsWindows() ? ".exe" : "";
        var searchPath = new [] { Environment.CurrentDirectory, Program.APP_DIR };
        var envPath = Environment.GetEnvironmentVariable("PATH")?.Split(Path.PathSeparator) ?? [];
        return searchPath.Concat(envPath).Select(p => Path.Combine(p, name + fileExt)).FirstOrDefault(File.Exists);
    }

    public static async Task<bool> CheckLogin()
    {
        try
        {
            using var nav = JsonDocument.Parse(await GetWebSourceAsync(WbiKey.NavApi));
            WbiKey.TryUpdate(nav.RootElement);
            return nav.RootElement.GetProperty("data").GetProperty("isLogin").GetBoolean();
        }
        catch (Exception)
        {
            return false;
        }
    }

    [GeneratedRegex("\"name\"\\s*:\\s*\"AreaLimitPanel\"\\s*,\\s*\"config\"\\s*:\\s*\\{[^}]*\"is_block\"\\s*:\\s*true")]
    private static partial Regex AreaLimitRegex();

    [GeneratedRegex("av(\\d+)")]
    private static partial Regex AvRegex();
    [GeneratedRegex("[Bb][Vv]1(\\w+)")]
    private static partial Regex BVRegex();
    [GeneratedRegex("/ep(\\d+)")]
    private static partial Regex EpRegex();
    [GeneratedRegex("/ss(\\d+)")]
    private static partial Regex SsRegex();
    [GeneratedRegex(@"space\.bilibili\.com/(\d+)")]
    private static partial Regex UidRegex();
    [GeneratedRegex("bangumi/media/md(\\d+)")]
    private static partial Regex BangumiMdRegex();
    [GeneratedRegex(@"window.__INITIAL_STATE__=([\s\S].*?);\(function\(\)")]
    private static partial Regex StateRegex();
    [GeneratedRegex("md(\\d+)")]
    private static partial Regex MdRegex();
    [GeneratedRegex("(^|&)?(\\w+)=([^&]+)(&|$)?", RegexOptions.Compiled)]
    private static partial Regex QueryRegex();
    internal static bool SupportsDolbyVision(string versionInfo)
    {
        var match = LibavutilRegex().Match(versionInfo);
        return match.Success
            && new Version(int.Parse(match.Groups[1].Value), int.Parse(match.Groups[2].Value)) >= new Version(57, 17);
    }

    [GeneratedRegex("libavutil\\s+(\\d+)\\. +(\\d+)\\.")]
    private static partial Regex LibavutilRegex();
}
