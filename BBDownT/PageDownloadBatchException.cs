using System;
using System.Collections.Generic;
using System.Linq;
using BBDownT.Core.Util;
using static BBDownT.Core.UiText;

namespace BBDownT;

internal sealed class PageDownloadBatchException : AggregateException
{
    internal IReadOnlyList<int> FailedPages { get; }

    internal PageDownloadBatchException(IReadOnlyList<(int PageIndex, Exception Error)> failures, int skippedPages = 0,
        string? stopReason = null)
        : base(T($"本批次有 {failures.Count} 个分P下载失败：{string.Join("、", failures.Select(failure => $"P{failure.PageIndex}"))}",
                $"{failures.Count} part(s) in this batch failed: {string.Join(", ", failures.Select(failure => $"P{failure.PageIndex}"))}")
            + (skippedPages > 0
                ? T($"；因{stopReason ?? "连续网络错误"}，剩余 {skippedPages} 个分P未处理",
                    $". {skippedPages} remaining part(s) skipped because {stopReason ?? "of repeated network errors"}")
                : ""),
            failures.Select(failure => new InvalidOperationException(
                T($"P{failure.PageIndex}：{ErrorText.Describe(failure.Error)}", $"P{failure.PageIndex}: {ErrorText.Describe(failure.Error)}"), failure.Error)))
    {
        FailedPages = Array.AsReadOnly(failures.Select(failure => failure.PageIndex).ToArray());
    }
}
