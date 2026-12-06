using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using static BBDownT.Core.Entity.Entity;
using static BBDownT.Core.UiText;

namespace BBDownT;

internal sealed record SkipSegment(double Start, double End, string Category);

internal enum SponsorAction
{
    None,
    Ask,
    Chapter,
    Cut
}

internal static class SponsorSegments
{
    internal const string DefaultCategories = "sponsor,selfpromo,interaction";

    private static Dictionary<string, string> Names => new()
    {
        ["sponsor"] = T("恰饭", "Sponsor"),
        ["selfpromo"] = T("自我推广", "Self-promotion"),
        ["interaction"] = T("三连提醒", "Interaction reminder"),
        ["intro"] = T("片头", "Intro"),
        ["outro"] = T("片尾", "Outro"),
        ["preview"] = T("预告回顾", "Preview/recap"),
        ["filler"] = T("闲聊离题", "Off-topic filler"),
        ["music_offtopic"] = T("非音乐部分", "Non-music section"),
        ["padding"] = T("空白", "Blank padding")
    };

    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(10) };

    internal static IReadOnlyCollection<string> KnownCategories => Names.Keys;

    internal static string Name(string category) => Names.GetValueOrDefault(category, category);

    internal static string? ValidateServer(string? server) =>
        string.IsNullOrEmpty(server)
        || Uri.TryCreate(server, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && string.IsNullOrEmpty(uri.Query)
            ? null
            : T("空降助手服务器地址需要是 http 或 https 开头的完整地址", "The SponsorBlock server must be a full http or https URL");

    internal static string? ValidateAction(string? action) =>
        ParseAction(action) is null
            ? T("片段处理方式只能是 ask（每次询问）、chapter（写成章节）、cut（直接剪掉）或 none（不处理）",
                "Segment action must be ask (ask each time), chapter (add as chapters), cut (cut out) or none (leave as is)")
            : null;

    internal static SponsorAction? ParseAction(string? action) => action?.Trim().ToLowerInvariant() switch
    {
        null or "" or "none" => SponsorAction.None,
        "ask" => SponsorAction.Ask,
        "chapter" or "chapters" => SponsorAction.Chapter,
        "cut" => SponsorAction.Cut,
        _ => null
    };

    internal static string? ValidateCategories(string? categories)
    {
        var unknown = Split(categories).Where(category => !Names.ContainsKey(category)).ToArray();
        return unknown.Length == 0 ? null
            : T($"无法识别的片段类型: {string.Join(", ", unknown)}；可选 {string.Join(", ", Names.Keys)}",
                $"Unknown segment type: {string.Join(", ", unknown)}. Valid types: {string.Join(", ", Names.Keys)}");
    }

    internal static HashSet<string> Split(string? categories) =>
        (string.IsNullOrWhiteSpace(categories) ? DefaultCategories : categories)
            .Replace("，", ",").Split(',').Select(c => c.Trim().ToLowerInvariant()).Where(c => c.Length > 0).ToHashSet();

    internal static string HashPrefix(string bvid) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(bvid)))[..4].ToLowerInvariant();

    internal static async Task<Dictionary<string, List<SkipSegment>>> FetchAsync(string server, string bvid,
        ISet<string> categories, CancellationToken cancellationToken = default)
    {
        var url = server.TrimEnd('/') + "/api/skipSegments/" + HashPrefix(bvid);
        using var response = await Client.GetAsync(url, cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return [];
        response.EnsureSuccessStatusCode();
        return Parse(await response.Content.ReadAsStringAsync(cancellationToken), bvid, categories);
    }

    internal static Dictionary<string, List<SkipSegment>> Parse(string json, string bvid, ISet<string> categories)
    {
        var result = new Dictionary<string, List<SkipSegment>>();
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Array) return result;
        foreach (var video in document.RootElement.EnumerateArray())
        {
            if (!video.TryGetProperty("videoID", out var id) || id.GetString() != bvid) continue;
            if (!video.TryGetProperty("segments", out var segments) || segments.ValueKind != JsonValueKind.Array) continue;
            foreach (var segment in segments.EnumerateArray())
            {
                var category = segment.TryGetProperty("category", out var c) ? c.GetString() ?? "" : "";
                var action = segment.TryGetProperty("actionType", out var a) ? a.GetString() ?? "skip" : "skip";
                if (action != "skip" || !categories.Contains(category)) continue;
                if (!segment.TryGetProperty("segment", out var range) || range.ValueKind != JsonValueKind.Array
                    || range.GetArrayLength() < 2) continue;
                var start = range[0].GetDouble();
                var end = range[1].GetDouble();
                if (!(end > start)) continue;
                var cid = segment.TryGetProperty("cid", out var cidValue)
                    ? cidValue.ValueKind == JsonValueKind.Number ? cidValue.GetRawText() : cidValue.GetString() ?? ""
                    : "";
                if (!result.TryGetValue(cid, out var list)) result[cid] = list = [];
                list.Add(new SkipSegment(start, end, category));
            }
        }
        return result;
    }

    internal static List<SkipSegment> ForPage(Dictionary<string, List<SkipSegment>> byCid, Page page, bool onlyPage)
    {
        var list = byCid.GetValueOrDefault(page.cid) ?? [];
        if (onlyPage && byCid.TryGetValue("", out var unscoped)) list = [.. list, .. unscoped];
        return Normalize(list, page.dur);
    }

    internal static List<SkipSegment> Normalize(IEnumerable<SkipSegment> segments, double duration)
    {
        var limit = duration > 0 ? duration : double.MaxValue;
        var merged = new List<SkipSegment>();
        foreach (var segment in segments.Select(s => s with { Start = Math.Max(0, s.Start), End = Math.Min(limit, s.End) })
                     .Where(s => s.End - s.Start >= 0.5).OrderBy(s => s.Start))
        {
            if (merged.Count > 0 && segment.Start <= merged[^1].End)
            {
                var last = merged[^1];
                merged[^1] = last with { End = Math.Max(last.End, segment.End) };
            }
            else
            {
                merged.Add(segment);
            }
        }
        return merged;
    }

    internal static List<(double Start, double End)> KeptRanges(IReadOnlyList<SkipSegment> segments, double duration)
    {
        var kept = new List<(double, double)>();
        var cursor = 0.0;
        foreach (var segment in segments)
        {
            if (segment.Start - cursor >= 0.5) kept.Add((cursor, segment.Start));
            cursor = Math.Max(cursor, segment.End);
        }
        if (duration - cursor >= 0.5 || duration <= 0) kept.Add((cursor, duration > 0 ? duration : double.MaxValue));
        return kept;
    }

    internal static List<(double Start, double End)> SnapToKeyframes(
        IReadOnlyList<(double Start, double End)> kept, IReadOnlyList<double> keyframes)
    {
        if (keyframes.Count == 0) return kept.ToList();
        var snapped = new List<(double, double)>();
        foreach (var (start, end) in kept)
        {
            var from = start;
            if (start > 0)
            {
                var next = keyframes.FirstOrDefault(time => time >= start - 0.001, double.NaN);
                if (double.IsNaN(next) || next >= end) continue;
                from = next;
            }
            if (end - from >= 0.5) snapped.Add((from, end));
        }
        return snapped;
    }

    internal static List<ViewPoint> MergeIntoChapters(IReadOnlyList<ViewPoint> chapters, IReadOnlyList<SkipSegment> segments, int duration)
    {
        if (segments.Count == 0) return chapters.ToList();
        var end = Math.Max(duration, (int)Math.Ceiling(segments.Max(s => s.End)));
        var cuts = new SortedSet<int> { 0, end };
        foreach (var chapter in chapters)
        {
            cuts.Add(Math.Clamp(chapter.start, 0, end));
            cuts.Add(Math.Clamp(chapter.end, 0, end));
        }
        foreach (var segment in segments)
        {
            cuts.Add((int)Math.Round(segment.Start));
            cuts.Add((int)Math.Round(segment.End));
        }
        var points = new List<ViewPoint>();
        var bounds = cuts.ToList();
        for (var i = 0; i + 1 < bounds.Count; i++)
        {
            var from = bounds[i];
            var to = bounds[i + 1];
            if (to <= from) continue;
            var middle = (from + to) / 2.0;
            var skip = segments.FirstOrDefault(s => middle >= s.Start && middle < s.End);
            var title = skip is not null
                ? Name(skip.Category)
                : chapters.FirstOrDefault(c => middle >= c.start && middle < c.end)?.title ?? T("正片", "Main content");
            if (points.Count > 0 && points[^1].title == title && points[^1].end == from)
                points[^1].end = to;
            else
                points.Add(new ViewPoint { title = title, start = from, end = to });
        }
        var skipTitles = segments.Select(s => Name(s.Category)).ToHashSet();
        for (var i = points.Count - 1; i >= 0 && points.Count > 1; i--)
        {
            var point = points[i];
            if (point.end - point.start >= 2 || skipTitles.Contains(point.title)) continue;
            if (i > 0) points[i - 1].end = point.end;
            else points[1].start = point.start;
            points.RemoveAt(i);
        }
        for (var i = points.Count - 1; i > 0; i--)
        {
            if (points[i].title != points[i - 1].title) continue;
            points[i - 1].end = points[i].end;
            points.RemoveAt(i);
        }
        return points;
    }

    internal static List<ViewPoint> ShiftChapters(IReadOnlyList<ViewPoint> chapters, IReadOnlyList<(double Start, double End)> kept)
    {
        double Map(double time) => kept.Sum(range => Math.Max(0, Math.Min(time, range.End) - range.Start));
        var shifted = new List<ViewPoint>();
        foreach (var chapter in chapters)
        {
            var start = (int)Math.Round(Map(chapter.start));
            var end = (int)Math.Round(Map(chapter.end));
            if (end > start) shifted.Add(new ViewPoint { title = chapter.title, start = start, end = end });
        }
        return shifted;
    }

    internal static string Describe(IReadOnlyCollection<SkipSegment> segments)
    {
        var parts = segments.GroupBy(s => s.Category).Select(g => T($"{g.Count()} 段{Name(g.Key)}", $"{Name(g.Key)} ×{g.Count()}"));
        var total = TimeSpan.FromSeconds(segments.Sum(s => s.End - s.Start));
        var seconds = Math.Max(1, (int)Math.Round(total.TotalSeconds));
        var length = total.TotalMinutes >= 1
            ? T($"{(int)total.TotalMinutes} 分 {total.Seconds:00} 秒", $"{(int)total.TotalMinutes}m {total.Seconds:00}s")
            : T($"{seconds} 秒", $"{seconds}s");
        return T($"{string.Join("、", parts)}，共 {length}", $"{string.Join(", ", parts)} ({length} total)");
    }
}
