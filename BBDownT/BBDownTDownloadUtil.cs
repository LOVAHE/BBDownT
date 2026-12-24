using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net;
using System.Threading.Tasks;
using static BBDownT.Core.Entity.Entity;
using static BBDownT.Core.Logger;
using static BBDownT.Core.Util.HTTPUtil;
using System.Security.Cryptography;
using System.Threading;
using System.Runtime.ExceptionServices;
using BBDownT.Core;
using BBDownT.Core.Util;
using static BBDownT.Core.UiText;

namespace BBDownT;

internal static class BBDownTDownloadUtil
{
    internal const long DefaultClipSize = 20L * 1024 * 1024;
    internal const int DefaultConnections = 16;
    private const long SmallestClipSize = 1024 * 1024;
    private static readonly TimeSpan LongestSilence = TimeSpan.FromSeconds(30);
    private const string ClipIndexFormat = "00000";

    public sealed record DownloadConfig
    {
        public bool UseAria2c { get; set; } = false;
        public string Aria2cArgs { get; set; } = string.Empty;
        public bool ForceHttp { get; set; } = false;
        public bool MultiThread { get; set; } = false;
        public DownloadTask? RelatedTask { get; set; } = null;
        internal string? RestrictedOutputRoot { get; set; }
        internal string? ResourceIdentity { get; set; }
        internal Func<TimeSpan, CancellationToken, Task>? RetryDelay { get; set; }
        internal CancellationToken CancellationToken { get; set; }
        internal int? MaxParallelDownloads { get; set; }
        internal long ClipSize { get; set; } = DefaultClipSize;
        internal CombinedDownloadProgress? ProgressGroup { get; set; }
        internal SemaphoreSlim? ConnectionLimiter { get; set; }
    }

