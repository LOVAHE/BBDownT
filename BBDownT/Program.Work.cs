using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using BBDownT.Core.Entity;
using BBDownT.Core.Util;
using BBDownT.Server;
using static BBDownT.Core.UiText;

namespace BBDownT;

partial class Program
{
    // CLI and the serialized API worker share the same export/download result path.
    internal static async Task ExecuteWorkAsync(
        MyOption option, DownloadTask? relatedTask = null, bool batchEntry = false,
        Func<MyOption, Task<PreparedVideoDownload>>? prepare = null,
        Func<string, Task<string>>? resolveShortLink = null)
    {
        await ValidateAndResolveAsync(option, resolveShortLink);
        Action<string>? reportAid = relatedTask is not null && !batchEntry ? relatedTask.SetAid : null;
        var prepared = await (prepare ?? (input => PrepareVideoAsync(input, reportAid, relatedTask)))(option);
        var info = prepared.Info;
        if (relatedTask is not null && !batchEntry)
        {
            relatedTask.SetAid(prepared.Aid);
            relatedTask.SetMetadata(info.Title, info.Pic, info.PubTime);
        }

        if (info is SpaceVideoInfo space)
        {
            await SpaceBatchDownload.HandleExportAsync(
                space.UrlListFilePath, option,
                child => ExecuteWorkAsync(child, relatedTask, batchEntry: true, prepare: prepare), relatedTask);
            return;
        }

        if (option.DownloadAll)
            throw new InvalidOperationException(T("该输入未解析为UP主投稿清单，无法执行 --download-all", "--download-all needs an uploader's uploads, but this input isn't one"));
        await prepared.Download(relatedTask);
    }

    internal static async Task<PreparedVideoDownload> PrepareInteractiveAsync(MyOption option)
    {
        await ValidateAndResolveAsync(option);
        return await PrepareVideoAsync(option, null);
    }

    internal static async Task ValidateAndResolveAsync(MyOption option, Func<string, Task<string>>? resolveShortLink = null)
    {
        ThrowIfInvalid(option);
        if (!BBDownTUtil.IsShortLinkUri(option.Url)) return;
        HTTPUtil.UserAgent = option.UserAgent;
        var typedPage = BBDownTUtil.GetQueryString("p", option.Url.Split('#')[0]);
        option.Url = BBDownTUtil.WithPageQuery(
            await (resolveShortLink ?? BBDownTUtil.ResolveShortLinkAsync)(option.Url), typedPage);
        ThrowIfInvalid(option);
    }

    private static void ThrowIfInvalid(MyOption option)
    {
        if (ValidateWorkOptions(option) is { } error) throw new ArgumentException(error);
    }

    internal static async Task<PreparedVideoDownload> PrepareVideoAsync(MyOption option, Action<string>? onAidResolved,
        DownloadTask? relatedTask = null)
    {
        using var login = relatedTask?.Claim?.Invoke(TaskClaims.Login);
        var settings = SetUpWork(option);
        var (fetchedAid, info, apiType) = await GetVideoInfoAsync(option, aid =>
        {
            onAidResolved?.Invoke(aid);
            login?.Dispose();
        });
        return new PreparedVideoDownload(fetchedAid, info, task => DownloadPagesAsync(option, info, settings, fetchedAid, apiType, task));
    }
}

internal sealed record PreparedVideoDownload(string Aid, VInfo Info, Func<DownloadTask?, Task> Download);

internal sealed record WorkSettings(Dictionary<string, byte> EncodingPriority, Dictionary<string, int> DfnPriority, string FirstEncoding,
    bool DownloadDanmaku, BBDownTDanmakuFormat[] DanmakuFormats, int DelayPerPage);
