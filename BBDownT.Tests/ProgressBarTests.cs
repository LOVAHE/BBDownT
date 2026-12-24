namespace BBDownT.Tests;

public class ProgressBarTests
{
    [Fact]
    public void Dispose_RecordsFinalBytesWithoutReportingThemAsSpeed()
    {
        var task = new DownloadTask("episode", "https://example.test/episode", 0);
        task.ReportDownloadedBytes(1000, 1000);
        using (var progress = new ProgressBar(task))
        {
            progress.ReportDownload(0.5, 10);
        }

        var snapshot = task.CreateSnapshot();
        Assert.Equal(1010, snapshot.TotalDownloadedBytes);
        Assert.Equal(0, snapshot.DownloadSpeed);
    }

    [Theory]
    [InlineData(double.NaN, 0)]
    [InlineData(-0.1, 0)]
    [InlineData(0.5, 0.5)]
    [InlineData(1.1, 1)]
    public void NormalizeProgress_AlwaysReturnsFiniteUnitInterval(double input, double expected)
    {
        var progress = ProgressBar.NormalizeProgress(input);

        Assert.Equal(expected, progress);
        Assert.True(double.IsFinite(progress));
    }
}
