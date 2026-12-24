using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using BBDownT.Core;
using BBDownT.Core.Entity;
using BBDownT.Core.Util;
using static BBDownT.Ansi;
using static BBDownT.Core.Entity.Entity;
using static BBDownT.Core.UiText;

namespace BBDownT;

internal static partial class TuiApp
{
    internal sealed record InfoData(string Title, string? PartTitle, string Desc, Page Page, ParsedResult Tracks,
        List<Subtitle>? Subtitles, List<ViewPoint> Points, List<SkipSegment> Segments);

    private const int CollapsedDescLines = 5;

    private sealed record ListContext(MyOption Option, string Aid, VInfo Info);

    private sealed record TrackChoice(string? Dfn, string? Codecs, string? AudioCodec, long AudioBandwidth,
        long VideoRate, long AudioRate, string Summary, string Short)
    {
        internal PageTrackChoice ToPageTrack() => new(Dfn, Codecs, AudioCodec, AudioBandwidth);
    }

    private static TrackChoice? ChooseTracks(MyOption option, string title, string meta, ParsedResult tracks, int duration,
        string finish, bool moreAfter, Action? info, TrackChoice? current = null, string? audioMeta = null)
    {
        var next = T("回车下一步", "Enter next");
        var tag = current is null ? null : T("当前", "Current");
        if (tracks.IsPreviewOnly) meta = $"{T("仅试看片段", "Preview clip only")} · {meta}";
        audioMeta ??= T("选择音轨", "Choose an audio track");
        var encoding = Priorities(option.EncodingPriority).ToDictionary(pair => pair.Key, pair => (byte)pair.Value);
        var audios = option.VideoOnly ? [] : tracks.AudioTracks.GroupBy(a => (a.shortCodecs, a.bandwith))
            .Select(g => g.First()).OrderByDescending(a => a.bandwith).ToList();
        var videos = tracks.VideoTracks.Count > 0 && !option.AudioOnly
            ? Program.SortTracks(tracks.VideoTracks, [], [], false, false).GroupBy(v => (v.dfn, v.codecs)).Select(g => g.First()).ToList()
            : [];
        var videoIndex = -1;
        if (videos.Count > 0)
        {
            var preferred = (current?.Dfn is { } kept ? videos.FirstOrDefault(v => v.dfn == kept && v.codecs == current.Codecs) : null)
                ?? Program.SortTracks(videos, Program.ParseDfnPriority(option.DfnPriority), encoding, false, option.EncodingPriorityFirst).First();
            videoIndex = videos.IndexOf(preferred);
        }
        var audioIndex = -1;
        if (audios.Count > 0)
        {
            var preferred = (current?.AudioCodec is { } kept ? audios.FirstOrDefault(a => a.shortCodecs == kept && a.bandwith == current.AudioBandwidth) : null)
                ?? Program.SortTracks(audios, encoding, option.AudioAscending).First();
            audioIndex = audios.IndexOf(preferred);
        }
        var videoRows = videos.Select(v => new[]
        {
            VideoName(v), v.codecs, Bitrate(v.bandwith),
            Size(v.size > 0 ? v.size : (duration > 0 ? duration : v.dur) * v.bandwith * 1024 / 8)
        }).ToList();
        var audioRows = audios.Select(a => new[]
        {
            AudioName(a), Bitrate(a.bandwith), Size((duration > 0 ? duration : a.dur) * a.bandwith * 1024 / 8)
        }).ToList();
        var recommendedVideo = videoIndex;
        var recommendedAudio = audioIndex;
        while (true)
        {
            if (videos.Count > 0)
            {
                var picked = Select(title, meta, videoRows, recommendedVideo, audios.Count > 1 || moreAfter ? next : finish, tag, info, videoIndex);
                if (picked < 0) return null;
                videoIndex = picked;
            }
            if (audios.Count > 1)
            {
                var picked = Select(title, audioMeta, audioRows, recommendedAudio, moreAfter ? next : finish, tag, info, audioIndex);
                if (picked < 0)
                {
                    if (videos.Count > 0) continue;
                    return null;
                }
                audioIndex = picked;
            }
            break;
        }

        string? dfn = null, codecs = null, audioCodec = null;
        long videoRate = 0, audioRate = 0;
        var summary = "";
        if (videoIndex >= 0)
        {
            dfn = videos[videoIndex].dfn;
            codecs = videos[videoIndex].codecs;
            videoRate = videos[videoIndex].bandwith;
            summary = $"{QualityNames.Display(dfn)} {codecs}";
        }
        if (audioIndex >= 0)
        {
            var chosen = audios[audioIndex];
            audioCodec = chosen.shortCodecs;
            audioRate = chosen.bandwith;
            var audioText = $"{AudioName(chosen)} {chosen.bandwith}k";
            summary = summary.Length > 0 ? $"{summary} · {audioText}" : audioText;
        }
        var shortText = dfn is not null ? $"{QualityNames.Display(dfn)} {codecs}" : summary;
        return new TrackChoice(dfn, codecs, audioCodec, audioRate, videoRate, audioRate, summary, shortText);
    }

