using BBDownT.Core;

namespace BBDownT.Tests;

public class ServerLogTests
{
    [Fact]
    public void Tag_FollowsThePrefixOfEveryLogLine()
    {
        using var output = new StringWriter();
        WithConsole(output, () =>
        {
            Logger.Tag = "ab12cd34";
            Logger.Log("normal");
            Logger.LogError("error");
            Logger.LogWarn("warning");
            Logger.LogDebug("{0}", "debug");
            Logger.LogColor("untimed", time: false);
        });

        var lines = output.ToString().Split(Environment.NewLine);
        Assert.All(lines[..4], line => Assert.Matches(@"^\[[-\d]{10} [\d:.]{12}\] - \[ab12cd34\] \w+$", line));
        Assert.Equal(new string(' ', 28) + "[ab12cd34] untimed", lines[4]);
    }

    [Fact]
    public void Relay_BetweenProgressUpdates_PrintsTheRedactedLineAndKeepsTheProgress()
    {
        using var output = new StringWriter();
        WithConsole(output, () =>
        {
            using var progress = Logger.RegisterProgressLine(output);
            progress.Update("50%");
            Logger.Relay("child {0} SESSDATA=secret; done");
            progress.Update("60%");
            Assert.Equal($"50%\b\b\b   \b\b\bchild {{0}} SESSDATA=<redacted>; done{Environment.NewLine}60%", output.ToString());
        });
    }

    [Fact]
    public void UnwritableConsole_DoesNotStopLoggingProgressOrFailureReports()
    {
        using var output = new BrokenWriter();
        WithConsole(output, () =>
        {
            using (var progress = new ProgressBar(output))
            {
                progress.RefreshDisplay();
                output.Broken = true;
                progress.ReportDownload(0.5, 0);
                progress.RefreshDisplay();
                Logger.LogWarn("lost");
                Logger.Relay("lost");
            }

            Assert.Equal("reason", Program.PrintFailure(new InvalidOperationException("reason"), "header"));

            output.Broken = false;
            Logger.LogWarn("visible again", time: false);
        });

        Assert.EndsWith(new string(' ', 28) + "visible again" + Environment.NewLine, output.ToString());
        Assert.DoesNotContain("lost", output.ToString());
    }

    private static void WithConsole(TextWriter output, Action action)
    {
        var originalOutput = Console.Out;
        var originalDebug = Config.DEBUG_LOG;
        try
        {
            Console.SetOut(output);
            Config.DEBUG_LOG = true;
            action();
        }
        finally
        {
            Console.SetOut(originalOutput);
            Config.DEBUG_LOG = originalDebug;
            Logger.Tag = null;
        }
    }

    private sealed class BrokenWriter : StringWriter
    {
        internal bool Broken { get; set; }

        public override void Write(string? value)
        {
            if (Broken) throw new IOException();
            base.Write(value);
        }

        public override void WriteLine()
        {
            if (Broken) throw new IOException();
            base.WriteLine();
        }
    }
}
