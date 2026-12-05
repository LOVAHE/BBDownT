namespace BBDownT.Tests;

public class Aria2cProgressTests
{
    [Theory]
    [InlineData("[#2089b0 1.2MiB/16MiB(7%) CN:16 DL:1.1MiB ETA:12s]", 1258291L, 0.075)]
    [InlineData("[#a1 512KiB/1.0GiB(0%) CN:4 DL:300KiB]", 524288L, 0.0005)]
    [InlineData("[#b2 33MiB/33MiB(100%) CN:1 DL:0B]", 34603008L, 1.0)]
    public void SummaryLine_IsParsed(string line, long completed, double value)
    {
        var progress = BBDownTAria2c.ParseProgress(line);

        Assert.NotNull(progress);
        Assert.Equal(completed, progress.Value.Completed);
        Assert.Equal(value, progress.Value.Value, 3);
    }

    [Fact]
    public void FailureReason_PicksTheHttpStatus()
    {
        Assert.Equal("服务器返回 HTTP 403",
            BBDownTAria2c.FailureReason("  -> [HttpSkipResponseCommand.cc:239] errorCode=22 The response status is not successful. status=403"));
        Assert.Null(BBDownTAria2c.FailureReason("aria2 will resume download if the transfer is restarted."));
    }

    [Theory]
    [InlineData("*** Download Progress Summary as of Sat Dec  5 10:07:48 2026 ***")]
    [InlineData("FILE: /tmp/video.mp4")]
    [InlineData("")]
    public void OtherLines_AreIgnored(string line)
    {
        Assert.Null(BBDownTAria2c.ParseProgress(line));
    }
}
