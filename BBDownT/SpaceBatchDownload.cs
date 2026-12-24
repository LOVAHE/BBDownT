using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BBDownT.Core;
using BBDownT.Core.Util;
using static BBDownT.Core.UiText;

namespace BBDownT;

internal static class SpaceBatchDownload
{
    internal const int MaxDelaySeconds = int.MaxValue / 1000;

    internal static bool IsSpaceUrl(string input)
    {
        if (!Uri.TryCreate(input, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            return false;

        var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (uri.Host is "www.bilibili.com" or "m.bilibili.com" or "bilibili.com")
            return parts is ["list", var mid] && mid.All(char.IsAsciiDigit)
                && BBDownTUtil.GetQueryString("bvid", uri.Query).Length == 0
                && BBDownTUtil.GetQueryString("sid", uri.Query).Length == 0;
        return uri.Host.Equals("space.bilibili.com", StringComparison.OrdinalIgnoreCase)
            && parts.Length > 0 && parts[0].All(char.IsAsciiDigit)
            && !parts.Skip(1).Any(part => part is "lists" or "favlist" or "channel");
    }

    internal static bool IsExportOnly(MyOption option) =>
        IsSpaceUrl(option.Url) && (!option.DownloadAll || option.OnlyShowInfo);

    internal static string? ValidateOptions(MyOption option)
    {
        if (option.DelayPerVideo < 0 || option.DelayPerVideo > MaxDelaySeconds)
            return T($"DelayPerVideo（--delay-per-video）必须是0到{MaxDelaySeconds}之间的整数秒数",
                $"DelayPerVideo (--delay-per-video) must be a whole number of seconds from 0 to {MaxDelaySeconds}");
        if (option.DelayPerPage is not null
            && (!int.TryParse(option.DelayPerPage, NumberStyles.Integer, CultureInfo.InvariantCulture, out var pageDelay)
                || pageDelay > MaxDelaySeconds))
            return T($"DelayPerPage（--delay-per-page）必须是不超过{MaxDelaySeconds}的整数秒数",
                $"DelayPerPage (--delay-per-page) must be a whole number of seconds, at most {MaxDelaySeconds}");
        if (option.DownloadAll && !IsSpaceUrl(option.Url) && !BBDownTUtil.IsShortLinkUri(option.Url))
            return T("DownloadAll（--download-all）仅适用于UP主空间投稿链接", "DownloadAll (--download-all) only works with an uploader's space link");
        return null;
    }

    internal static async Task HandleExportAsync(
        string path,
        MyOption option,
        Func<MyOption, Task> downloadVideo,
        DownloadTask? relatedTask = null,
        Func<int, Task>? delay = null)
    {
        if (!File.Exists(path)) throw new FileNotFoundException(T("投稿TXT清单尚未生成", "The uploads TXT list hasn't been created yet"), path);
        relatedTask?.AddSavePath(path);
        Logger.Log(T($"投稿链接清单已导出：{path}", $"Exported the uploads list: {path}"));
        if (!option.DownloadAll || option.OnlyShowInfo)
        {
            Logger.Log(T("导出完成；加 --download-all 可按清单逐条下载。", "Export done. Add --download-all to download every video in the list."));
            return;
        }

        var validationError = ValidateOptions(option);
        if (validationError is not null) throw new ArgumentException(validationError);
        // Read and validate the complete file before any media request. Do not
        // fall back to an in-memory list when export/read/validation fails.
        var urls = ParseUrls(await File.ReadAllLinesAsync(path));
        var workDir = Path.GetFullPath(Environment.CurrentDirectory);
        var wait = delay ?? (milliseconds => Task.Delay(milliseconds));
        var failed = 0;
        for (var index = 0; index < urls.Count; index++)
        {
            if (index > 0 && option.DelayPerVideo > 0)
                await wait(checked(option.DelayPerVideo * 1000));

            Logger.Log(T($"投稿 {index + 1}/{urls.Count}：{urls[index]}", $"Upload {index + 1}/{urls.Count}: {urls[index]}"));
            try
            {
                await downloadVideo(option.ForBatchVideo(urls[index], workDir));
            }
            catch (OperationCanceledException error) when (!NetworkRetry.IsTransient(error))
            {
                throw;
            }
            catch (Exception error)
            {
                failed++;
                Logger.LogError(T($"投稿下载失败 {urls[index]}：{(Config.DEBUG_LOG ? error.ToString() : ErrorText.Describe(error))}",
                    $"Couldn't download {urls[index]}: {(Config.DEBUG_LOG ? error.ToString() : ErrorText.Describe(error))}"));
            }
        }

        Logger.Log(T($"批量处理完成：成功 {urls.Count - failed}，失败 {failed}", $"Batch done: {urls.Count - failed} succeeded, {failed} failed"));
        if (failed > 0)
            throw new InvalidOperationException(T($"投稿批量处理完成，其中 {failed}/{urls.Count} 项失败；详情见前面的失败记录",
                $"Batch done, but {failed}/{urls.Count} uploads failed; see the errors above"));
    }

    internal static List<string> ParseUrls(IEnumerable<string> lines)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var lineNumber = 0;
        foreach (var line in lines)
        {
            lineNumber++;
            var url = line.Trim();
            if (url.Length == 0) continue;
            const string prefix = "/video/av";
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
                || uri.Scheme != Uri.UriSchemeHttps
                || !uri.Host.Equals("www.bilibili.com", StringComparison.OrdinalIgnoreCase)
                || !uri.AbsolutePath.StartsWith(prefix, StringComparison.Ordinal)
                || uri.AbsolutePath.Length == prefix.Length
                || !uri.AbsolutePath[prefix.Length..].All(char.IsAsciiDigit)
                || uri.Query.Length > 0 || uri.Fragment.Length > 0 || uri.UserInfo.Length > 0
                || !uri.IsDefaultPort)
                throw new InvalidDataException(T($"投稿TXT清单第 {lineNumber} 行不是有效的导出视频链接", $"Line {lineNumber} of the uploads TXT list isn't a valid exported video link"));
            if (seen.Add(url)) result.Add(url);
        }
        return result;
    }
}
