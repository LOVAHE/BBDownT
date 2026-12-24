using System.Collections.Concurrent;
using System.Globalization;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using BBDownT.Core.Protobuf;
using BBDownT.Core.Util;
using static BBDownT.Core.Logger;
using static BBDownT.Core.UiText;

namespace BBDownT.Core;

internal static partial class DanmakuSupplement
{
    private const int SegmentSeconds = 360;

    internal static async Task ApplyAsync(string xmlPath, string cid, int seconds,
        Func<string, int, Task<IEnumerable<DanmakuEntry>>>? fetch = null)
    {
        var xml = await File.ReadAllTextAsync(xmlPath);
        var end = xml.LastIndexOf("</i>", StringComparison.Ordinal);
        var known = EntryPattern().Matches(xml).Select(match => match.Groups[1].Value.Split(',').ElementAtOrDefault(7)).ToList();
        if (end < 0 || !int.TryParse(LimitPattern().Match(xml).Groups[1].Value, out var limit) || known.Count < limit) return;

        fetch ??= AppHelper.FetchDanmakuAsync;
        var segments = new ConcurrentDictionary<int, IEnumerable<DanmakuEntry>>();
        Exception? failure = null;
        await Parallel.ForAsync(1, (seconds + SegmentSeconds - 1) / SegmentSeconds + 1,
            new ParallelOptions { MaxDegreeOfParallelism = 4 }, async (index, token) =>
            {
                try
                {
                    segments[index] = await NetworkRetry.ExecuteAsync(_ => fetch(cid, index), NetworkRetry.RequestDelays,
                        T("获取弹幕", "Fetching danmaku"), token);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || ex is TaskCanceledException)
                {
                    failure = ex;
                }
            });

        var ids = known.ToHashSet();
        var added = new StringBuilder();
        foreach (var entry in segments.OrderBy(segment => segment.Key).SelectMany(segment => segment.Value))
        {
            if (ids.Add(entry.Id.ToString(CultureInfo.InvariantCulture))) added.Append(ToXml(entry));
        }
        if (added.Length > 0) await File.WriteAllTextAsync(xmlPath, xml.Insert(end, added.ToString()));
        Log(T($"共获取 {ids.Count} 条弹幕", $"Danmaku fetched: {ids.Count}"));
        if (failure is not null)
            LogWarn(T($"部分弹幕获取失败：{ErrorText.Describe(failure)}", $"Some danmaku couldn't be fetched: {ErrorText.Describe(failure)}"));
    }

    private static string ToXml(DanmakuEntry entry)
    {
        var time = (entry.Progress / 1000m).ToString("0.00000", CultureInfo.InvariantCulture);
        var text = SecurityElement.Escape(DanmakuUtil.RemoveInvalidXmlChars(entry.Content));
        return string.Create(CultureInfo.InvariantCulture,
            $"<d p=\"{time},{entry.Mode},{entry.FontSize},{entry.Color},{entry.SentAt},{entry.Pool},{entry.SenderHash},{entry.Id},{entry.Weight}\">{text}</d>");
    }

    [GeneratedRegex("<d p=\"([^\"]*)\"")]
    private static partial Regex EntryPattern();

    [GeneratedRegex("<maxlimit>([0-9]+)</maxlimit>")]
    private static partial Regex LimitPattern();
}
