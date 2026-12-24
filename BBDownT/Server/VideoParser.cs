using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BBDownT.Core;
using BBDownT.Core.Entity;
using BBDownT.Core.Util;
using static BBDownT.Core.Entity.Entity;
using static BBDownT.Core.UiText;

namespace BBDownT.Server;

internal sealed record ParsedUploader(string? Id, string? Name);

internal record VideoPart(int Index, string Title, long? Duration, string? Bvid, string? Cid, string? EpisodeId);

internal sealed record ParsedVideo(
    string VideoId,
    string Title,
    string? Description,
    string? Cover,
    DateTimeOffset? PublishedAt,
    ParsedUploader? Uploader,
    int? SelectedPart,
    IReadOnlyList<VideoPart> Parts);

internal sealed record ParsedVideoStream(
    string Quality,
    string Codec,
    string? Resolution,
    string? FrameRate,
    long? Bitrate,
    long? Size,
    bool? Unwatermarked,
    IReadOnlyList<string> Urls);

internal sealed record ParsedAudioStream(string Codec, long? Bitrate, long? Size, string Url);

internal sealed record ParsedDubbing(string Title, string Person, IReadOnlyList<ParsedAudioStream> Audios);

internal sealed record ParsedAudioLanguage(string Code, string Title, bool IsAi, bool IsDefault, bool IsCurrent);

internal sealed record ParsedSubtitle(string Language, string Name, string Format, string? Source, bool Selected);

internal sealed record ParsedChapter(string Title, int Start, int End);

internal sealed record ParsedPart(
    int Index,
    string Title,
    long? Duration,
    string? Bvid,
    string? Cid,
    string? EpisodeId,
    bool PreviewOnly,
    IReadOnlyList<ParsedVideoStream> Videos,
    IReadOnlyList<ParsedAudioStream> Audios,
    IReadOnlyList<ParsedAudioStream> BackgroundAudios,
    IReadOnlyList<ParsedDubbing> Dubbings,
    IReadOnlyList<ParsedAudioLanguage> AudioLanguages,
    IReadOnlyList<ParsedSubtitle>? Subtitles,
    IReadOnlyList<ParsedChapter> Chapters,
    IReadOnlyList<SkipSegment> SkipSegments)
    : VideoPart(Index, Title, Duration, Bvid, Cid, EpisodeId);

internal static class VideoParser
{
    internal static async Task<TaskResult> ParseAsync(MyOption option, DownloadTask task)
    {
        option.OnlyShowInfo = true;
        option.UseAria2c = false;
        option.WorkDir = "";
        await Program.ValidateAndResolveAsync(option);
        if (SpaceBatchDownload.IsSpaceUrl(option.Url))
            throw new ArgumentException(T("不支持解析UP主空间链接", "An uploader's space link can't be parsed"));

        var (aid, info, _) = await Program.PrepareVideoAsync(option, null, task);
        var selected = Program.GetSelectedPages(option, info);
        if (!option.SelectPageSpecified) return new(true, null, Video: Describe(aid, info, selected?.FirstOrDefault()));

        var page = info.PagesInfo.First(page => selected?.Contains(page.index.ToString()) ?? true);
        Program.ParseEncodingPriority(option, out var firstEncoding);
        var tracks = await AudioLanguageSelection.FetchAsync(option.AudioLanguage, language =>
            Parser.ExtractTracksAsync(Program.MediaId(aid, page), page.aid, page.cid, page.epid, option.UseTvApi, option.UseIntlApi,
                option.UseAppApi, firstEncoding, "0", language, info.IntlSeasonId));
        if (tracks.VideoTracks.Count == 0 && tracks.AudioTracks.Count == 0)
            throw BilibiliApi.GetError(tracks.WebJsonString, T("获取播放地址", "Fetching playback URL"))
                ?? new InvalidOperationException(Program.PartNotParsed);
        var details = TuiApp.LoadDetailsAsync(option, page);
        var segments = await Program.FindSkipSegmentsAsync(option, page, info.PagesInfo.Count == 1);
        var (subtitles, chapters) = await details;
        return new(true, null, Part: Describe(page, tracks, subtitles, chapters.Count > 0 ? chapters : tracks.ExtraPoints,
            segments, option));
    }

