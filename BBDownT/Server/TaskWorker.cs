using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BBDownT.Core;
using BBDownT.Core.Entity;
using BBDownT.Core.Util;
using static BBDownT.Core.UiText;

namespace BBDownT.Server;

internal sealed class TaskWorker
{
    private static readonly TimeSpan ReportInterval = TimeSpan.FromSeconds(1);

    private readonly ServeRequestOptions request;
    private readonly bool parseOnly;
    private readonly DownloadTask task;
    private readonly Stream output;
    private readonly object gate = new();
    private readonly SemaphoreSlim granted = new(0);
    private readonly List<string> failedVideos = [];
    private TaskProgress reported = new(null, null, null, null, 0, 0, 0, []);
    private int reportedFiles;
    private int video;
    private int videoCount;

    private TaskWorker(TaskEnvelope envelope, Stream output)
    {
        this.output = output;
        request = envelope.Request;
        parseOnly = envelope.ParseOnly;
        task = new DownloadTask(envelope.Id, "", request.Url, DateTimeOffset.Now.ToUnixTimeSeconds())
        {
            Changed = Report,
            Claim = Claim,
            PageFinished = (_, _, error) =>
            {
                if (error is not null) ExceptionDispatchInfo.Throw(error);
            }
        };
    }

    internal static async Task<int> RunAsync()
    {
        var encoding = new UTF8Encoding(false);
        Console.OutputEncoding = encoding;
        Console.CancelKeyPress += (_, e) => e.Cancel = true;
        var input = new StreamReader(Console.OpenStandardInput(), encoding);
        TaskProcessTree.Own();
        if (input.ReadLine() is not { } line) return 1;
        var envelope = TaskEnvelope.Read(line);
        UiText.English = envelope.English;
        Logger.Tag = envelope.Id;
        Config.DEBUG_LOG = Program.ServerDebug = envelope.Debug;
        Config.ALLOW_INSECURE_TLS = envelope.AllowInsecureTls;
        Config.COOKIE_ALLOWED_DOMAINS = envelope.CookieAllowedDomains;
        Config.MAX_GRPC_MESSAGE_BYTES = envelope.MaxGrpcMessageBytes;
        var worker = new TaskWorker(envelope, Console.OpenStandardError());
        new Thread(() => worker.ReadGrants(input)) { IsBackground = true }.Start();
        return await worker.WorkAsync();
    }

    private void ReadGrants(StreamReader input)
    {
        while (input.ReadLine() is not null) granted.Release();
        TaskProcessTree.KillOwn();
    }

    private async Task<int> WorkAsync()
    {
        string? error = null;
        TaskResult? parsed = null;
        using (new Timer(_ => Report(), null, ReportInterval, ReportInterval))
        {
            try
            {
                if (parseOnly) parsed = await VideoParser.ParseAsync(request, task);
                else await Program.ExecuteWorkAsync(request, task, prepare: PrepareAsync);
            }
            catch (Exception e)
            {
                error = Describe(e);
                Logger.LogError(Config.DEBUG_LOG ? e.ToString() : error);
                if (failedVideos.Count > 0) error += $" ({string.Join(") (", failedVideos)})";
            }
        }
        Report();
        Send(new TaskMessage(Result: parsed ?? new TaskResult(error is null, error)));
        return error is null ? 0 : 1;
    }

    private Task<PreparedVideoDownload> PrepareAsync(MyOption option) => videoCount == 0
        ? PrepareTaskAsync(option)
        : TrackFailureAsync(option.Url, async () =>
        {
            lock (gate)
            {
                video++;
                task.StartPart(null);
            }
            var prepared = await Program.PrepareVideoAsync(option, null, task);
            return prepared with
            {
                Download = related => TrackFailureAsync(option.Url, async () =>
                {
                    await prepared.Download(related);
                    return true;
                })
            };
        });

