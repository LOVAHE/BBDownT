using System.Reflection;
using BBDownT.Server;

namespace BBDownT.Tests;

public class TaskProcessTests
{
    private const string Page = "42";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    [UnixNonRootFact]
    public async Task ChildrenThatDieHoldingOrWaiting_PassTheClaimOn()
    {
        var claims = new TaskClaims();
        using var cancellation = new CancellationTokenSource();
        var holding = new TaskCompletionSource();
        var claim = Say(new TaskMessage(Claim: Page));
        var succeed = Say(new TaskMessage(Result: new TaskResult(true, null)));

        var holder = RunAsync(claims, $"{claim}; read -r granted; {Say(new TaskMessage(File: "part"))}; sleep 300 & wait",
            _ => holding.TrySetResult(), cancellation.Token);
        await holding.Task.WaitAsync(Timeout);

        var killed = await RunAsync(claims, $"{claim}; kill -9 $$").WaitAsync(Timeout);
        Assert.False(killed.Succeeded);
        Assert.Contains("137", killed.Error);

        var next = RunAsync(claims, $"{claim}; read -r granted; test \"$granted\" = 'granted {Page}' && {succeed}");
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => holder.WaitAsync(Timeout));
        Assert.True((await next.WaitAsync(Timeout)).Succeeded);
    }

    [Fact]
    public void Claims_AreGrantedInOrderToOneClaimantAtATime()
    {
        var claims = new TaskClaims();
        var granted = new List<string>();
        Action<string> first = name => granted.Add("first " + name);
        Action<string> second = name => granted.Add("second " + name);
        Action<string> third = name => granted.Add("third " + name);

        claims.Claim("a", first);
        claims.Claim("a", second);
        claims.Claim("a", third);
        claims.Claim("b", second);
        Assert.Equal(["first a", "second b"], granted);

        claims.ReleaseAll(second);
        Assert.Equal(2, granted.Count);
        claims.ReleaseAll(first);
        claims.Claim("b", first);
        Assert.Equal(["first a", "second b", "third a", "first b"], granted);
    }

    [Fact]
    public void Envelope_CarriesEveryOptionOfATask()
    {
        string[] interactiveOnly =
            [nameof(MyOption.PreferredAudioCodec), nameof(MyOption.PreferredAudioBandwidth), nameof(MyOption.PageTracks)];
        var options = typeof(ServeRequestOptions).GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(option => !interactiveOnly.Contains(option.Name)).ToArray();
        var request = new ServeRequestOptions();
        foreach (var option in options)
        {
            object value = option.PropertyType == typeof(bool) ? !(bool)option.GetValue(request)!
                : option.PropertyType == typeof(int) ? 7 : option.Name;
            option.SetValue(request, value);
        }

        var received = TaskEnvelope.Read(TaskEnvelope.Write("id", false, request)).Request;

        Assert.All(options, option => Assert.Equal((option.Name, option.GetValue(request)), (option.Name, option.GetValue(received))));
    }

    [Fact]
    public void PartProgress_IgnoresSideDownloadsAndNeverFallsBack()
    {
        var task = new DownloadTask("1", "url", 0);
        task.StartPart(new TaskPart(1, 2));
        task.ReportProgress(0.5);
        Assert.Equal(0, task.PartProgress);

        task.StartDownload(1, 2);
        task.ReportProgress(1);
        Assert.Equal(0, task.PartProgress);
        task.ReportProgress(0.5);
        task.ReportProgress(0.2);
        Assert.Equal(0.75, task.PartProgress);
    }

    private static string Say(TaskMessage message) => $"printf '%s\\n' '{message.Write().TrimEnd('\n')}' >&2";

    private static Task<TaskResult> RunAsync(TaskClaims claims, string script, Action<TaskProgress>? report = null,
        CancellationToken cancellationToken = default)
        => new TaskProcess(false, claims, ["/bin/sh", "-c", "read -r envelope; " + script])
            .RunAsync("id", new ServeRequestOptions { Url = "av1" }, report ?? (_ => { }), cancellationToken);
}
