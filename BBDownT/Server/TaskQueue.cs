using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using BBDownT.Core.Util;

namespace BBDownT.Server;

internal enum TaskAction
{
    Done,
    NotFound,
    WrongState,
    QueueFull
}

internal sealed record TaskEvent(string Id, ServerTask? Task);

internal sealed record QueueCounts(int Running, int Queued);

internal sealed class TaskSubscription : IDisposable
{
    private const int MaxWaitingEvents = 1000;
    private readonly Channel<TaskEvent> channel;
    private readonly Action<TaskSubscription> unsubscribe;

    internal TaskSubscription(IReadOnlyCollection<TaskEvent> current, Action<TaskSubscription> unsubscribe)
    {
        this.unsubscribe = unsubscribe;
        channel = Channel.CreateBounded<TaskEvent>(current.Count + MaxWaitingEvents);
        foreach (var change in current) channel.Writer.TryWrite(change);
    }

    internal ChannelReader<TaskEvent> Events => channel.Reader;

    internal bool TryPublish(TaskEvent change)
    {
        if (channel.Writer.TryWrite(change)) return true;
        Complete();
        return false;
    }

    internal void Complete() => channel.Writer.TryComplete();

    public void Dispose() => unsubscribe(this);
}

internal sealed class TaskQueue
{
    private readonly object stateLock = new();
    private readonly OrderedDictionary<string, Entry> tasks = new();
    private readonly List<Entry> waiting = [];
    private readonly List<Entry> finished = [];
    private readonly List<TaskSubscription> subscriptions = [];
    private readonly ITaskRunner runner;
    private readonly TimeProvider time;
    private readonly int maxQueueLength;
    private readonly int maxFinishedTasks;
    private readonly long finishedRetentionSeconds;
    private int concurrency;
    private int running;
    private bool stopping;
    private Task finishedNotifications = Task.CompletedTask;

    internal TaskQueue(ITaskRunner runner, BBDownTServerOptions options, TimeProvider? time = null)
    {
        this.runner = runner;
        this.time = time ?? TimeProvider.System;
        concurrency = options.Concurrency;
        maxQueueLength = options.MaxQueueLength;
        maxFinishedTasks = options.MaxFinishedTasks;
        finishedRetentionSeconds = options.FinishedTaskRetentionSeconds;
    }

    internal event Action<ServerTask, ServeRequestOptions>? Finished;

    internal int Concurrency
    {
        get
        {
            lock (stateLock)
            {
                return concurrency;
            }
        }
        set
        {
            lock (stateLock)
            {
                concurrency = value;
                StartWaiting();
            }
        }
    }

    internal QueueCounts Counts
    {
        get
        {
            lock (stateLock)
            {
                return new(running, waiting.Count);
            }
        }
    }

    private bool HasRoom => !stopping && waiting.Count < maxQueueLength;

    internal ServerTask? Submit(ServeRequestOptions request)
    {
        lock (stateLock)
        {
            if (!HasRoom) return null;
            string id;
            do
            {
                id = RandomNumberGenerator.GetHexString(8, lowercase: true);
            } while (tasks.ContainsKey(id));

            var entry = new Entry(request, new ServerTask(id, request.Url, ServerTaskStatus.Queued,
                null, null, null, null, 0, 0, 0, [], null, time.GetUtcNow(), null, null));
            tasks.Add(id, entry);
            Enqueue(entry, entry.Task);
            return entry.Task;
        }
    }

    internal IReadOnlyList<ServerTask> List()
    {
        lock (stateLock)
        {
            PruneFinished();
            return tasks.Values.Select(entry => entry.Task).ToArray();
        }
    }

    internal ServerTask? Find(string id)
    {
        lock (stateLock)
        {
            return FindEntry(id)?.Task;
        }
    }

    internal TaskAction Cancel(string id, out ServerTask? task)
    {
        lock (stateLock)
        {
            var entry = FindEntry(id);
            var action = entry is null ? TaskAction.NotFound : CancelEntry(entry) ? TaskAction.Done : TaskAction.WrongState;
            task = entry?.Task;
            return action;
        }
    }

    internal TaskAction Retry(string id, out ServerTask? task)
    {
        lock (stateLock)
        {
            var entry = FindEntry(id);
            task = entry?.Task;
            if (entry is null) return TaskAction.NotFound;
            if (entry.Task.Status is not (ServerTaskStatus.Failed or ServerTaskStatus.Canceled)) return TaskAction.WrongState;
            if (!HasRoom) return TaskAction.QueueFull;
            finished.Remove(entry);
            Enqueue(entry, entry.Task with
            {
                Status = ServerTaskStatus.Queued,
                Current = null,
                Progress = 0,
                DownloadedBytes = 0,
                Files = [],
                Error = null,
                StartedAt = null,
                FinishedAt = null
            });
            task = entry.Task;
            return TaskAction.Done;
        }
    }

    internal TaskAction Remove(string id)
    {
        lock (stateLock)
        {
            var entry = FindEntry(id);
            if (entry is null) return TaskAction.NotFound;
            if (entry.Task.FinishedAt is null) return TaskAction.WrongState;
            Forget(entry);
            return TaskAction.Done;
        }
    }

    internal int RemoveFinished(Func<ServerTask, bool> matches)
    {
        lock (stateLock)
        {
            PruneFinished();
            var removed = finished.Where(entry => matches(entry.Task)).ToArray();
            foreach (var entry in removed) Forget(entry);
            return removed.Length;
        }
    }