    private static string VideoName(Video video) =>
        QualityNames.Display(video.dfn) + (video.unwatermarked ? $" · {T("无水印", "no watermark")}" : "");

    private static string Bitrate(long kbps) => kbps > 0 ? $"{kbps} kbps" : "–";

    private static string Blank(string value) => string.IsNullOrWhiteSpace(value) ? "–" : value;

    private static Task<ParsedResult> LoadTracksAsync(ListContext context, Page page) =>
        Spin(T("读取中", "Loading"), () => Quietly(() => Parser.ExtractTracksAsync(Program.MediaId(context.Aid, page), page.aid, page.cid, page.epid,
            context.Option.UseTvApi, context.Option.UseIntlApi, context.Option.UseAppApi, "", "", null, context.Info.IntlSeasonId)));

    private static Action InfoAction(ListContext context, Page page, bool isList, bool showPart, ParsedResult tracks,
        List<SkipSegment>? knownSegments)
    {
        InfoData? data = null;
        return () =>
        {
            try
            {
                data ??= LoadInfo();
            }
            catch (OperationCanceledException)
            {
                return;
            }
            ShowInfo(data);
        };

        InfoData LoadInfo() =>
            Spin(T("读取中", "Loading"), () => Quietly(async () =>
            {
                var details = LoadDetailsAsync(context.Option, page);
                var segments = knownSegments is null ? FindSegmentsAsync(context.Option, [page], false) : null;
                var (subtitles, points) = await details;
                var found = segments is null ? knownSegments! : (await segments).GetValueOrDefault(page.index) ?? [];
                return new InfoData(isList ? page.title : context.Info.Title, showPart && !isList ? ItemLabel(page, isList) : null,
                    string.IsNullOrWhiteSpace(page.desc) ? context.Info.Desc : page.desc, page, tracks,
                    subtitles, points.Count > 0 ? points : tracks.ExtraPoints, found);
            })).GetAwaiter().GetResult();
    }

    internal static async Task<(List<Subtitle>? Subtitles, List<ViewPoint> Points)> LoadDetailsAsync(MyOption option, Page page)
    {
        var subtitles = Task.Run(async () =>
        {
            try { return await SubUtil.GetSubtitlesAsync(page.DownloadId, page.cid, page.epid, option.UseIntlApi); }
            catch (Exception) { return null; }
        });
        var points = Task.Run(async () =>
        {
            if (option.UseIntlApi || string.IsNullOrEmpty(page.aid)) return new List<ViewPoint>();
            try { return await BBDownTUtil.FetchPointsAsync(page.cid, page.aid); }
            catch (Exception) { return new List<ViewPoint>(); }
        });
        return (await subtitles, await points);
    }