    internal static ParsedVideo Describe(string aid, VInfo info, string? selected)
    {
        var uploaders = info.PagesInfo.Select(page => new ParsedUploader(Known(page.ownerMid), Known(page.ownerName)))
            .Where(uploader => uploader != new ParsedUploader(null, null)).Distinct().ToArray();
        return new ParsedVideo(
            aid,
            info.Title,
            Known(info.Desc),
            Known(info.Pic),
            info.PubTime > 0 ? DateTimeOffset.FromUnixTimeSeconds(info.PubTime) : null,
            uploaders.Length == 1 ? uploaders[0] : null,
            selected is null ? null : int.Parse(selected),
            info.PagesInfo.Select(page => new VideoPart(page.index, page.title, Known(page.dur),
                Known(page.bvid), Known(page.cid), Known(page.epid))).ToArray());
    }

    internal static ParsedPart Describe(Page page, ParsedResult tracks, List<Subtitle>? subtitles,
        List<ViewPoint> chapters, List<SkipSegment> segments, MyOption option)
    {
        var encodings = Program.ParseEncodingPriority(option, out _);
        ParsedAudioStream[] Audios(List<Audio> audios)
            => Program.SortTracks(audios, encodings, option.AudioAscending).Select(audio => new ParsedAudioStream(
                audio.codecs, Known(audio.bandwith), Known(Estimate(page, audio.dur, audio.bandwith)), audio.baseUrl)).ToArray();

        Program.ApplyDashStreamSelection(option, tracks);
        var videos = Program.SortTracks(tracks.VideoTracks, Program.ParseDfnPriority(option), encodings,
            option.VideoAscending, option.EncodingPriorityFirst);
        var selectedSubtitles = subtitles is null || option.SkipSubtitle ? []
            : SubtitleSelection.SelectDefaults(SubtitleSelection.FilterCandidates(subtitles, option), option);
        return new ParsedPart(
            page.index,
            page.title,
            Known(page.dur),
            Known(page.bvid),
            Known(page.cid),
            Known(page.epid),
            tracks.IsPreviewOnly,
            videos.Select(video => new ParsedVideoStream(
                QualityNames.Display(video.dfn),
                video.codecs,
                video.res,
                video.fps,
                Known(video.bandwith > 0 || video.dur == 0 ? video.bandwith : (long)(video.size / 1024 / video.dur * 8)),
                Known(video.size > 0 ? (long)video.size : Estimate(page, video.dur, video.bandwith)),
                video.unwatermarked ? true : null,
                video.baseUrl.Length > 0 ? [video.baseUrl] : tracks.Clips)).ToArray(),
            Audios(tracks.AudioTracks),
            Audios(tracks.BackgroundAudioTracks),
            tracks.RoleAudioList.Select(role => new ParsedDubbing(role.title, role.personName, Audios(role.audio))).ToArray(),
            tracks.AudioLanguages.Select(language => new ParsedAudioLanguage(language.Code, language.Title, language.IsAi,
                language.Code.Equals(tracks.DefaultAudioLanguage, StringComparison.OrdinalIgnoreCase),
                language.Code.Equals(tracks.CurrentAudioLanguage, StringComparison.OrdinalIgnoreCase))).ToArray(),
            subtitles?.Select(subtitle => new ParsedSubtitle(subtitle.lan, subtitle.lanDoc ?? subtitle.lan,
                SubtitleSelection.OutputFormat(subtitle), Source(subtitle), selectedSubtitles.Contains(subtitle))).ToArray(),
            chapters.Select(chapter => new ParsedChapter(chapter.title, chapter.start, chapter.end)).ToArray(),
            segments);
    }

    private static string? Source(Subtitle subtitle)
        => subtitle.IsAi ? subtitle.aiType == 1 ? "aiTranslation" : "ai" : subtitle.type == 0 ? "cc" : null;

    private static long Estimate(Page page, int duration, long bitrate)
        => (page.dur == 0 ? duration : page.dur) * bitrate * 1024 / 8;

    private static long? Known(long value) => value > 0 ? value : null;

    private static string? Known(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
