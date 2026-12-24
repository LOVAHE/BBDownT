using System.Threading.Channels;
using BBDownT.Server;

namespace BBDownT.Tests;

public class TaskQueueTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);
    private readonly ManualRunner runner = new();
    private readonly Channel<ServerTask> finished = Channel.CreateUnbounded<ServerTask>();

    [Fact]
    public async Task ParallelLimit_FollowsConcurrencyWhileTasksRun()
    {
        var queue = CreateQueue(2);
        var ids = Enumerable.Range(0, 5).Select(_ => Submit(queue).Id).ToArray();
        Assert.Equal(ids[..2], RunningIds(queue));

        queue.Concurrency = 3;
        Assert.Equal(ids[..3], RunningIds(queue));

        queue.Concurrency = 1;
        var runs = new[] { await runner.NextAsync(), await runner.NextAsync(), await runner.NextAsync() }
            .ToDictionary(run => run.TaskId);
        Assert.Equal(new QueueCounts(3, 2), queue.Counts);

        runs[ids[0]].End(succeeded: true);
        await NextFinishedAsync();
        Assert.Equal(ids[1..3], RunningIds(queue));

        runs[ids[1]].End(succeeded: false);
        await NextFinishedAsync();
        Assert.Equal([ids[2]], RunningIds(queue));

        runs[ids[2]].End(succeeded: true);
        await NextFinishedAsync();
        Assert.Equal([ids[3]], RunningIds(queue));
        Assert.Equal(ids[3], (await runner.NextAsync()).TaskId);
    }

    [Fact]
    public async Task Cancel_EndsQueuedTaskAtOnceAndRunningTaskWhenItsRunnerReturns()
    {
        var queue = CreateQueue(1);
        var active = Submit(queue);
        var queued = Submit(queue);
        var following = Submit(queue);
        var run = await runner.NextAsync();

        Assert.Equal(TaskAction.Done, queue.Cancel(queued.Id, out var canceled));
        Assert.Equal(ServerTaskStatus.Canceled, canceled!.Status);
        Assert.Equal(queued.Id, (await NextFinishedAsync()).Id);

        Assert.Equal(TaskAction.Done, queue.Cancel(active.Id, out _));
        Assert.Equal(TaskAction.Done, queue.Cancel(active.Id, out var ending));
        Assert.True(run.Token.IsCancellationRequested);
        Assert.Equal(ServerTaskStatus.Running, ending!.Status);
        Assert.Equal(new QueueCounts(1, 1), queue.Counts);

        run.End(succeeded: true);
        Assert.Equal(ServerTaskStatus.Canceled, (await NextFinishedAsync()).Status);
        Assert.Equal(TaskAction.WrongState, queue.Cancel(active.Id, out _));
        Assert.Equal(following.Id, (await runner.NextAsync()).TaskId);
    }

    [Fact]
    public async Task CancelRacingWithCompletion_DecidesTheOutcomeExactlyOnce()
    {
        var queue = CreateQueue(1);
        for (var round = 0; round < 200; round++)
        {
            var id = Submit(queue).Id;
            var run = await runner.NextAsync();
            using var start = new Barrier(2);
            var completion = Task.Run(() =>
            {
                start.SignalAndWait();
                run.End(succeeded: true);
            });
            var cancellation = Task.Run(() =>
            {
                start.SignalAndWait();
                return queue.Cancel(id, out _);
            });
            await completion;

            var expected = await cancellation == TaskAction.Done ? ServerTaskStatus.Canceled : ServerTaskStatus.Succeeded;
            var ended = await NextFinishedAsync();
            Assert.Equal((id, expected), (ended.Id, ended.Status));
            Assert.Equal(expected, queue.Find(id)!.Status);
            Assert.Equal(new QueueCounts(0, 0), queue.Counts);
        }
    }

    [Fact]
    public async Task Retry_StartsOverOnlyAfterThePreviousRunEnded()
    {
        var queue = CreateQueue(1);
        var request = new ServeRequestOptions { Url = "BV1xx411c7mD" };
        var id = queue.Submit(request)!.Id;
        var first = await runner.NextAsync();
        first.Report(0.6);
        first.Report(0.4);
        Assert.Equal(0.6, queue.Find(id)!.Progress);
        first.Throw(new InvalidOperationException("mux failed"));
        var failed = await NextFinishedAsync();
        Assert.Equal((ServerTaskStatus.Failed, "mux failed"), (failed.Status, failed.Error));

        Assert.Equal(TaskAction.Done, queue.Retry(id, out _));
        var second = await runner.NextAsync();
        first.Report(0.9);
        var restarted = queue.Find(id)!;
        Assert.Equal((0, null, null, null), (restarted.Progress, restarted.Current, restarted.Error, restarted.FinishedAt));
        Assert.Same(request, second.Request);

        queue.Cancel(id, out _);
        Assert.Equal(TaskAction.WrongState, queue.Retry(id, out _));
        second.End(succeeded: false);
        await NextFinishedAsync();

        Assert.Equal(TaskAction.Done, queue.Retry(id, out _));
        (await runner.NextAsync()).End(succeeded: true);
        Assert.Equal(ServerTaskStatus.Succeeded, (await NextFinishedAsync()).Status);
        Assert.Equal(TaskAction.WrongState, queue.Retry(id, out _));
    }

    [Fact]
    public async Task StopAsync_CancelsEverythingAndWaitsForRunningTasks()
    {
        var queue = CreateQueue(1);
        var active = Submit(queue);
        var queued = Submit(queue);
        var run = await runner.NextAsync();
        using var subscription = queue.Subscribe();

        var stop = queue.StopAsync();
        queue.Concurrency = 2;
        Assert.True(run.Token.IsCancellationRequested);
        Assert.Equal(new QueueCounts(1, 0), queue.Counts);
        Assert.Null(queue.Submit(new ServeRequestOptions { Url = "BV1xx411c7mD" }));
        Assert.Equal(TaskAction.QueueFull, queue.Retry(queued.Id, out _));
        Assert.False(stop.IsCompleted);

        run.End(succeeded: true);
        await stop.WaitAsync(Patience);

        var changes = await subscription.Events.ReadAllAsync().ToListAsync().AsTask().WaitAsync(Patience);
        Assert.Equal(
            [
                (active.Id, ServerTaskStatus.Running), (queued.Id, ServerTaskStatus.Queued),
                (queued.Id, ServerTaskStatus.Canceled), (active.Id, ServerTaskStatus.Canceled)
            ],
            changes.Select(change => (change.Id, change.Task!.Status)));
        Assert.Equal(2, finished.Reader.Count);
    }

    private TaskQueue CreateQueue(int concurrency)
    {
        var queue = new TaskQueue(runner, new BBDownTServerOptions { Concurrency = concurrency });
        queue.Finished += (task, _) => finished.Writer.TryWrite(task);
        return queue;
    }

    private Task<ServerTask> NextFinishedAsync() => finished.Reader.ReadAsync().AsTask().WaitAsync(Patience);

    private static ServerTask Submit(TaskQueue queue)
        => queue.Submit(new ServeRequestOptions { Url = "BV1xx411c7mD" })!;

    private static IEnumerable<string> RunningIds(TaskQueue queue)
        => queue.List().Where(task => task.Status == ServerTaskStatus.Running).Select(task => task.Id);

    private sealed class ManualRunner : ITaskRunner
    {
        private readonly Channel<ManualRun> runs = Channel.CreateUnbounded<ManualRun>();

        public Task<TaskResult> RunAsync(string taskId, ServeRequestOptions request, Action<TaskProgress> report,
            CancellationToken cancellationToken)
        {
            var run = new ManualRun(taskId, request, report, cancellationToken);
            runs.Writer.TryWrite(run);
            return run.Result;
        }

        public Task<TaskResult> ParseAsync(ServeRequestOptions request, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        internal Task<ManualRun> NextAsync() => runs.Reader.ReadAsync().AsTask().WaitAsync(Patience);
    }

    private sealed class ManualRun(string taskId, ServeRequestOptions request, Action<TaskProgress> report, CancellationToken token)
    {
        private readonly TaskCompletionSource<TaskResult> result = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal string TaskId => taskId;
        internal ServeRequestOptions Request => request;
        internal CancellationToken Token => token;
        internal Task<TaskResult> Result => result.Task;

        internal void Report(double progress) => report(new TaskProgress(null, null, null, new TaskPart(1, 2), progress, 0, 0, []));

        internal void End(bool succeeded) => result.SetResult(new TaskResult(succeeded, succeeded ? null : "failed"));

        internal void Throw(Exception error) => result.SetException(error);
    }
}