    private async Task<PreparedVideoDownload> PrepareTaskAsync(MyOption option)
    {
        var prepared = await Program.PrepareVideoAsync(option, task.SetAid, task);
        if (prepared.Info is SpaceVideoInfo space && option.DownloadAll)
            videoCount = SpaceBatchDownload.ParseUrls(File.ReadLines(space.UrlListFilePath)).Count;
        return prepared;
    }

    private async Task<TResult> TrackFailureAsync<TResult>(string url, Func<Task<TResult>> work)
    {
        try
        {
            return await work();
        }
        catch (Exception e)
        {
            failedVideos.Add(T($"{url}：{Describe(e)}", $"{url}: {Describe(e)}"));
            throw;
        }
    }

    private string Describe(Exception error)
        => ErrorText.Describe(error is PageDownloadBatchException && task.Part is { Total: 1 }
            ? error.InnerException!.InnerException! : error);

    private IDisposable Claim(string name)
    {
        Send(new TaskMessage(Claim: name));
        granted.Wait();
        return new TaskClaim(() => Send(new TaskMessage(Release: name)));
    }

    private void Report()
    {
        lock (gate)
        {
            var state = task.CreateSnapshot();
            foreach (var file in state.SavePaths.Skip(reportedFiles)) Send(new TaskMessage(File: file));
            reportedFiles = state.SavePaths.Count;
            var current = videoCount == 0 ? state.Part : video == 0 ? null : new TaskPart(video, videoCount);
            var progress = state.Part is { } part ? (part.Index - 1 + state.PartProgress) / part.Total : 0;
            if (videoCount > 0) progress = Math.Max(0, video - 1 + progress) / videoCount;
            var next = new TaskProgress(NullIfEmpty(state.Aid), state.Title, NullIfEmpty(state.Pic), current,
                Math.Max(reported.Progress, progress), state.DownloadSpeed, (long)state.TotalDownloadedBytes, reported.Files);
            if (next == reported) return;
            reported = next;
            Send(new TaskMessage(Progress: next));
        }
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;

    private void Send(TaskMessage message)
    {
        var line = Encoding.UTF8.GetBytes(message.Write());
        lock (output)
        {
            output.Write(line);
            output.Flush();
        }
    }
}

internal static class TaskProcessTree
{
    private const int KillSignal = 9;
    private const int StandardInput = -10;
    private const int CurrentProcess = -1;
    private const int ExtendedLimits = 9;
    private const uint KillOnJobClose = 0x2000;

    private static bool ownsGroup;

    internal static void Own()
    {
        if (!OperatingSystem.IsWindows())
        {
            ownsGroup = setpgid(0, 0) == 0;
            return;
        }

        SetStdHandle(StandardInput, 0);
        var limits = new JobLimits { Flags = KillOnJobClose };
        var job = CreateJobObjectW(0, 0);
        SetInformationJobObject(job, ExtendedLimits, ref limits, Unsafe.SizeOf<JobLimits>());
        AssignProcessToJobObject(job, CurrentProcess);
    }

    internal static void KillOwn()
    {
        if (ownsGroup) kill(0, KillSignal);
        Process.GetCurrentProcess().Kill();
    }

    internal static void KillRest(int processId)
    {
        if (!OperatingSystem.IsWindows()) kill(-processId, KillSignal);
    }

    [StructLayout(LayoutKind.Explicit, Size = 144)]
    private struct JobLimits
    {
        [FieldOffset(16)] internal uint Flags;
    }

    [DllImport("libc")]
    private static extern int setpgid(int process, int group);

    [DllImport("libc")]
    private static extern int kill(int process, int signal);

    [DllImport("kernel32.dll")]
    private static extern int SetStdHandle(int kind, nint handle);

    [DllImport("kernel32.dll")]
    private static extern nint CreateJobObjectW(nint attributes, nint name);

    [DllImport("kernel32.dll")]
    private static extern int SetInformationJobObject(nint job, int kind, ref JobLimits limits, int size);

    [DllImport("kernel32.dll")]
    private static extern int AssignProcessToJobObject(nint job, nint process);
}