    internal static List<string> InfoLines(InfoData data, bool fullDesc, bool urls, int width)
    {
        var room = Math.Max(20, width - 4);
        var page = data.Page;
        var lines = new List<string> { $"  [bold]{Esc(Fit(data.Title, room))}[/]" };
        if (!string.IsNullOrEmpty(data.PartTitle)) lines.Add($"  {Esc(Fit(data.PartTitle, room))}");
        var ids = new List<string>();
        if (!string.IsNullOrEmpty(page.aid)) ids.AddRange([page.bvid, $"av{page.aid}"]);
        if (!string.IsNullOrEmpty(page.epid)) ids.Add($"ep{page.epid}");
        if (!string.IsNullOrEmpty(page.cid)) ids.Add($"cid {page.cid}");
        if (ids.Count > 0) lines.Add($"  [{Dim}]{Esc(Fit(string.Join(" · ", ids), room))}[/]");
        var meta = new[]
        {
            page.ownerName,
            page.pubTime > 0 ? DateTimeOffset.FromUnixTimeSeconds(page.pubTime).ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : null,
            FormatDuration(page.dur)
        }.Where(s => !string.IsNullOrEmpty(s));
        var metaText = string.Join(" · ", meta);
        if (metaText.Length > 0) lines.Add($"  [{Dim}]{Esc(Fit(metaText, room))}[/]");

        var desc = Wrap(data.Desc.Trim(), room - 2);
        if (desc.Count > 0)
        {
            Section(lines, T("简介", "Description"), null);
            var shown = fullDesc || desc.Count <= CollapsedDescLines + 1 ? desc : desc.Take(CollapsedDescLines).ToList();
            lines.AddRange(shown.Select(line => $"    {Esc(line)}"));
            if (shown.Count < desc.Count)
                lines.Add($"    [{Dim}]{Esc(T($"… 还有 {desc.Count - shown.Count} 行，按 D 展开", $"… {desc.Count - shown.Count} more lines, press D to expand"))}[/]");
        }

        var duration = page.dur;
        var videos = Program.SortTracks(data.Tracks.VideoTracks, [], [], false, false);
        if (videos.Count > 0)
        {
            Section(lines, T("视频", "Video"), T($"{videos.Count} 条", $"{videos.Count}"));
            Table(lines, [T("画质", "Quality"), T("分辨率", "Resolution"), T("帧率", "FPS"), T("编码", "Codec"), T("码率", "Bitrate"), T("大小", "Size")],
                videos.Select(v => new[]
                {
                    VideoName(v), Blank((v.res ?? "").Replace('x', '×')), Blank(FrameRate(v.fps)), v.codecs, Bitrate(v.bandwith),
                    Size(v.size > 0 ? v.size : (duration > 0 ? duration : v.dur) * v.bandwith * 1024.0 / 8)
                }).ToList(), urls ? videos.Select(v => v.baseUrl).ToList() : null, width, room, [2, 1]);
        }

        var audios = data.Tracks.AudioTracks.OrderByDescending(a => a.bandwith).ToList();
        if (audios.Count > 0)
        {
            Section(lines, T("音频", "Audio"), T($"{audios.Count} 条", $"{audios.Count}"));
            Table(lines, [T("编码", "Codec"), T("码率", "Bitrate"), T("大小", "Size")],
                audios.Select(a => new[]
                {
                    AudioName(a), Bitrate(a.bandwith), Size((duration > 0 ? duration : a.dur) * a.bandwith * 1024.0 / 8)
                }).ToList(), urls ? audios.Select(a => a.baseUrl).ToList() : null, width, room);
        }

        if (data.Subtitles is null)
        {
            Section(lines, T("字幕", "Subtitles"), null);
            lines.Add($"    [{Dim}]{Esc(T("读取失败", "Couldn't load"))}[/]");
        }
        else if (data.Subtitles.Count > 0)
        {
            Section(lines, T("字幕", "Subtitles"), T($"{data.Subtitles.Count} 条", $"{data.Subtitles.Count}"));
            Table(lines, null, data.Subtitles.Select(s => new[]
            {
                s.lan, s.lanDoc ?? s.lan,
                s.IsAi ? (s.aiType == 1 ? T("AI 翻译", "AI translated") : "AI") : s.type == 0 ? "CC" : ""
            }).ToList(), null, width, room);
        }

        var languages = data.Tracks.AudioLanguages;
        if (languages.Count > 0)
        {
            Section(lines, T("配音语言", "Dubbing"), T($"{languages.Count} 种", $"{languages.Count}"));
            Table(lines, null, languages.Select(l => new[]
            {
                l.Code, l.Title,
                string.Join(" ", new[]
                {
                    l.IsAi ? "AI" : null,
                    string.Equals(l.Code, data.Tracks.DefaultAudioLanguage, StringComparison.OrdinalIgnoreCase) ? T("默认", "default") : null
                }.Where(s => s is not null))
            }).ToList(), null, width, room);
        }

        if (data.Points.Count > 0)
        {
            Section(lines, T("章节", "Chapters"), T($"{data.Points.Count} 个", $"{data.Points.Count}"));
            Table(lines, null, data.Points.Select(p => new[] { Timestamp(p.start), p.title }).ToList(), null, width, room);
        }

        if (data.Segments.Count > 0)
        {
            Section(lines, T("空降助手", "SponsorBlock"), T($"{data.Segments.Count} 段", $"{data.Segments.Count}"));
            Table(lines, null, data.Segments.Select(s => new[]
            {
                $"{Timestamp(s.Start)} – {Timestamp(s.End)}", SponsorSegments.Name(s.Category),
                T($"{Math.Max(1, (int)Math.Round(s.End - s.Start))} 秒", $"{Math.Max(1, (int)Math.Round(s.End - s.Start))}s")
            }).ToList(), null, width, room);
        }
        return lines;
    }

    private static void ShowInfo(InfoData data)
    {
        var top = 0;
        var fullDesc = false;
        var urls = false;
        var drawn = 0;
        var hasLongDesc = Wrap(data.Desc.Trim(), Math.Max(20, WindowWidth() - 4) - 2).Count > CollapsedDescLines + 1;
        Show(false);
        try
        {
            while (true)
            {
                var body = InfoLines(data, fullDesc, urls, WindowWidth());
                var keys = new List<string> { T("↑↓ 滚动", "↑↓ scroll") };
                if (hasLongDesc) keys.Add(fullDesc ? T("D 收起简介", "D collapse description") : T("D 展开简介", "D expand description"));
                keys.Add(urls ? T("U 隐藏播放地址", "U hide stream URLs") : T("U 显示播放地址", "U show stream URLs"));
                keys.Add(T("Esc 返回", "Esc back"));
                var hints = Hints(string.Join("  ", keys));
                var room = Math.Max(3, WindowHeight() - hints.Count - 2);
                top = Math.Clamp(top, 0, Math.Max(0, body.Count - room));
                var lines = body.Skip(top).Take(room).ToList();
                lines.Add("");
                lines.AddRange(hints);
                drawn = Redraw(drawn, lines);
                var key = Console.ReadKey(true);
                switch (key.Key)
                {
                    case ConsoleKey.UpArrow or ConsoleKey.K:
                        top--;
                        break;
                    case ConsoleKey.DownArrow or ConsoleKey.J:
                        top++;
                        break;
                    case ConsoleKey.PageUp:
                        top -= room;
                        break;
                    case ConsoleKey.PageDown or ConsoleKey.Spacebar:
                        top += room;
                        break;
                    case ConsoleKey.Home:
                        top = 0;
                        break;
                    case ConsoleKey.End:
                        top = int.MaxValue;
                        break;
                    case ConsoleKey.D when hasLongDesc:
                        fullDesc = !fullDesc;
                        break;
                    case ConsoleKey.U:
                        urls = !urls;
                        break;
                    case ConsoleKey.Escape or ConsoleKey.Q or ConsoleKey.I or ConsoleKey.Enter:
                        return;
                }
            }
        }
        finally
        {
            Redraw(drawn, []);
        }
    }

    private static void Section(List<string> lines, string name, string? count)
    {
        lines.Add("");
        lines.Add(count is null ? $"  [bold]{Esc(name)}[/]" : $"  [bold]{Esc(name)}[/] [{Dim}]· {Esc(count)}[/]");
    }

    private static void Table(List<string> lines, string[]? header, List<string[]> rows, List<string>? urls, int width, int room,
        int[]? optional = null)
    {
        var all = header is null ? rows : [header, .. rows];
        var columns = all[0].Length;
        var widths = Enumerable.Range(0, columns).Select(c => all.Max(r => Width(r[c]))).ToArray();
        var numeric = Enumerable.Range(0, columns).Select(c => rows.All(r => IsQuantity(r[c]))).ToArray();
        var hidden = new HashSet<int>();
        var gap = "   ";
        int Total() => Enumerable.Range(0, columns).Where(c => !hidden.Contains(c)).Sum(c => widths[c])
            + gap.Length * (columns - hidden.Count - 1);
        if (Total() > room - 2) gap = "  ";
        foreach (var column in optional ?? [])
            if (Total() > room - 2) hidden.Add(column);
        string Row(string[] cells) => string.Join(gap, cells.Select((cell, c) => (cell, c)).Where(x => !hidden.Contains(x.c)).Select(x =>
            numeric[x.c] ? new string(' ', widths[x.c] - Width(x.cell)) + x.cell : Pad(x.cell, widths[x.c]))).TrimEnd();
        if (header is not null) lines.Add($"    [{Dim}]{Esc(Fit(Row(header), room - 2))}[/]");
        for (var i = 0; i < rows.Count; i++)
        {
            lines.Add($"    {Esc(Fit(Row(rows[i]), room - 2))}");
            if (urls is null) continue;
            foreach (var part in Chunk(urls[i], Math.Max(10, width - 1)))
                lines.Add($"[{Dim}]{Esc(part)}[/]");
        }
    }

    private static IEnumerable<string> Chunk(string text, int size)
    {
        for (var i = 0; i < text.Length; i += size)
            yield return text.Substring(i, Math.Min(size, text.Length - i));
    }

    internal static List<string> Wrap(string text, int columns)
    {
        var result = new List<string>();
        if (text.Length == 0) return result;
        foreach (var paragraph in text.Replace("\r\n", "\n").Replace('\t', ' ').Split('\n'))
        {
            var line = new System.Text.StringBuilder();
            var used = 0;
            foreach (var element in Elements(paragraph))
            {
                if (char.IsControl(element[0])) continue;
                var w = Cells(element);
                if (used + w > columns && line.Length > 0)
                {
                    var current = line.ToString();
                    var cut = element != " " ? current.LastIndexOf(' ') : -1;
                    if (cut > 0 && current.Length - cut <= columns / 2)
                    {
                        result.Add(current[..cut].TrimEnd());
                        var carried = current[(cut + 1)..];
                        line.Clear().Append(carried);
                        used = Elements(carried).Sum(Cells);
                    }
                    else
                    {
                        result.Add(current.TrimEnd());
                        line.Clear();
                        used = 0;
                    }
                    if (element == " " && line.Length == 0) continue;
                }
                line.Append(element);
                used += w;
            }
            result.Add(line.ToString().TrimEnd());
        }
        while (result.Count > 0 && result[^1].Length == 0) result.RemoveAt(result.Count - 1);
        return result;
    }

    private static string FrameRate(string? fps) =>
        double.TryParse(fps, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? value.ToString("0.##", CultureInfo.InvariantCulture)
            : fps ?? "";

    private static string Timestamp(double seconds)
    {
        var time = TimeSpan.FromSeconds(Math.Max(0, (int)seconds));
        return time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time:mm\\:ss}" : $"{time:mm\\:ss}";
    }
}