    internal TaskSubscription Subscribe()
    {
        lock (stateLock)
        {
            var current = tasks.Values.Where(entry => entry.Task.FinishedAt is null)
                .Select(entry => new TaskEvent(entry.Task.Id, entry.Task)).ToArray();
            var subscription = new TaskSubscription(current, Unsubscribe);
            if (stopping) subscription.Complete();
            else subscriptions.Add(subscription);
            return subscription;
        }
    }

    internal async Task StopAsync()
    {
        Task[] runs;
        lock (stateLock)
        {
            stopping = true;
            foreach (var entry in tasks.Values.ToArray()) CancelEntry(entry);
            runs = tasks.Values.Select(entry => entry.Run).OfType<Task>().ToArray();
        }

        await Task.WhenAll(runs);
        Task notifications;
        lock (stateLock)
        {
            foreach (var subscription in subscriptions) subscription.Complete();
            subscriptions.Clear();
            notifications = finishedNotifications;
        }

        await notifications.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    private void Unsubscribe(TaskSubscription subscription)
    {
        lock (stateLock)
        {
            subscriptions.Remove(subscription);
        }
    }

    private void Enqueue(Entry entry, ServerTask task)
    {
        waiting.Add(entry);
        Update(entry, task);
        StartWaiting();
    }

    private void StartWaiting()
    {
        while (running < concurrency && waiting.Count > 0)
        {
            var entry = waiting[0];
            waiting.RemoveAt(0);
            running++;
            var cancellation = new CancellationTokenSource();
            entry.Cancellation = cancellation;
            Update(entry, entry.Task with { Status = ServerTaskStatus.Running, StartedAt = time.GetUtcNow() });
            entry.Run = Task.Run(() => RunAsync(entry, cancellation));
        }
    }

    private async Task RunAsync(Entry entry, CancellationTokenSource cancellation)
    {
        TaskResult result;
        try
        {
            result = await runner.RunAsync(entry.Task.Id, entry.Request,
                progress => Report(entry, cancellation, progress), cancellation.Token);
        }
        catch (Exception e)
        {
            result = new(false, ErrorText.Describe(e));
        }

        lock (stateLock)
        {
            running--;
            if (cancellation.IsCancellationRequested) Finish(entry, ServerTaskStatus.Canceled);
            else if (result.Succeeded) Finish(entry, ServerTaskStatus.Succeeded);
            else Finish(entry, ServerTaskStatus.Failed, result.Error);
            StartWaiting();
        }
    }

    private void Report(Entry entry, CancellationTokenSource cancellation, TaskProgress progress)
    {
        lock (stateLock)
        {
            if (entry.Cancellation != cancellation) return;
            var task = entry.Task;
            Update(entry, task with
            {
                VideoId = progress.VideoId ?? task.VideoId,
                Title = progress.Title ?? task.Title,
                Cover = progress.Cover ?? task.Cover,
                Current = progress.Current,
                Progress = Math.Max(task.Progress, ProgressBar.NormalizeProgress(progress.Progress)),
                Speed = progress.Speed,
                DownloadedBytes = progress.DownloadedBytes,
                Files = progress.Files
            });
        }
    }

    private bool CancelEntry(Entry entry)
    {
        if (waiting.Remove(entry))
        {
            Finish(entry, ServerTaskStatus.Canceled);
            return true;
        }

        _ = entry.Cancellation?.CancelAsync();
        return entry.Cancellation is not null;
    }

    private void Finish(Entry entry, ServerTaskStatus status, string? error = null)
    {
        var task = entry.Task with
        {
            Status = status,
            Progress = status == ServerTaskStatus.Succeeded ? 1 : entry.Task.Progress,
            Speed = 0,
            Error = error,
            FinishedAt = time.GetUtcNow()
        };
        entry.Cancellation = null;
        finished.Add(entry);
        Update(entry, task);
        finishedNotifications = finishedNotifications.ContinueWith(
            _ => Finished?.Invoke(task, entry.Request), TaskScheduler.Default);
        PruneFinished();
    }

    private Entry? FindEntry(string id)
    {
        PruneFinished();
        return tasks.GetValueOrDefault(id);
    }

    private void PruneFinished()
    {
        var oldestAllowed = time.GetUtcNow().ToUnixTimeSeconds() - finishedRetentionSeconds;
        while (finished.Count > 0 && (finished.Count > maxFinishedTasks
            || finished[0].Task.FinishedAt?.ToUnixTimeSeconds() < oldestAllowed))
            Forget(finished[0]);
    }

    private void Forget(Entry entry)
    {
        finished.Remove(entry);
        tasks.Remove(entry.Task.Id);
        Publish(new TaskEvent(entry.Task.Id, null));
    }

    private void Update(Entry entry, ServerTask task)
    {
        entry.Task = task;
        Publish(new TaskEvent(task.Id, task));
    }

    private void Publish(TaskEvent change)
        => subscriptions.RemoveAll(subscription => !subscription.TryPublish(change));

    private sealed class Entry(ServeRequestOptions request, ServerTask task)
    {
        internal ServeRequestOptions Request { get; } = request;
        internal ServerTask Task { get; set; } = task;
        internal CancellationTokenSource? Cancellation { get; set; }
        internal Task? Run { get; set; }
    }
}