    internal static async Task RangeDownloadToTmpAsync(
        int id, string url, string tmpName, long fromPosition, long? toPosition,
        bool failOnRangeNotSupported = false,
        HttpClient? httpClient = null, string? restrictedOutputRoot = null,
        string? resourceIdentity = null, DownloadResourceMetadata? expectedResource = null,
        Func<TimeSpan, CancellationToken, Task>? retryDelay = null, CancellationToken cancellationToken = default,
        string? sourceObjectHash = null, Action<int, DownloadProgressUpdate>? onTransferProgress = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        tmpName = OutputPathPolicy.ResolveArtifact(tmpName, restrictedOutputRoot);
        var validatorPath = OutputPathPolicy.ResolveArtifact(tmpName + ".resume", restrictedOutputRoot);
        var identity = DownloadResumeState.Scope(url, resourceIdentity);
        var sourceHash = DownloadResumeState.SourceHash(url);
        var state = await DownloadResumeState.LoadAsync(validatorPath);
        await using var local = new FileStream(tmpName, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None,
            262144, FileOptions.Asynchronous);
        var existing = local.Length;
        var localMatches = state is not null && state.MatchesRange(identity, fromPosition, toPosition)
            && await state.MatchesStreamAsync(local);
        var sameSource = localMatches && state!.MatchesSource(url, sourceObjectHash);
        var fullCheckpoint = localMatches && existing == state!.LocalLength && existing == state.RangeLength;
        if (fullCheckpoint && sameSource && state!.Validator.IsUsable
            && (state.Complete || toPosition is not null || expectedResource is not null))
        {
            // A complete part still needs remote validation. Multi-thread callers
            // share one header probe; direct callers perform their own probe.
            expectedResource ??= await TryGetResourceMetadataAsync(url, httpClient, cancellationToken, retryDelay,
                sourceObjectHash is not null);
            if (expectedResource is not null && state.TotalLength == expectedResource.TotalLength
                && state.Validator.Matches(expectedResource.Validator))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!state.Complete || state.SourceUriHash != sourceHash || state.SourceObjectHash != sourceObjectHash)
                    await (state with { Complete = true, SourceUriHash = sourceHash, SourceObjectHash = sourceObjectHash })
                        .SaveAsync(validatorPath, restrictedOutputRoot);
                onTransferProgress?.Invoke(id, new(existing, 0) { TotalLength = state.TotalLength });
                return;
            }
        }
        var changedVersion = expectedResource is not null && localMatches && sameSource
            && (state!.TotalLength != expectedResource.TotalLength
                || state.Validator.KnownChanged(expectedResource.Validator));
        var invalidState = state is not null && !localMatches;
        var boundedFull = toPosition is not null && (localMatches ? state!.LocalLength : existing) >= toPosition - fromPosition + 1;
        var append = sameSource && !state!.Complete && !boundedFull && !changedVersion
            && state.Validator.IsUsable && (expectedResource is null || state.Validator.Matches(expectedResource.Validator));
        var comparePrefix = existing > 0 && !append && !invalidState && !changedVersion;
        if (append && existing > state!.LocalLength) comparePrefix = true;
        var retainedLength = append ? state!.LocalLength : 0;
        var requestedFrom = append ? checked(fromPosition + retainedLength) : fromPosition;
        var international = BBDownT.Core.Config.COOKIE_IS_INTL;
        var lastPosition = toPosition ?? expectedResource?.TotalLength - 1;
        using var request = MediaRequestPolicy.CreateRequest(url, international, requestedFrom,
            lastPosition >= requestedFrom ? lastPosition : null);
        var requestValidator = expectedResource?.Validator ?? (sameSource ? state!.Validator : null);
        if (requestValidator is { IsUsable: true }) requestValidator.Apply(request);
        var client = httpClient ?? AppHttpClient;
        using var response = await SendMediaRequestAsync(client, request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
        {
            var length = response.Content.Headers.ContentRange?.Length;
            if (append && toPosition is null && length == requestedFrom && state!.TotalLength == length
                && state.Validator.Matches(DownloadResumeValidator.FromResponse(response, sourceObjectHash is not null)))
            {
                local.SetLength(retainedLength);
                await local.FlushAsync();
                await (state with { Complete = true, SourceUriHash = sourceHash, SourceObjectHash = sourceObjectHash })
                    .SaveAsync(validatorPath, restrictedOutputRoot);
                onTransferProgress?.Invoke(id, new(retainedLength, 0) { TotalLength = length.Value });
                return;
            }
            throw new IOException(T("续传范围或远端版本已变化，已保留本地数据，请重新解析后重试", "The resume range or remote version changed; local data kept. Parse again and retry"));
        }
        if (response.StatusCode == HttpStatusCode.PreconditionFailed)
            throw new IOException(T("续传校验条件已变化，已保留本地数据，请重新解析后重试", "The resume validators changed; local data kept. Parse again and retry"));
        NetworkRetry.EnsureSuccessStatusCode(response);
        var remoteValidator = DownloadResumeValidator.FromResponse(response, sourceObjectHash is not null);
        var responseLength = response.Content.Headers.ContentLength;
        long totalLength;
        var replacedWholeObject = false;
        if (response.StatusCode == HttpStatusCode.PartialContent)
        {
            responseLength = ValidatePartialContentRange(response.Content.Headers.ContentRange,
                responseLength, requestedFrom, toPosition);
            totalLength = response.Content.Headers.ContentRange!.Length ?? 0;
            if (totalLength <= 0) throw new InvalidDataException(T("分片响应未提供有效的总长度", "The range response has no valid total length"));
            replacedWholeObject = requestedFrom == 0 && responseLength == totalLength;
            if (append && !state!.Validator.Matches(remoteValidator))
            {
                if (state.Validator.KnownChanged(remoteValidator))
                    throw CdnVariantMismatch(T("续传响应的远端实体校验器已变化，已保留本地数据", "The remote entity validator changed in the resume response; local data kept"));
                // A stronger validator appearing is not evidence that the old
                // bytes match it. Re-read the complete local prefix first.
                response.Dispose();
                await local.DisposeAsync();
                await RangeDownloadToTmpAsync(id, url, tmpName, fromPosition, toPosition,
                    failOnRangeNotSupported, httpClient, restrictedOutputRoot, resourceIdentity,
                    new(totalLength, remoteValidator), retryDelay, cancellationToken, sourceObjectHash, onTransferProgress);
                return;
            }
        }
        else if (response.StatusCode == HttpStatusCode.OK)
        {
            replacedWholeObject = fromPosition == 0 && responseLength is { } fullLength
                && (toPosition is null || toPosition == fullLength - 1);
            if (failOnRangeNotSupported && (requestedFrom > 0 || toPosition is not null) && !replacedWholeObject)
            {
                if (expectedResource is not null && (!expectedResource.Validator.Matches(remoteValidator)
                    || expectedResource.Validator.DiffersOnlyInCase(remoteValidator)))
                    throw CdnVariantMismatch(T("远端资源版本已变化，请重新解析后重试", "The remote resource version changed. Parse again and retry"));
                throw new NotSupportedException("Range request is not supported.");
            }
            if (fromPosition != 0) throw new NotSupportedException("Range request is not supported.");
            totalLength = responseLength ?? 0;
            // If-Range yielding 200 replaces the old representation rather than
            // appending a whole object at the old offset.
            if (append) { append = false; comparePrefix = false; }
        }
        else throw new InvalidDataException(T($"不支持的下载响应状态: {(int)response.StatusCode}", $"Unsupported download response status: {(int)response.StatusCode}"));
        if (expectedResource is not null)
        {
            if (totalLength != expectedResource.TotalLength)
                throw new InvalidDataException(T("分片响应与本次资源探测的长度不一致", "The range response length doesn't match the probed resource"));
            if (expectedResource.Validator.IsUsable && !expectedResource.Validator.Matches(remoteValidator)
                && !replacedWholeObject)
            {
                if (string.IsNullOrEmpty(expectedResource.Validator.EntityTag) && !string.IsNullOrEmpty(remoteValidator.EntityTag))
                {
                    response.Dispose();
                    await local.DisposeAsync();
                    await RangeDownloadToTmpAsync(id, url, tmpName, fromPosition, toPosition,
                        failOnRangeNotSupported, httpClient, restrictedOutputRoot, resourceIdentity,
                        new(totalLength, remoteValidator), retryDelay, cancellationToken, sourceObjectHash, onTransferProgress);
                    return;
                }
                throw CdnVariantMismatch(T("分片响应与本次资源探测的版本不一致", "The range response version doesn't match the probed resource"));
            }
        }
        // No truncation happens until a successful, correctly ranged response.
        if (!append && !comparePrefix) { local.SetLength(0); existing = 0; }
        using var remote = await ReadRemoteAsync(token => new ValueTask<Stream>(response.Content.ReadAsStreamAsync(token)),
            GetIdleTimeout(client), cancellationToken);
        await CopyVerifiedRangeAsync(local, remote, append ? retainedLength : 0,
            comparePrefix, responseLength,
            async (length, hash, complete) =>
            {
                if (totalLength <= 0 && !complete) return;
                if (totalLength <= 0) totalLength = fromPosition + length;
                await new DownloadResumeState(identity, sourceHash, fromPosition, toPosition,
                    totalLength, complete, length, hash, remoteValidator)
                    { SourceObjectHash = sourceObjectHash }
                    .SaveAsync(validatorPath, restrictedOutputRoot);
            }, GetIdleTimeout(client), cancellationToken,
            update => onTransferProgress?.Invoke(id, update with { TotalLength = totalLength }),
            checkpointVerifiedPrefix: remoteValidator.HasStrongEntityTag);
    }

    // The same streaming state machine is exercised with MemoryStreams in tests.
    // Without a validator (or after an unrecognized source change), every retained byte
    // must match the new response before any suffix is appended.
    internal static async Task CopyVerifiedRangeAsync(Stream local, Stream remote,
        long appendLength, bool comparePrefix, long? responseLength,
        Func<long, string, bool, Task> checkpoint, TimeSpan? readTimeout = null,
        CancellationToken cancellationToken = default, Action<DownloadProgressUpdate>? onTransferProgress = null,
        bool checkpointVerifiedPrefix = false)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[262144];
        var comparison = new byte[buffer.Length];
        var originalLength = local.Length;
        var position = appendLength;
        if (appendLength > 0)
        {
            local.Position = 0;
            long remaining = appendLength;
            while (remaining > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var read = await local.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, remaining)));
                if (read == 0) throw new IOException(T("本地续传文件读取不完整", "Couldn't read the whole local resume file"));
                hash.AppendData(buffer, 0, read);
                remaining -= read;
            }
        }
        var replaced = !comparePrefix;
        var retainedProgress = comparePrefix ? originalLength : appendLength;
        if (responseLength is { } expectedLength) retainedProgress = Math.Min(retainedProgress, checked(appendLength + expectedLength));
        var verificationLength = comparePrefix ? Math.Max(0, retainedProgress - appendLength) : 0;
        onTransferProgress?.Invoke(new(retainedProgress, 0, verificationLength > 0, 0, verificationLength));
        var received = 0L;
        var savedAt = position;
        async Task SaveAsync(bool complete)
        {
            // A strong validator lets the next request start after the verified
            // prefix. LocalLength marks its boundary; the unchecked tail stays
            // on disk and is compared before it can be reused.
            if (!replaced && position < originalLength
                && (!checkpointVerifiedPrefix || position == appendLength)) return;
            await local.FlushAsync();
            await checkpoint(position, Convert.ToHexString(hash.GetCurrentHash()), complete);
            savedAt = position;
        }
        try
        {
            while (responseLength is null || received < responseLength)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var count = (int)Math.Min(buffer.Length, responseLength is null ? buffer.Length : responseLength.Value - received);
                var read = await ReadRemoteAsync(token => remote.ReadAsync(buffer.AsMemory(0, count), token),
                    readTimeout, cancellationToken);
                if (read == 0) break;
                var retained = !replaced ? (int)Math.Min(read, Math.Max(0, originalLength - position)) : 0;
                if (retained > 0)
                {
                    local.Position = position;
                    await local.ReadExactlyAsync(comparison.AsMemory(0, retained));
                    if (!buffer.AsSpan(0, retained).SequenceEqual(comparison.AsSpan(0, retained)))
                    {
                        verificationLength = Math.Max(0, position - appendLength);
                        local.SetLength(position);
                        retained = 0;
                        replaced = true;
                    }
                }
                if (retained < read)
                {
                    local.Position = position + retained;
                    await local.WriteAsync(buffer.AsMemory(retained, read - retained));
                }
                hash.AppendData(buffer, 0, read);
                position += read;
                received += read;
                onTransferProgress?.Invoke(new(!replaced ? Math.Max(position, retainedProgress) : position, read,
                    !replaced && position < retainedProgress, Math.Min(verificationLength, position - appendLength), verificationLength));
                if (position - savedAt >= 4 * 1024 * 1024) await SaveAsync(false);
            }
            if (responseLength is not null && received != responseLength)
                throw new DownloadInterruptedException(T("下载响应提前结束，已保留已验证的数据", "The download response ended early; verified data kept"),
                    new EndOfStreamException(T("远端响应未达到声明长度", "The remote response is shorter than its declared length")));
            local.SetLength(position);
            replaced = true;
            await SaveAsync(true);
            onTransferProgress?.Invoke(new(position, 0, false, verificationLength, verificationLength));
        }
        catch
        {
            await SaveAsync(false);
            throw;
        }
    }

    private static async Task<T> ReadRemoteAsync<T>(Func<CancellationToken, ValueTask<T>> read,
        TimeSpan? readTimeout, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (readTimeout is { } timeout && timeout != Timeout.InfiniteTimeSpan) deadline.CancelAfter(timeout);
        try { return await read(deadline.Token); }
        catch (OperationCanceledException error) when (!cancellationToken.IsCancellationRequested && deadline.IsCancellationRequested)
        {
            throw new DownloadInterruptedException(UiText.T("远端响应读取超时", "Timed out reading the remote response"), new TimeoutException(UiText.T("远端读取超过闲置超时", "Remote read exceeded the idle timeout"), error));
        }
        catch (IOException error)
        {
            if (cancellationToken.IsCancellationRequested)
                throw new OperationCanceledException(UiText.T("下载已取消", "Download canceled"), error, cancellationToken);
            if (error is HttpIOException && !NetworkRetry.IsTransient(error, cancellationToken))
                throw;
            throw new DownloadInterruptedException(UiText.T("远端响应读取中断", "Reading the remote response was interrupted"), error);
        }
    }

    private static TimeSpan GetIdleTimeout(HttpClient client) => client.Timeout < LongestSilence ? client.Timeout : LongestSilence;

    private static async Task<HttpResponseMessage> SendMediaRequestAsync(HttpClient client,
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(GetIdleTimeout(client));
        try { return await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token); }
        catch (OperationCanceledException error) when (!cancellationToken.IsCancellationRequested && deadline.IsCancellationRequested)
        {
            throw new DownloadInterruptedException(T("请求媒体服务器超时", "The media server request timed out"),
                new TaskCanceledException(error.Message, new TimeoutException(error.Message, error)));
        }
        catch (OperationCanceledException error) when (NetworkRetry.IsTransient(error, cancellationToken))
        {
            // Keep true HTTP deadlines distinct from caller/peer cancellation
            // even when an outer clip error preserves this cancellation chain.
            throw new DownloadInterruptedException(T("请求媒体服务器超时", "The media server request timed out"), error);
        }
    }

    internal static long ValidatePartialContentRange(
        ContentRangeHeaderValue? contentRange,
        long? contentLength,
        long requestedFrom,
        long? requestedTo)
    {
        if (contentRange?.From != requestedFrom || contentRange.To is null)
        {
            throw new InvalidDataException(T("服务器返回的 Content-Range 与请求起点不一致", "The server's Content-Range doesn't match the requested start"));
        }
        if (contentRange.To < contentRange.From || (contentRange.Length is { } length
            && (length <= 0 || contentRange.To >= length)))
            throw new InvalidDataException(T("服务器返回的 Content-Range 超出资源范围", "The server's Content-Range exceeds the resource size"));

        if (requestedTo is not null && contentRange.To != requestedTo)
        {
            throw new InvalidDataException(T("服务器返回的 Content-Range 未完整覆盖请求范围", "The server's Content-Range doesn't cover the requested range"));
        }

        if (requestedTo is null
            && (contentRange.Length is null || contentRange.To != contentRange.Length - 1))
        {
            throw new InvalidDataException(T("服务器返回的 Content-Range 未到达资源末尾", "The server's Content-Range doesn't reach the end of the resource"));
        }

        var declaredRangeLength = contentRange.To.Value - contentRange.From.Value + 1;
        if (contentLength is not null && declaredRangeLength != contentLength)
        {
            throw new InvalidDataException(T("服务器返回的 Content-Range 与 Content-Length 不一致", "The server's Content-Range doesn't match Content-Length"));
        }

        return declaredRangeLength;
    }

    public static async Task DownloadFileAsync(string url, string path, DownloadConfig config,
        HttpClient? httpClient = null, DownloadResourceMetadata? expectedResource = null)
        => await DownloadFileAsync(url, path, config, httpClient, expectedResource, null);

    private static async Task DownloadFileAsync(string url, string path, DownloadConfig config,
        HttpClient? httpClient, DownloadResourceMetadata? expectedResource, IDownloadProgressReporter? reporter)
    {
        config.CancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrEmpty(url)) return;
        path = OutputPathPolicy.ResolveArtifact(path, config.RestrictedOutputRoot);
        OutputPathPolicy.ResolveArtifact(path + ".aria2", config.RestrictedOutputRoot);
        if (config.ForceHttp) url = ReplaceUrl(url);
        var sourceObjectHash = GetSourceObjectHash(url, config);
        LogDebug("Start downloading: {0}", url);
        string desDir = Path.GetDirectoryName(path)!;
        if (!string.IsNullOrEmpty(desDir) && !Directory.Exists(desDir)) Directory.CreateDirectory(desDir);
        if (config.UseAria2c)
        {
            await DownloadWithAria2cAsync(url, path, config);
            return;
        }
        // Audio and video paths often share a stem; include the extension.
        string tmpName = OutputPathPolicy.ResolveArtifact(Path.Combine(desDir, Path.GetFileName(path) + ".tmp"),
            config.RestrictedOutputRoot);
        DownloadResourceMetadata? metadata = expectedResource;
        if (config.ResourceIdentity is not null)
        {
            metadata ??= await TryGetResourceMetadataAsync(url, httpClient, config.CancellationToken, config.RetryDelay,
                sourceObjectHash is not null);
            if (await IsCompletedTrackAsync(url, path, config, metadata))
            {
                config.CancellationToken.ThrowIfCancellationRequested();
                config.RelatedTask?.ReportProgress(1);
                return;
            }
        }
        using var ownProgress = reporter is null
            ? config.ProgressGroup?.Begin(metadata?.TotalLength ?? 0) ?? new ProgressBar(config.RelatedTask)
            : null;
        var progress = reporter ?? ownProgress!;
        var tracker = new DownloadProgressTracker(metadata?.TotalLength ?? 0,
            [metadata?.TotalLength ?? long.MaxValue], progress.ReportDownload, message => Log(message));
        var saved = await DownloadResumeState.LoadAsync(OutputPathPolicy.ResolveArtifact(tmpName + ".resume", config.RestrictedOutputRoot));
        if (saved is not null && saved.MatchesRange(DownloadResumeState.Scope(url, config.ResourceIdentity), 0, null, metadata?.TotalLength)
            && (metadata is null || !saved.Validator.KnownChanged(metadata.Validator)) && await saved.MatchesFileAsync(tmpName))
            tracker.Restore(0, saved.LocalLength, !saved.MatchesSource(url, sourceObjectHash)
                || !saved.Validator.IsUsable || (metadata is not null && !saved.Validator.Matches(metadata.Validator))
                || new FileInfo(tmpName).Length > saved.LocalLength);
        tracker.ReportRestored();
        try
        {
            await NetworkRetry.ExecuteAsync(token => RangeDownloadToTmpAsync(0, url, tmpName, 0, null,
                httpClient: httpClient, restrictedOutputRoot: config.RestrictedOutputRoot,
                resourceIdentity: config.ResourceIdentity, expectedResource: metadata,
                retryDelay: config.RetryDelay, cancellationToken: token,
                sourceObjectHash: sourceObjectHash, onTransferProgress: tracker.Report), NetworkRetry.DownloadDelays,
                T("下载媒体数据", "Downloading media data"), config.CancellationToken, config.RetryDelay, message => LogWarn(message));
            // Publication and local sidecar writes are deliberately outside retry.
            config.CancellationToken.ThrowIfCancellationRequested();
            File.Move(tmpName, path, true);
        }
        catch (Exception error) when (config.ResourceIdentity is null && !MediaOutput.IsLockConflict(error))
        {
            File.Delete(tmpName);
            File.Delete(tmpName + ".resume");
            throw;
        }
        if (config.ResourceIdentity is not null)
        {
            var state = await DownloadResumeState.LoadAsync(tmpName + ".resume")
                ?? throw new InvalidDataException(T("完整轨道缺少续传记录", "The complete track has no resume record"));
            await state.SaveAsync(path + ".resume", config.RestrictedOutputRoot);
        }
        File.Delete(tmpName + ".resume");
    }

    public static async Task<string[]> MultiThreadDownloadFileAsync(string url, string path, DownloadConfig config, HttpClient? httpClient = null)
    {
        config.CancellationToken.ThrowIfCancellationRequested();
        path = OutputPathPolicy.ResolveArtifact(path, config.RestrictedOutputRoot);
        OutputPathPolicy.ResolveArtifact(path + ".aria2", config.RestrictedOutputRoot);
        if (config.ForceHttp) url = ReplaceUrl(url);
        var sourceObjectHash = GetSourceObjectHash(url, config);
        LogDebug("Start downloading: {0}", url);
        if (config.UseAria2c)
        {
            await DownloadWithAria2cAsync(url, path, config);
            return [];
        }
        DownloadResourceMetadata metadata;
        try
        {
            metadata = await GetResourceMetadataAsync(url, httpClient, cancellationToken: config.CancellationToken,
                retryDelay: config.RetryDelay, allowBareCdnTag: sourceObjectHash is not null);
        }
        catch (InvalidDataException ex)
        {
            LogWarn(T($"{ex.Message}，自动切换为单线程下载", $"{ex.Message}; falling back to single-threaded download"));
            await DownloadFileAsync(url, path, config with { ForceHttp = false }, httpClient);
            return [];
        }
        var fileSize = metadata.TotalLength;
        LogDebug(T("文件大小：{0} bytes", "File size: {0} bytes"), fileSize);
        if (await IsCompletedTrackAsync(url, path, config, metadata))
        {
            config.CancellationToken.ThrowIfCancellationRequested();
            config.RelatedTask?.ReportProgress(1);
            return [];
        }
        List<Clip> allClips = GetAllClips(fileSize, FitClipSize(fileSize, config.ClipSize));
        var clipPaths = allClips.Select(clip => GetClipPath(path, clip.index)).ToArray();
        if (allClips.Count > 1 && !metadata.Validator.IsUsable)
        {
            // Multiple independent responses without a version validator cannot
            // establish a common snapshot, so download the track as one response.
            Log(T("服务器未提供资源版本校验器，自动切换为单线程下载...", "The server provides no resource version validator; falling back to single-threaded download..."));
            await DownloadFileAsync(url, path, config, httpClient, metadata);
            return [];
        }
        int total = allClips.Count;
        LogDebug(T("分段数量：{0}", "Segments: {0}"), total);
        using var progress = config.ProgressGroup?.Begin(fileSize) ?? new ProgressBar(config.RelatedTask);
        var tracker = new DownloadProgressTracker(fileSize,
            allClips.Select(clip => clip.to - clip.from + 1).ToArray(), progress.ReportDownload, message => Log(message));
        var identity = DownloadResumeState.Scope(url, config.ResourceIdentity);
        foreach (var clip in allClips)
        {
            config.CancellationToken.ThrowIfCancellationRequested();
            var saved = await DownloadResumeState.LoadAsync(OutputPathPolicy.ResolveArtifact(
                clipPaths[clip.index] + ".resume", config.RestrictedOutputRoot));
            if (saved is not null
                && saved.MatchesRange(identity, clip.from, clip.to, fileSize)
                && !saved.Validator.KnownChanged(metadata.Validator)
                && await saved.MatchesFileAsync(clipPaths[clip.index]))
            {
                var sameSource = saved.MatchesSource(url, sourceObjectHash);
                var sameVersion = saved.Validator.IsUsable && saved.Validator.Matches(metadata.Validator);
                var verify = !sameSource || !sameVersion || new FileInfo(clipPaths[clip.index]).Length > saved.LocalLength;
                if (verify) LogDebug(T("分片 {0} 需逐字节核验：同一来源={1}，版本一致={2}", "Chunk {0} needs byte-by-byte verification: same source={1}, same version={2}"), clip.index, sameSource, sameVersion);
                tracker.Restore(clip.index, saved.LocalLength, verify);
            }
        }
        tracker.ReportRestored();
        using var batch = CancellationTokenSource.CreateLinkedTokenSource(config.CancellationToken);
        IOException? firstFailure = null;
        var parallelOptions = new ParallelOptions
        {
            CancellationToken = batch.Token,
            MaxDegreeOfParallelism = config.MaxParallelDownloads ?? DefaultConnections
        };
        try
        {
            await Parallel.ForEachAsync(allClips, parallelOptions, async (clip, token) =>
            {
                var limiter = config.ConnectionLimiter;
                if (limiter is not null) await limiter.WaitAsync(token);
                try
                {
                    await NetworkRetry.ExecuteAsync(attemptToken => RangeDownloadToTmpAsync(clip.index, url,
                        clipPaths[clip.index], clip.from, clip.to,
                        true, httpClient, config.RestrictedOutputRoot, config.ResourceIdentity, metadata,
                        config.RetryDelay, attemptToken, sourceObjectHash, tracker.Report), NetworkRetry.DownloadDelays, T($"下载分片 {clip.index}", $"Downloading chunk {clip.index}"),
                        token, config.RetryDelay, message => LogWarn(message));
                }
                catch (OperationCanceledException) when (batch.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception error)
                {
                    var failure = new IOException(T($"分片 {clip.index} 下载失败", $"Chunk {clip.index} failed to download"), error);
                    if (Interlocked.CompareExchange(ref firstFailure, failure, null) is null) batch.Cancel();
                    throw failure;
                }
                finally
                {
                    limiter?.Release();
                }
            });
            if (await ShareOneVersionAsync(clipPaths, config.RestrictedOutputRoot)) return clipPaths;
        }
        catch
        {
            // ForEachAsync has awaited every worker, including uncancelled
            // checkpoint writes. A peer's cancellation cannot hide the cause.
            if ((firstFailure?.InnerException is not NotSupportedException && !IsCdnVariantMismatch(firstFailure?.InnerException))
                || config.CancellationToken.IsCancellationRequested)
            {
                if (firstFailure is not null) ExceptionDispatchInfo.Capture(firstFailure).Throw();
                config.CancellationToken.ThrowIfCancellationRequested();
                throw;
            }
        }
        if (firstFailure?.InnerException is NotSupportedException unsupported) LogDebug("{0}", unsupported.Message);
        else LogWarn(T("CDN 节点返回了同一文件的不同版本，改为整段下载...", "CDN nodes returned different versions of the same file; downloading it in one piece..."));
        await DownloadFileAsync(url, path, config, httpClient, null, progress);
        return [];
    }

    private static async Task<bool> ShareOneVersionAsync(string[] clipPaths, string? restrictedOutputRoot)
    {
        DownloadResumeValidator? first = null;
        foreach (var clip in clipPaths)
        {
            var state = await DownloadResumeState.LoadAsync(OutputPathPolicy.ResolveArtifact(clip + ".resume", restrictedOutputRoot));
            if (state is null || !(first ??= state.Validator).SameVersionAs(state.Validator)) return false;
        }
        return true;
    }

    internal static async Task MergeTrackClipsAsync(string[] files, string destination, DownloadConfig config)
    {
        if (files.Length == 0) return;
        destination = OutputPathPolicy.ResolveArtifact(destination, config.RestrictedOutputRoot);
        OutputPathPolicy.ResolveArtifact(destination + ".resume", config.RestrictedOutputRoot);
        var states = new List<DownloadResumeState>();
        foreach (var file in files)
        {
            OutputPathPolicy.ResolveArtifact(file, config.RestrictedOutputRoot);
            var state = await DownloadResumeState.LoadAsync(OutputPathPolicy.ResolveArtifact(
                file + ".resume", config.RestrictedOutputRoot));
            if (state is null || !state.Complete || state.LocalSha256.Length != 64
                || !File.Exists(file) || new FileInfo(file).Length != state.LocalLength)
                throw new InvalidDataException(T("分片缺少完整且有效的续传记录", "A chunk has no complete, valid resume record"));
            states.Add(state);
        }
        long next = 0;
        var first = states[0];
        foreach (var state in states)
        {
            if (state.FromPosition != next || state.ResourceIdentity != first.ResourceIdentity
                || state.SourceUriHash != first.SourceUriHash || state.TotalLength != first.TotalLength
                || !first.Validator.SameVersionAs(state.Validator)
                || state.ResourceIdentity != config.ResourceIdentity)
                throw new InvalidDataException(T("分片不属于同一个轨道、范围或资源版本", "Chunks don't belong to the same track, range or resource version"));
            next += state.LocalLength;
        }
        if (next != first.TotalLength) throw new InvalidDataException(T("完整分片未覆盖整个轨道", "The completed chunks don't cover the whole track"));
        var merged = CombineVerifiedClips(files, states, destination);
        await (first with
        {
            FromPosition = 0, ToPosition = null, Complete = true, LocalLength = next, LocalSha256 = merged
        }).SaveAsync(destination + ".resume", config.RestrictedOutputRoot);
        foreach (var file in files)
        {
            MediaOutput.DeleteInput(file, destination);
        }
    }

    private static string CombineVerifiedClips(string[] files, List<DownloadResumeState> states, string destination)
    {
        using var whole = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var part = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[1024 * 1024];
        if (!MediaOutput.Write(destination, staged =>
        {
            using var output = new FileStream(staged, FileMode.Create, FileAccess.Write, FileShare.None, 0);
            for (var i = 0; i < files.Length; i++)
            {
                using var input = new FileStream(files[i], FileMode.Open, FileAccess.Read, FileShare.Read, 0,
                    FileOptions.SequentialScan);
                long length = 0;
                int read;
                while ((read = input.Read(buffer)) > 0)
                {
                    part.AppendData(buffer, 0, read);
                    whole.AppendData(buffer, 0, read);
                    output.Write(buffer, 0, read);
                    length += read;
                }
                if (length != states[i].LocalLength
                    || !Convert.ToHexString(part.GetHashAndReset()).Equals(states[i].LocalSha256, StringComparison.Ordinal))
                    throw new InvalidDataException(T("分片缺少完整且有效的续传记录", "A chunk has no complete, valid resume record"));
            }
            return 0;
        })) throw new IOException(T("合并分片未生成有效文件", "Merging segments didn't produce a valid file"));
        return Convert.ToHexString(whole.GetHashAndReset());
    }

    private static async Task<bool> IsCompletedTrackAsync(string url, string path, DownloadConfig config,
        DownloadResourceMetadata? metadata)
    {
        if (metadata is null || !metadata.Validator.IsUsable) return false;
        var state = await DownloadResumeState.LoadAsync(OutputPathPolicy.ResolveArtifact(path + ".resume", config.RestrictedOutputRoot));
        var sourceObjectHash = GetSourceObjectHash(url, config);
        if (!(state is { Complete: true } && state.MatchesSource(url, sourceObjectHash)
            && state.MatchesRange(DownloadResumeState.Scope(url, config.ResourceIdentity), 0, null, metadata.TotalLength)
            && state.Validator.Matches(metadata.Validator) && await state.MatchesFileAsync(path))) return false;
        var sourceHash = DownloadResumeState.SourceHash(url);
        if (state.SourceUriHash != sourceHash || state.SourceObjectHash != sourceObjectHash)
            await (state with { SourceUriHash = sourceHash, SourceObjectHash = sourceObjectHash })
                .SaveAsync(path + ".resume", config.RestrictedOutputRoot);
        return true;
    }

    private static string? GetSourceObjectHash(string url, DownloadConfig config)
        => config.ResourceIdentity is null ? null : DownloadMediaSource.CreateObjectHash(url);

    private static async Task DownloadWithAria2cAsync(string url, string path, DownloadConfig config)
    {
        if (config.RelatedTask is null && config.ProgressGroup is null)
        {
            var exitCode = await RetryWithKnownSizeAsync(url, config, async size =>
            {
                var code = await BBDownTAria2c.DownloadFileByAria2cAsync(url, path, config.Aria2cArgs, size);
                Console.WriteLine();
                return code;
            }, code => code);
            EnsureAria2cDownloadSucceeded(exitCode, path);
            return;
        }
        using var progress = config.ProgressGroup?.Begin(0) ?? new ProgressBar(config.RelatedTask);
        var result = await RetryWithKnownSizeAsync(url, config, size => BBDownTAria2c.DownloadFileByAria2cAsync(url, path, config.Aria2cArgs, (value, completed, total) =>
        {
            progress.SetTotalLength(total);
            progress.ReportDownload(value, completed);
        }, size), captured => captured.ExitCode);
        if (result.ExitCode == 0) progress.ReportDownload(1, File.Exists(path) ? new FileInfo(path).Length : 0);
        EnsureAria2cDownloadSucceeded(result.ExitCode, path, result.Reason);
    }

    internal static async Task<TResult> RetryWithKnownSizeAsync<TResult>(string url, DownloadConfig config,
        Func<long?, Task<TResult>> run, Func<TResult, int> exitCode, HttpClient? httpClient = null)
    {
        var result = await run(null);
        if (exitCode(result) != BBDownTAria2c.UnexpectedResponse) return result;
        LogDebug(T("节点拒绝整文件请求，改为按范围请求", "The node refused a whole-file request; requesting ranges instead"));
        var metadata = await GetResourceMetadataAsync(url, httpClient, retryDelay: config.RetryDelay, cancellationToken: config.CancellationToken);
        return await run(metadata.TotalLength);
    }

    internal static void EnsureAria2cDownloadSucceeded(int exitCode, string path, string? reason = null)
    {
        if (exitCode != 0 || File.Exists(path + ".aria2") || !File.Exists(path))
        {
            throw new InvalidOperationException(T($"aria2下载失败，退出码: {exitCode}", $"aria2 download failed, exit code {exitCode}") + (reason is null ? "" : T($"，{reason}", $", {reason}")));
        }
    }

    internal static void DeleteStaleTrackFiles(string destinationPath)
    {
        DeleteStaleClipFiles(destinationPath);
        File.Delete(destinationPath + ".tmp");
        File.Delete(destinationPath + ".tmp.resume");
        File.Delete(destinationPath + ".verify.tmp");
        File.Delete(destinationPath + ".verify.tmp.resume");
    }

    private const string CdnVariantMismatchKey = "BBDownT.CdnVariantMismatch";

    private static InvalidDataException CdnVariantMismatch(string message)
    {
        var error = new InvalidDataException(message);
        error.Data[CdnVariantMismatchKey] = true;
        return error;
    }

    internal static bool IsCdnVariantMismatch(Exception? error) =>
        error is InvalidDataException && error.Data.Contains(CdnVariantMismatchKey);

    private static string GetClipPath(string destinationPath, int index)
        => Path.Combine(Path.GetDirectoryName(destinationPath)!,
            index.ToString(ClipIndexFormat) + GetClipSuffix(destinationPath));

    private static string GetClipSuffix(string destinationPath)
        => "_" + Path.GetFileNameWithoutExtension(destinationPath)
            + (Path.GetExtension(destinationPath).Equals(".mp4", StringComparison.OrdinalIgnoreCase) ? ".vclip" : ".aclip");

    internal static int DeleteStaleClipFiles(string destinationPath)
    {
        var directory = Path.GetDirectoryName(destinationPath);
        if (string.IsNullOrEmpty(directory))
        {
            directory = Directory.GetCurrentDirectory();
        }
        if (!Directory.Exists(directory))
        {
            return 0;
        }

        var expectedSuffix = GetClipSuffix(destinationPath);
        var indexLength = ClipIndexFormat.Length;
        var deletedCount = 0;
        foreach (var candidate in Directory.EnumerateFiles(directory))
        {
            var fileName = Path.GetFileName(candidate);
            var generatedSuffix = fileName.Length >= indexLength ? fileName[indexLength..] : string.Empty;
            if (fileName.Length < indexLength
                || (generatedSuffix != expectedSuffix && generatedSuffix != expectedSuffix + ".resume")
                || !fileName.AsSpan(0, indexLength).ToString().All(char.IsDigit))
            {
                continue;
            }

            File.Delete(candidate);
            deletedCount++;
        }
        return deletedCount;
    }

    internal static long FitClipSize(long fileSize, long largest) =>
        Math.Min(largest, Math.Max(SmallestClipSize, (fileSize + DefaultConnections - 1) / DefaultConnections));

    //此函数主要是切片下载逻辑
    internal static List<Clip> GetAllClips(long fileSize, long clipSize = DefaultClipSize)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(clipSize);
        List<Clip> clips = [];
        int index = 0;
        long from = 0;
        while (from < fileSize)
        {
            var to = Math.Min(checked(from + clipSize - 1), fileSize - 1);
            clips.Add(new Clip
            {
                index = index,
                from = from,
                to = to
            });
            from = checked(to + 1);
            index++;
        }
        return clips;
    }

    internal static async Task<long> GetFileSizeAsync(string url, HttpClient? httpClient = null,
        bool? international = null, Func<TimeSpan, CancellationToken, Task>? retryDelay = null,
        CancellationToken cancellationToken = default)
        => (await GetResourceMetadataAsync(url, httpClient, international, retryDelay, cancellationToken)).TotalLength;

    internal static async Task<DownloadResourceMetadata> GetResourceMetadataAsync(string url,
        HttpClient? httpClient = null, bool? international = null,
        Func<TimeSpan, CancellationToken, Task>? retryDelay = null, CancellationToken cancellationToken = default,
        bool allowBareCdnTag = false)
        => await NetworkRetry.ExecuteAsync(token => GetResourceMetadataOnceAsync(url, httpClient, international, token, allowBareCdnTag),
            NetworkRetry.RequestDelays, T("探测媒体资源", "Probing media resource"), cancellationToken, retryDelay, message => LogWarn(message));

    private static async Task<DownloadResourceMetadata> GetResourceMetadataOnceAsync(string url,
        HttpClient? httpClient, bool? international, CancellationToken cancellationToken, bool allowBareCdnTag)
    {
        var intl = international ?? BBDownT.Core.Config.COOKIE_IS_INTL;
        using var httpRequestMessage = MediaRequestPolicy.CreateRequest(url, intl, 0, 0);
        using var response = await SendMediaRequestAsync(httpClient ?? AppHttpClient,
            httpRequestMessage, cancellationToken);
        NetworkRetry.EnsureSuccessStatusCode(response);
        var size = GetTotalFileSize(
            response.StatusCode,
            response.Content.Headers.ContentLength,
            response.Content.Headers.ContentRange);
        return new DownloadResourceMetadata(size, DownloadResumeValidator.FromResponse(response, allowBareCdnTag));
    }

    private static async Task<DownloadResourceMetadata?> TryGetResourceMetadataAsync(string url,
        HttpClient? httpClient = null, CancellationToken cancellationToken = default,
        Func<TimeSpan, CancellationToken, Task>? retryDelay = null, bool allowBareCdnTag = false)
    {
        try { return await GetResourceMetadataAsync(url, httpClient, retryDelay: retryDelay,
            cancellationToken: cancellationToken, allowBareCdnTag: allowBareCdnTag); }
        catch (InvalidDataException) { return null; }
    }

    internal static long GetTotalFileSize(
        HttpStatusCode statusCode,
        long? contentLength,
        ContentRangeHeaderValue? contentRange)
    {
        return statusCode switch
        {
            HttpStatusCode.OK => EnsureKnownPositiveFileSize(contentLength),
            HttpStatusCode.PartialContent => EnsureKnownPositiveFileSize(contentRange?.Length),
            _ => throw new InvalidDataException(T($"不支持的文件大小响应状态: {(int)statusCode}", $"Unsupported file size response status: {(int)statusCode}"))
        };
    }

    internal static long EnsureKnownPositiveFileSize(long? contentLength)
    {
        if (contentLength is null or <= 0)
        {
            throw new InvalidDataException(T("服务器未返回有效的 Content-Length，无法进行多线程分段下载", "The server returned no valid Content-Length, so multi-threaded download isn't possible"));
        }

        return contentLength.Value;
    }

    /// <summary>
    /// 将下载地址强制转换为HTTP
    /// </summary>
    /// <param name="url"></param>
    /// <returns></returns>
    private static string ReplaceUrl(string url)
    {
        if (url.Contains(".mcdn.bilivideo.cn:"))
        {
            LogDebug(T("对[*.mcdn.bilivideo.cn:xxx]域名不做处理", "Leaving [*.mcdn.bilivideo.cn:xxx] hosts unchanged"));
            return url;
        }

        LogDebug(T("将https更改为http", "Switching https to http"));
        return url.Replace("https:", "http:");
    }
}
