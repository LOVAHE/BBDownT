using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace BBDownT.Server;

internal enum ServerTaskStatus
{
    Queued,
    Running,
    Succeeded,
    Failed,
    Canceled
}

internal sealed record TaskPart(int Index, int Total);

internal sealed record TaskProgress(
    string? VideoId,
    string? Title,
    string? Cover,
    TaskPart? Current,
    double Progress,
    double Speed,
    long DownloadedBytes,
    IReadOnlyList<string> Files);

internal sealed record TaskResult(bool Succeeded, string? Error, ParsedVideo? Video = null, ParsedPart? Part = null);

internal sealed record ServerTask(
    string Id,
    string Url,
    ServerTaskStatus Status,
    string? VideoId,
    string? Title,
    string? Cover,
    TaskPart? Current,
    double Progress,
    double Speed,
    long DownloadedBytes,
    IReadOnlyList<string> Files,
    string? Error,
    DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? FinishedAt);

internal interface ITaskRunner
{
    Task<TaskResult> RunAsync(string taskId, ServeRequestOptions request, Action<TaskProgress> report,
        CancellationToken cancellationToken);

    Task<TaskResult> ParseAsync(ServeRequestOptions request, CancellationToken cancellationToken);
}
