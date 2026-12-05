using static BBDownT.BBDownTDownloadUtil;

namespace BBDownT.Tests;

public class ConcurrentTrackDownloadTests
{
    [Fact]
    public async Task VideoAndAudio_RunAtTheSameTime()
    {
        var bothStarted = new TaskCompletionSource();
        var started = 0;
        Func<DownloadConfig, Task> track = async config =>
        {
            if (Interlocked.Increment(ref started) == 2) bothStarted.SetResult();
            await bothStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), config.CancellationToken);
        };

        await Program.DownloadTracksAsync([track, track], new DownloadConfig { MultiThread = true });

        Assert.Equal(2, started);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public async Task SingleThread_KeepsTracksSequential(bool useAria2c, bool multiThread)
    {
        var active = 0;
        var maxActive = 0;
        Func<DownloadConfig, Task> track = async _ =>
        {
            var now = Interlocked.Increment(ref active);
            maxActive = Math.Max(maxActive, now);
            await Task.Delay(20);
            Interlocked.Decrement(ref active);
        };

        await Program.DownloadTracksAsync([track, track],
            new DownloadConfig { UseAria2c = useAria2c, MultiThread = multiThread });

        Assert.Equal(1, maxActive);
    }

    [Fact]
    public async Task Aria2c_AlsoRunsVideoAndAudioTogether()
    {
        var bothStarted = new TaskCompletionSource();
        var started = 0;
        Func<DownloadConfig, Task> track = async config =>
        {
            if (Interlocked.Increment(ref started) == 2) bothStarted.SetResult();
            await bothStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), config.CancellationToken);
        };

        await Program.DownloadTracksAsync([track, track], new DownloadConfig { UseAria2c = true, MultiThread = true });

        Assert.Equal(2, started);
    }

    [Fact]
    public void CombinedProgress_UsesSizesReportedLater()
    {
        var reports = new List<double>();
        using var group = new CombinedDownloadProgress((value, _, _) => reports.Add(value));
        var video = group.Begin(0);
        var audio = group.Begin(0);

        video.SetTotalLength(300);
        audio.SetTotalLength(100);
        video.ReportDownload(1, 300);
        audio.ReportDownload(0, 0);

        Assert.Equal(0.75, reports[^1], 3);
    }

    [Fact]
    public async Task OneTrackFailing_CancelsTheOtherAndReportsTheRealCause()
    {
        var otherCancelled = false;
        Func<DownloadConfig, Task> failing = async _ =>
        {
            await Task.Delay(10);
            throw new IOException("video failed");
        };
        Func<DownloadConfig, Task> waiting = async config =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(10), config.CancellationToken);
            }
            catch (OperationCanceledException)
            {
                otherCancelled = true;
                throw;
            }
        };

        var error = await Assert.ThrowsAsync<IOException>(() =>
            Program.DownloadTracksAsync([waiting, failing], new DownloadConfig { MultiThread = true }));

        Assert.Equal("video failed", error.Message);
        Assert.True(otherCancelled);
    }

    [Fact]
    public async Task ConcurrentTracks_ShareOneProgressAndConnectionLimit()
    {
        var configs = new List<DownloadConfig>();
        Func<DownloadConfig, Task> track = config =>
        {
            lock (configs) configs.Add(config);
            return Task.CompletedTask;
        };

        await Program.DownloadTracksAsync([track, track], new DownloadConfig { MultiThread = true });

        Assert.Equal(2, configs.Count);
        Assert.NotNull(configs[0].ProgressGroup);
        Assert.Same(configs[0].ProgressGroup, configs[1].ProgressGroup);
        Assert.NotNull(configs[0].ConnectionLimiter);
        Assert.Same(configs[0].ConnectionLimiter, configs[1].ConnectionLimiter);
    }

    [Fact]
    public void CombinedProgress_WeightsTracksBySizeAndSumsBytes()
    {
        var reports = new List<(double Value, long Bytes)>();
        using var group = new CombinedDownloadProgress((value, bytes, _) => reports.Add((value, bytes)));
        var video = group.Begin(300);
        var audio = group.Begin(100);

        video.ReportDownload(1, 300);
        audio.ReportDownload(0.5, 50);

        Assert.Equal(0.875, reports[^1].Value, 3);
        Assert.Equal(350, reports[^1].Bytes);
    }

    [Fact]
    public void CombinedProgress_UsesEqualWeightsWhenASizeIsUnknown()
    {
        var reports = new List<double>();
        using var group = new CombinedDownloadProgress((value, _, _) => reports.Add(value));
        var video = group.Begin(0);
        var audio = group.Begin(100);

        video.ReportDownload(1, 10);
        audio.ReportDownload(0, 0);

        Assert.Equal(0.5, reports[^1], 3);
    }
}
