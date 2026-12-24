using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using static BBDownT.Core.Entity.Entity;
using static BBDownT.BBDownTUtil;
using static BBDownT.BBDownTDownloadUtil;
using static BBDownT.Core.Parser;
using static BBDownT.Core.Logger;
using BBDownT.Core;
using static BBDownT.Core.UiText;
using BBDownT.Core.Util;
using BBDownT.Core.Entity;
using AudioMaterial = BBDownT.Core.Entity.Entity.AudioMaterial;

namespace BBDownT;

partial class Program
{
    internal static string MediaId(string fetchedAid, Page page)
        => fetchedAid.StartsWith("favId:", StringComparison.Ordinal) && !string.IsNullOrEmpty(page.epid) ? $"ep:{page.epid}" : fetchedAid;

    private sealed class PageDownload(Page p, MyOption myOption, VInfo vInfo, PageDownloadPlan plan, WorkSettings settings,
        string fetchedAid, string apiType, DownloadTask? relatedTask, SubtitleSelection.Session subtitleSession,
        Func<string, string, string?, Task<ParsedResult>>? fetchTracks)
    {
        private readonly string title = FixEdgeDots(vInfo.Title);
        private readonly int pagesCount = vInfo.PagesInfo.Count;
        private readonly string? requestedAudioLanguage = AudioLanguageSelection.Normalize(myOption.AudioLanguage);
        private readonly DownloadConfig downloadConfig = new()
        {
            UseAria2c = myOption.UseAria2c,
            Aria2cArgs = myOption.Aria2cArgs,
            ForceHttp = myOption.ForceHttp,
            MultiThread = myOption.MultiThread,
            RelatedTask = relatedTask,
            RestrictedOutputRoot = myOption.RestrictedOutputRoot,
        };
        private readonly PageDownloadRetry pageRetry = new();
        private readonly ProgressiveStreamSelection progressiveSelection = new();
        private readonly NodeChoice nodes = new();
        private readonly HashSet<string> recordedPaths = [];
        private Exception? timeError;
        private bool selected; //用户是否已经手动选择过了轨道
        private Video? chosenVideo;
        private Audio? chosenAudio;
        private List<Subtitle> subtitleInfo = [];
        private List<SkipSegment> cutSegments = [];
        private string videoPath = "", audioPath = "", coverPath = "", savePath = "";

        private string TrackStem => $"{p.DownloadId}/{p.DownloadId}.P{p.index}.{p.cid}";

        internal async Task<DownloadPageOutcome> RunAsync()
        {
            while (true)
            {
                TimeSpan retryDelay;
                try
                {
                    timeError = null;
                    var outcome = await DownloadAsync();
                    if (timeError is not null)
                        throw new InvalidOperationException(T("无法设置文件时间", "Couldn't set the file time"), timeError);
                    if (myOption.UsePublishTime && p.pubTime <= 0 && outcome is not (DownloadPageOutcome.InfoOnly or DownloadPageOutcome.Failed))
                        LogWarn(T("B站没有提供发布时间，未修改文件时间", "Bilibili gave no publish time, so the file time wasn't changed"));
                    return outcome;
                }
                catch (Exception ex) when (pageRetry.TryGetDelay(ex, out retryDelay))
                {
                    LogError(ErrorText.Describe(ex));
                    LogWarn(T($"下载出现异常，{retryDelay.TotalSeconds:0}秒后重新解析此分P并续传...", $"Download error; re-fetching this part and resuming in {retryDelay.TotalSeconds:0}s..."));
                    await Task.Delay(retryDelay);
                }
            }
        }

        private async Task<DownloadPageOutcome> DownloadAsync()
        {
            // Resolve an explicit language before creating or downloading artifacts.
            var languageTracks = requestedAudioLanguage is null ? null
                : await AudioLanguageSelection.FetchAsync(requestedAudioLanguage, language => FetchTracksAsync(language));
            if (!myOption.SubOnly && !myOption.UseIntlApi)
            {
                LogDebug(T("尝试获取章节信息...", "Fetching chapters..."));
                p.points = await FetchPointsAsync(p.cid, p.aid);
            }

            PreparePaths();
            await ChooseSubtitlesAsync();
            if (myOption.OnlyShowInfo && myOption.SubOnly) return DownloadPageOutcome.InfoOnly;

            // International covers are public metadata and do not require a
            // successful, region-authorized media playback request.
            if (myOption.UseIntlApi && myOption.CoverOnly) return await DownloadCoverOnlyAsync(() => FormatPath(null, null));

            // Resolve media before creating download artifacts, so a preview
            // cannot be saved or archived as a completed episode.
            var parsedResult = myOption.SubOnly ? new ParsedResult() : languageTracks ?? await FetchTracksAsync(null);
            if (StopPreviewDownload(myOption, parsedResult)) return DownloadPageOutcome.Failed;
            if (parsedResult.IsPreviewOnly) LogWarn(T("当前接口仅提供试看片段。", "This API only returns a preview clip."));

            //处理封面&&字幕
            if (!myOption.OnlyShowInfo)
            {
                if (!myOption.DanmakuOnly && !myOption.CoverOnly) Directory.CreateDirectory(p.DownloadId);
                await DownloadMuxCoverAsync();
                await DownloadSubtitlesAsync();
                if (myOption.SubOnly)
                {
                    DeleteEmptyDownloadDirectory(p.DownloadId);
                    return DownloadPageOutcome.ExclusiveArtifact;
                }
            }

            if (!p.points.Any()) p.points = parsedResult.ExtraPoints;
            await ApplySkipSegmentsAsync();

            if (Config.DEBUG_LOG)
                File.WriteAllText(ResolveArtifact($"debug_{DateTime.Now:yyyyMMddHHmmssfff}.json"), RedactSensitiveText(parsedResult.WebJsonString));

            DownloadPageOutcome outcome;
            if ((parsedResult.VideoTracks.Any() || parsedResult.AudioTracks.Any()) && !parsedResult.Clips.Any())
                outcome = await DownloadDashAsync(parsedResult);
            else if (parsedResult.Clips.Any() && parsedResult.Dfns.Any())
                outcome = await DownloadFlvAsync(parsedResult);
            else
            {
                if (BilibiliApi.GetError(parsedResult.WebJsonString, T("获取播放地址", "Fetching playback URL")) is { } playError) throw playError;
                LogError(PartNotParsed);
                if (parsedResult.WebJsonString.Length < 100)
                {
                    LogError(parsedResult.WebJsonString);
                }
                LogDebug("{0}", parsedResult.WebJsonString);
                return DownloadPageOutcome.Failed;
            }

            if (outcome == DownloadPageOutcome.Completed) RecordSavePath(savePath);
            return outcome;
        }

        private Task<ParsedResult> FetchTracksAsync(string? language, string? quality = null)
        {
            var id = MediaId(fetchedAid, p);
            quality ??= progressiveSelection.RequestedQuality;
            return fetchTracks is not null ? fetchTracks(id, quality, language)
                : ExtractTracksAsync(id, p.aid, p.cid, p.epid, myOption.UseTvApi, myOption.UseIntlApi, myOption.UseAppApi,
                    settings.FirstEncoding, quality, language, vInfo.IntlSeasonId);
        }

        private void PreparePaths()
        {
            videoPath = AudioLanguageSelection.WithLanguageSuffix($"{TrackStem}.mp4", requestedAudioLanguage);
            audioPath = AudioLanguageSelection.WithLanguageSuffix($"{TrackStem}.m4a", requestedAudioLanguage);
            coverPath = $"{p.DownloadId}/{p.DownloadId}.jpg";
            if (myOption.OnlyShowInfo) return;
            videoPath = ResolveArtifact(videoPath);
            audioPath = ResolveArtifact(audioPath);
            if (!myOption.SkipCover) coverPath = ResolveArtifact(coverPath);
        }

        private async Task ChooseSubtitlesAsync()
        {
            if (myOption.SkipSubtitle || myOption.DanmakuOnly || myOption.CoverOnly) return;
            var availableSubtitles = await SubUtil.GetSubtitlesAsync(p.DownloadId, p.cid, p.epid, myOption.UseIntlApi);
            subtitleInfo = SubtitleSelection.Choose(availableSubtitles, myOption, Console.In, Console.Out, subtitleSession);
            if (myOption.OnlyShowInfo) return;
            foreach (var subtitle in subtitleInfo) subtitle.path = ResolveArtifact(subtitle.path);
        }

        private async Task DownloadMuxCoverAsync()
        {
            if (myOption.SkipCover || myOption.SubOnly || myOption.DanmakuOnly || myOption.CoverOnly || File.Exists(coverPath)) return;
            await DownloadCoverForMuxAsync(myOption, vInfo.Pic == "" ? p.cover! : vInfo.Pic, coverPath);
        }

        private async Task DownloadSubtitlesAsync()
        {
            foreach (var s in subtitleInfo)
            {
                Log(T($"下载字幕 {s.lan} => {SubUtil.GetSubtitleCode(s.lan).Item2}...", $"Downloading subtitles {s.lan} => {SubUtil.GetSubtitleCode(s.lan).Item2}..."));
                LogDebug(T("下载：{0}", "Downloading: {0}"), s.url);
                await SubUtil.SaveSubtitleAsync(s.url, s.path);
                if (!myOption.SubOnly || !File.Exists(s.path) || File.ReadAllText(s.path) == "") continue;
                var outSubPath = FormatPath(null, null);
                var outputDirectory = Path.GetDirectoryName(outSubPath);
                if (!string.IsNullOrEmpty(outputDirectory))
                {
                    Directory.CreateDirectory(outputDirectory);
                }
                // Source paths use aid.cid.<language>[.<track>].<extension>.
                var suffix = Path.GetFileName(s.path).Split('.', 3)[2];
                outSubPath = ResolveArtifact(Path.ChangeExtension(outSubPath, suffix));
                File.Move(s.path, outSubPath, true);
                RecordSavePath(outSubPath);
            }
        }

        private async Task ApplySkipSegmentsAsync()
        {
            var sponsorAction = SponsorSegments.ParseAction(myOption.SponsorAction) ?? SponsorAction.None;
            var skipSegments = sponsorAction is not (SponsorAction.Chapter or SponsorAction.Cut) ? [] : await FindSkipSegmentsAsync(myOption, p, pagesCount == 1);
            if (skipSegments.Count > 0 && sponsorAction == SponsorAction.Chapter)
            {
                Log(T($"空降助手：{SponsorSegments.Describe(skipSegments)}，写成章节", $"SponsorBlock: {SponsorSegments.Describe(skipSegments)}, written as chapters"));
                p.points = SponsorSegments.MergeIntoChapters(p.points, skipSegments, p.dur);
            }
            cutSegments = sponsorAction == SponsorAction.Cut ? skipSegments : [];
            if (cutSegments.Count > 0) Log(T($"空降助手：{SponsorSegments.Describe(cutSegments)}，合并后剪掉", $"SponsorBlock: {SponsorSegments.Describe(cutSegments)}, cut after muxing"));
        }

        private async Task<DownloadPageOutcome> DownloadDashAsync(ParsedResult parsedResult)
        {
            if (parsedResult.VideoTracks.Count == 0)
            {
                LogWarn(T("没有找到符合要求的视频流", "No matching video stream found"));
                if (myOption.VideoOnly) return DownloadPageOutcome.Failed;
            }
            if (parsedResult.AudioTracks.Count == 0)
            {
                LogWarn(T("没有找到符合要求的音频流", "No matching audio stream found"));
                if (myOption.AudioOnly) return DownloadPageOutcome.Failed;
            }

            ApplyDashStreamSelection(myOption, parsedResult);
            SortDashTracks(parsedResult);

            //打印轨道信息
            if (!myOption.HideStreams)
            {
                PrintAllTracksInfo(parsedResult, p.dur, myOption.OnlyShowInfo);
            }
            PrintAudioLanguages(parsedResult);

            //仅展示 跳过下载
            if (myOption.OnlyShowInfo) return DownloadPageOutcome.InfoOnly;

            var (vIndex, aIndex) = ChooseTracks(parsedResult);
            var selectedVideo = parsedResult.VideoTracks.ElementAtOrDefault(vIndex);
            var selectedAudio = parsedResult.AudioTracks.ElementAtOrDefault(aIndex);

            LogDebug("Format Before: " + plan.SavePathFormat);
            savePath = ResolveArtifact(FormatOutputPath(selectedVideo, selectedAudio, requestedAudioLanguage));
            using var output = ClaimOutput();
            savePath = ResolveOwnedOutput();
            LogDebug("Format After: " + savePath);

            var cachedOutput = FindCachedOutput(selectedVideo, selectedAudio, requestedAudioLanguage);
            if (await DownloadExclusiveArtifactsAsync(cachedOutput ?? savePath, selectedVideo?.dur ?? selectedAudio?.dur ?? 0) is { } exclusiveOutcome)
                return exclusiveOutcome;

            Log(T($"已选择的流:", $"Selected streams:"));
            PrintSelectedTrackInfo(selectedVideo, selectedAudio, p.dur);

            //处理PCDN
            nodes.Apply(myOption, selectedVideo, selectedAudio);

            if (cachedOutput is not null) return UseCachedOutput(cachedOutput);

            var useMp4box = myOption.UseMP4box;
            //杜比视界, 若ffmpeg版本小于5.0, 使用mp4box封装
            if (selectedVideo is { id: "126" } && !useMp4box && !myOption.SkipMux && !CheckFFmpegDOVI())
            {
                if (ResolveMp4box() is null)
                {
                    LogError(T("检测到杜比视界清晰度且您的ffmpeg版本小于5.0, 需要mp4box混流, 但找不到可执行的mp4box文件", "Dolby Vision needs MP4Box for muxing with ffmpeg older than 5.0, but no MP4Box executable was found"));
                    return DownloadPageOutcome.Failed;
                }
                LogWarn(T($"检测到杜比视界清晰度且您的ffmpeg版本小于5.0,将使用mp4box混流...", $"Dolby Vision with ffmpeg older than 5.0; muxing with MP4Box..."));
                useMp4box = true;
            }

            var audioMaterial = await DownloadDashTracksAsync(parsedResult, selectedVideo, selectedAudio, aIndex);
            Log(T($"下载P{p.index}完毕", $"Downloaded P{p.index}"));
            if (selectedVideo is null) videoPath = "";
            if (selectedAudio is null) audioPath = "";
            if (myOption.SkipMux)
            {
                RecordStreams([videoPath, audioPath, .. audioMaterial.Select(material => material.path)]);
                return DownloadPageOutcome.Partial;
            }
            return Mux(videoPath, audioPath, audioMaterial, useMp4box, selectedVideo?.codecs == "HEVC");
        }

        private void SortDashTracks(ParsedResult parsedResult)
        {
            parsedResult.VideoTracks = SortTracks(parsedResult.VideoTracks, settings.DfnPriority, settings.EncodingPriority, myOption.VideoAscending, myOption.EncodingPriorityFirst);
            parsedResult.AudioTracks = PreferAudio(SortTracks(parsedResult.AudioTracks, settings.EncodingPriority, myOption.AudioAscending),
                myOption.PreferredAudioCodec, myOption.PreferredAudioBandwidth);
            if (myOption.PageTracks?.GetValueOrDefault(p.index) is { } pageChoice)
            {
                parsedResult.VideoTracks = PreferVideo(parsedResult.VideoTracks, pageChoice.Dfn, pageChoice.Codecs);
                parsedResult.AudioTracks = PreferAudio(parsedResult.AudioTracks, pageChoice.AudioCodec, pageChoice.AudioBandwidth);
            }
            parsedResult.BackgroundAudioTracks = SortTracks(parsedResult.BackgroundAudioTracks, settings.EncodingPriority, myOption.AudioAscending);
            foreach (var role in parsedResult.RoleAudioList)
            {
                role.audio = SortTracks(role.audio, settings.EncodingPriority, myOption.AudioAscending);
            }
        }

        private void PrintAudioLanguages(ParsedResult parsedResult)
        {
            if (!myOption.OnlyShowInfo && (myOption.HideStreams || parsedResult.AudioLanguages.Count == 0)) return;
            Console.WriteLine();
            AudioLanguageSelection.PrintAvailable(parsedResult, Console.Out);
            Console.WriteLine();
        }

        private (int Video, int Audio) ChooseTracks(ParsedResult parsedResult)
        {
            int vIndex = 0; //用户手动选择的视频序号
            int aIndex = 0; //用户手动选择的音频序号
            if (ShouldPromptTrackSelection(myOption)
                && (!selected || !TryRestoreTrackChoice(parsedResult, chosenVideo, chosenAudio, ref vIndex, ref aIndex)))
            {
                SelectTrackManually(parsedResult, ref vIndex, ref aIndex);
                chosenVideo = parsedResult.VideoTracks.ElementAtOrDefault(vIndex);
                chosenAudio = parsedResult.AudioTracks.ElementAtOrDefault(aIndex);
                selected = true;
            }
            return (vIndex, aIndex);
        }

        private async Task<List<AudioMaterial>> DownloadDashTracksAsync(ParsedResult parsedResult, Video? video, Audio? audio, int aIndex)
        {
            var actualAudioLanguage = AudioLanguageSelection.Normalize(parsedResult.CurrentAudioLanguage)
                ?? AudioLanguageSelection.Normalize(parsedResult.DefaultAudioLanguage) ?? requestedAudioLanguage;
            var mainTracks = new List<Func<DownloadConfig, Task>>();
            if (video != null)
            {
                mainTracks.Add(config =>
                {
                    Log(T($"开始下载P{p.index}视频...", $"Downloading P{p.index} video..."));
                    return nodes.DownloadAsync(video.baseUrl, url => DownloadTrackAsync(url, videoPath, config, video: true,
                        resourceIdentity: GetTrackResumeIdentity(p, apiType, "video", video: video)));
                });
            }
            if (audio != null)
            {
                mainTracks.Add(config =>
                {
                    Log(T($"开始下载P{p.index}音频...", $"Downloading P{p.index} audio..."));
                    return nodes.DownloadAsync(audio.baseUrl, url => DownloadTrackAsync(url, audioPath, config, video: false,
                        resourceIdentity: GetTrackResumeIdentity(p, apiType, "audio", audio: audio, variant: actualAudioLanguage)));
                });
            }
            relatedTask?.StartDownload(0, 1);
            await DownloadTracksAsync(mainTracks, downloadConfig);

            List<AudioMaterial> audioMaterial = [];
            if (parsedResult.BackgroundAudioTracks.ElementAtOrDefault(aIndex) is { } backgroundAudio)
            {
                var backgroundPath = $"{p.DownloadId}/{p.DownloadId}.{p.cid}.P{p.index}.back_ground.m4a";
                Log(T($"开始下载P{p.index}背景配音...", $"Downloading P{p.index} background audio..."));
                await DownloadTrackAsync(backgroundAudio.baseUrl, backgroundPath, downloadConfig, video: false,
                    resourceIdentity: GetTrackResumeIdentity(p, apiType, "background-audio", audio: backgroundAudio,
                        variant: actualAudioLanguage));
                audioMaterial.Add(new AudioMaterial("背景音频", "", backgroundPath));
            }
            foreach (var role in parsedResult.RoleAudioList)
            {
                var roleAudio = role.audio.ElementAtOrDefault(aIndex) ?? role.audio.FirstOrDefault();
                if (roleAudio is null) continue;
                Log(T($"开始下载P{p.index}配音[{role.title}]...", $"Downloading P{p.index} dubbing [{role.title}]..."));
                await DownloadTrackAsync(roleAudio.baseUrl, role.path, downloadConfig, video: false,
                    resourceIdentity: GetTrackResumeIdentity(p, apiType, "role-audio", audio: roleAudio,
                        variant: (actualAudioLanguage ?? "") + ":" + role.title + ":" + role.personName));
                audioMaterial.Add(new AudioMaterial(role));
            }
            return audioMaterial;
        }

        private async Task<DownloadPageOutcome> DownloadFlvAsync(ParsedResult parsedResult)
        {
            if (!CanUseProgressiveStream(myOption))
            {
                LogError(T("当前接口仅返回包含音视频的合并流，无法分别下载主视频流和主音频流", "This API only returns combined audio/video streams, so video and audio can't be downloaded separately"));
                return DownloadPageOutcome.Failed;
            }
            if (ShouldPromptTrackSelection(myOption) && !selected)
            {
                parsedResult = await progressiveSelection.ChooseAsync(parsedResult,
                    quality => FetchTracksAsync(null, quality), Console.In, Console.Out);
                if (StopPreviewDownload(myOption, parsedResult)) return DownloadPageOutcome.Failed;
                if (!p.points.Any()) p.points = parsedResult.ExtraPoints;
                selected = true;
            }

            parsedResult.VideoTracks = SortTracks(parsedResult.VideoTracks, settings.DfnPriority, settings.EncodingPriority, myOption.VideoAscending, myOption.EncodingPriorityFirst);
            var clips = parsedResult.Clips;

            Log(T($"共计{parsedResult.VideoTracks.Count}条流(共有{clips.Count}个分段).", $"Streams: {parsedResult.VideoTracks.Count} ({clips.Count} segments)"));
            int index = 0;
            foreach (var v in parsedResult.VideoTracks)
            {
                LogColor($"{index++}. [{QualityNames.Display(v.dfn)}] [{v.res}] [{v.codecs}] [{v.fps}] [~{v.size / 1024 / v.dur * 8:00} kbps] [{FormatFileSize(v.size)}]".Replace("[] ", ""), false);
                if (myOption.OnlyShowInfo)
                {
                    clips.ForEach(Console.WriteLine);
                }
            }
            PrintAudioLanguages(parsedResult);
            if (myOption.OnlyShowInfo) return DownloadPageOutcome.InfoOnly;

            var video = parsedResult.VideoTracks.FirstOrDefault();
            savePath = FormatOutputPath(video, null, null);
            using var output = ClaimOutput();
            savePath = ResolveOwnedOutput();
            var cachedOutput = FindCachedOutput(video, null, null);
            if (await DownloadExclusiveArtifactsAsync(cachedOutput ?? savePath, video?.dur ?? 0) is { } exclusiveOutcome) return exclusiveOutcome;
            if (cachedOutput is not null) return UseCachedOutput(cachedOutput);

            var mergedPath = await DownloadClipsAsync(clips, video);
            if (myOption.SkipMux)
            {
                if (!IsUsableArtifact(mergedPath)) return DownloadPageOutcome.Failed;
                RecordStreams(mergedPath);
                return DownloadPageOutcome.Partial;
            }
            return Mux(mergedPath, "", [], false, false);
        }

        private async Task<string> DownloadClipsAsync(List<string> clips, Video? video)
        {
            var pad = string.Empty.PadRight(clips.Count.ToString().Length, '0');
            var files = new List<string>();
            for (int i = 0; i < clips.Count; i++)
            {
                var clipPath = $"{TrackStem}.{i.ToString(pad)}.mp4";
                files.Add(clipPath);
                relatedTask?.StartDownload(i, clips.Count);
                Log(T($"开始下载P{p.index}视频, 片段({(i + 1).ToString(pad)}/{clips.Count})...", $"Downloading P{p.index} video, segment {(i + 1).ToString(pad)}/{clips.Count}..."));
                await DownloadTrackAsync(clips[i], clipPath, downloadConfig, video: true,
                    resourceIdentity: GetTrackResumeIdentity(p, apiType, "progressive-video",
                        video: video, variant: i.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            }
            Log(T($"下载P{p.index}完毕", $"Downloaded P{p.index}"));
            Log(T("开始合并分段...", "Merging segments..."));
            var mergedPath = $"{TrackStem}.mp4";
            BBDownTMuxer.MergeFLV(files.ToArray(), mergedPath);
            return mergedPath;
        }

        private string FormatPath(Video? video, Audio? audio)
            => FormatSavePath(plan.SavePathFormat, title, video, audio, p, pagesCount, apiType, vInfo.PubTime, myOption.RestrictedOutputRoot);

        private string FormatOutputPath(Video? video, Audio? audio, string? language)
            => AudioLanguageSelection.OutputPath(FormatPath(video, audio), language, myOption.AudioOnly && !myOption.VideoOnly,
                myOption.VideoOnly && !myOption.AudioOnly);

        private string ResolveArtifact(string path) => OutputPathPolicy.ResolveArtifact(path, myOption.RestrictedOutputRoot);

        private IDisposable? ClaimOutput() => relatedTask?.Claim?.Invoke(Path.GetFullPath(savePath));

        private string ResolveOwnedOutput() => ResolveArtifact(OutputOwnership.Default.Resolve(savePath, p, pagesCount > 1));

        private string? FindCachedOutput(Video? video, Audio? audio, string? language)
            => ShouldUseMuxedOutputCache(myOption, savePath) ? savePath
                : FindLegacyOutput(myOption, savePath, plan.SavePathFormat, title, video, audio, p, pagesCount, apiType, vInfo.PubTime, language);

        private DownloadPageOutcome UseCachedOutput(string cachedOutput)
        {
            Log(T($"{cachedOutput}已存在, 跳过下载...", $"{cachedOutput} already exists, skipping download..."));
            RecordSavePath(cachedOutput);
            CleanUpPageFiles();
            return DownloadPageOutcome.AlreadyExists;
        }

        private DownloadPageOutcome Mux(string video, string audio, List<AudioMaterial> audioMaterial, bool useMp4box, bool isHevc)
        {
            Log(T($"开始合并音视频{(subtitleInfo.Any() ? "和字幕" : "")}...", $"Muxing video and audio{(subtitleInfo.Any() ? " with subtitles" : "")}..."));
            var muxed = MediaOutput.Write(savePath, staged =>
            {
                var code = BBDownTMuxer.MuxAV(useMp4box, video, audio, audioMaterial, staged,
                    string.IsNullOrEmpty(p.desc) ? vInfo.Desc : p.desc,
                    vInfo.Title,
                    p.ownerName ?? "",
                    plan.IsMultiPage ? p.title : "",
                    GetCoverForMux(myOption, coverPath),
                    myOption.Language,
                    subtitleInfo, myOption.AudioOnly, myOption.VideoOnly, p.points, p.pubTime, myOption.SimplyMux, isHevc, myOption.RestrictedOutputRoot);
                if (code != 0 || cutSegments.Count == 0) return code;
                var kept = SponsorSegments.KeptRanges(cutSegments, p.dur);
                return BBDownTMuxer.CutSegments(staged, cutSegments, p.dur, SponsorSegments.ShiftChapters(p.points, kept));
            });
            if (!muxed)
            {
                LogError(T("合并失败", "Muxing failed"));
                return DownloadPageOutcome.Failed;
            }
            using (relatedTask?.Claim?.Invoke(OutputOwnership.FileName))
                OutputOwnership.Default.Record(savePath, p);
            Log(T("清理临时文件...", "Cleaning up temporary files..."));
            Thread.Sleep(200);
            MediaOutput.DeleteInput(video, savePath);
            MediaOutput.DeleteInput(audio, savePath);
            foreach (var a in audioMaterial) MediaOutput.DeleteInput(a.path, savePath);
            CleanUpPageFiles();
            return DownloadPageOutcome.Completed;
        }

        private void CleanUpPageFiles()
        {
            foreach (var s in subtitleInfo) File.Delete(s.path);
            if (!myOption.SkipCover && IsLastPageUsingDownloadDirectory(plan.Pages, p))
                File.Delete(coverPath);
            DeleteEmptyDownloadDirectory(p.DownloadId);
        }

        private void RecordSavePath(string path)
        {
            SetPublishTime(path);
            if (recordedPaths.Add(path)) relatedTask?.AddSavePath(path);
        }

        private void RecordStreams(params string[] paths)
        {
            foreach (var path in paths.Concat(subtitleInfo.Select(subtitle => subtitle.path)).Append(coverPath)) SetPublishTime(path);
            RecordDownloadedStreams(relatedTask, paths);
        }

        private void SetPublishTime(string path)
        {
            if (!myOption.UsePublishTime || p.pubTime <= 0 || !File.Exists(path)) return;
            try
            {
                MediaOutput.SetTime(path, DateTimeOffset.FromUnixTimeSeconds(p.pubTime).UtcDateTime);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                timeError = ex;
            }
        }

        private async Task<DownloadPageOutcome?> DownloadExclusiveArtifactsAsync(string path, int seconds)
        {
            if (settings.DownloadDanmaku)
            {
                var saved = await DownloadDanmakuAsync(path, Math.Max(seconds, p.dur));
                if (myOption.DanmakuOnly)
                    return saved ? DownloadPageOutcome.ExclusiveArtifact : DownloadPageOutcome.Failed;
            }

            if (!myOption.CoverOnly) return null;
            return await DownloadCoverOnlyAsync(() => path);
        }

        private async Task<DownloadPageOutcome> DownloadCoverOnlyAsync(Func<string> outputPath)
        {
            var coverUrl = string.IsNullOrEmpty(vInfo.Pic) ? p.cover : vInfo.Pic;
            if (string.IsNullOrWhiteSpace(coverUrl))
            {
                LogWarn(T("当前视频没有可下载的封面", "This video has no cover to download"));
                return DownloadPageOutcome.Failed;
            }
            if (myOption.OnlyShowInfo)
            {
                Log(T($"封面地址: {coverUrl}", $"Cover URL: {coverUrl}"));
                return DownloadPageOutcome.InfoOnly;
            }
            var path = Path.ChangeExtension(outputPath(), GetCoverExtension(coverUrl));
            await DownloadFileAsync(coverUrl, path, ArtifactDownloadConfig(myOption, relatedTask));
            if (!IsUsableArtifact(path))
            {
                LogWarn(T("封面下载未生成有效文件", "Cover download produced no valid file"));
                return DownloadPageOutcome.Failed;
            }
            RecordSavePath(path);
            return DownloadPageOutcome.ExclusiveArtifact;
        }

        private async Task<bool> DownloadDanmakuAsync(string path, int seconds)
        {
            var xmlPath = Path.ChangeExtension(path, ".xml");
            var assPath = ResolveArtifact(Path.ChangeExtension(path, ".ass"));
            Log(T("正在下载弹幕Xml文件", "Downloading danmaku XML"));
            await DownloadFileAsync($"https://comment.bilibili.com/{p.cid}.xml", xmlPath, ArtifactDownloadConfig(myOption, relatedTask));
            if (!myOption.UseIntlApi) await DanmakuSupplement.ApplyAsync(ResolveArtifact(xmlPath), p.cid, seconds);
            return await SaveDanmakuAsync(xmlPath, assPath, settings.DanmakuFormats, RecordSavePath);
        }

        private static string FixEdgeDots(string title)
        {
            //处理文件夹以.结尾导致的异常情况
            if (title.EndsWith('.')) title += "_fix";
            //处理文件夹以.开头导致的异常情况
            if (title.StartsWith('.')) title = "_" + title;
            return title;
        }
    }

    internal sealed class NodeChoice
    {
        private readonly HashSet<string> replaced = [];
        private string? refusedHost;
        private bool warned;

        internal void Apply(MyOption option, Video? video, Audio? audio)
        {
            if (refusedHost is null)
            {
                var (videoUrl, audioUrl) = (video?.baseUrl, audio?.baseUrl);
                HandlePcdn(option, video, audio);
                if (video is not null && video.baseUrl != videoUrl) replaced.Add(video.baseUrl);
                if (audio is not null && audio.baseUrl != audioUrl) replaced.Add(audio.baseUrl);
                return;
            }

            if (!warned) LogWarn(T("该视频不支持此节点，已使用原节点", "This video isn't available on that node; using the original one"));
            warned = true;
            if (option.AllowPcdn) return;
            if (video is not null) video.baseUrl = AvoidPcdn(video.baseUrl, video.urls);
            if (audio is not null) audio.baseUrl = AvoidPcdn(audio.baseUrl, audio.urls);
        }

        internal async Task DownloadAsync(string url, Func<string, Task> download)
        {
            try
            {
                await download(url);
            }
            catch (Exception ex) when (replaced.Contains(url) && IsRefused(ex) && !IsExpired(url))
            {
                refusedHost = new Uri(url).Authority;
                throw;
            }
        }

        private static bool IsExpired(string url)
            => long.TryParse(GetQueryString("deadline", url), out var deadline)
                && deadline <= DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        private string AvoidPcdn(string url, IReadOnlyList<string> offered)
            => !PcdnRegex().IsMatch(url) ? url
                : offered.FirstOrDefault(item => !PcdnRegex().IsMatch(item)
                    && !item.Contains($"://{refusedHost}/", StringComparison.OrdinalIgnoreCase)) ?? url;
    }
}
