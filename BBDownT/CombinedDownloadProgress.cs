using System;
using System.Collections.Generic;
using System.Linq;

namespace BBDownT;

internal interface IDownloadProgressReporter : IDisposable
{
    void ReportDownload(double value, long transferredBytes, string? status = null);

    void SetTotalLength(long totalLength)
    {
    }
}

internal sealed class CombinedDownloadProgress : IDisposable
{
    private readonly object gate = new();
    private readonly List<Track> tracks = [];
    private readonly Action<double, long, string?> render;
    private readonly IDisposable? owner;

    internal CombinedDownloadProgress(DownloadTask? task)
    {
        var bar = new ProgressBar(task);
        render = bar.ReportDownload;
        owner = bar;
    }

    internal CombinedDownloadProgress(Action<double, long, string?> render)
    {
        this.render = render;
    }

    internal IDownloadProgressReporter Begin(long totalLength)
    {
        lock (gate)
        {
            var track = new Track(this, Math.Max(0, totalLength));
            tracks.Add(track);
            return track;
        }
    }

    private void Publish(string? status)
    {
        double value;
        long bytes;
        lock (gate)
        {
            var sized = tracks.All(track => track.TotalLength > 0);
            double weights = 0, weighted = 0;
            foreach (var track in tracks)
            {
                double weight = sized ? track.TotalLength : 1;
                weights += weight;
                weighted += track.Value * weight;
            }
            value = weights > 0 ? weighted / weights : 0;
            bytes = tracks.Sum(track => track.TransferredBytes);
        }
        render(value, bytes, status);
    }

    public void Dispose() => owner?.Dispose();

    private sealed class Track(CombinedDownloadProgress group, long totalLength) : IDownloadProgressReporter
    {
        internal long TotalLength { get; private set; } = totalLength;

        public void SetTotalLength(long totalLength)
        {
            if (totalLength <= 0) return;
            lock (group.gate) TotalLength = totalLength;
        }
        internal double Value { get; private set; }
        internal long TransferredBytes { get; private set; }

        public void ReportDownload(double value, long transferredBytes, string? status = null)
        {
            lock (group.gate)
            {
                Value = ProgressBar.NormalizeProgress(value);
                TransferredBytes = Math.Max(TransferredBytes, transferredBytes);
            }
            group.Publish(status);
        }

        public void Dispose()
        {
        }
    }
}
