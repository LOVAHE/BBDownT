using System.Collections.Concurrent;
using System.Net;
using BBDownT.Core;
using static BBDownT.Core.Entity.Entity;

namespace BBDownT.Tests;

public class DownloadNodesTests
{
    private const string Cosov = "http://upos-sz-mirrorcosov.bilivideo.com/upgcxcode/1/2/3-1-30080.m4s?os=cosovbv&upsig=one";
    private const string Akamai = "http://upos-hz-mirrorakam.akamaized.net/upgcxcode/1/2/3-1-30080.m4s?os=akam&upsig=two&hdnts=exp=1~hmac=x";
    private const string Host08c = "upos-sz-mirror08c.bilivideo.com";

    [Fact]
    public void NodesHaveUniqueNamesAndHosts()
    {
        Assert.Equal(DownloadNodes.All.Count, DownloadNodes.All.Select(node => node.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(DownloadNodes.All.Count, DownloadNodes.All.Select(node => node.Host).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.NotNull(DownloadNodes.Find(DownloadNodes.DefaultHost));
    }

    [Theory]
    [InlineData("08c", Host08c)]
    [InlineData(" 08C ", Host08c)]
    [InlineData(Host08c, Host08c)]
    [InlineData("cdn.example.test:8080", "cdn.example.test:8080")]
    public void NamesResolveToHostsAndCustomHostsStay(string value, string expected)
    {
        Assert.Null(DownloadNodes.Validate(value));
        Assert.Equal(expected, DownloadNodes.ResolveHost(value));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("127.0.0.1:18231")]
    [InlineData("localhost")]
    [InlineData("mycdn")]
    [InlineData("mycdn:8080")]
    public void EmptyAndLocalHostsAreAccepted(string? value) => Assert.Null(DownloadNodes.Validate(value));

    [Theory]
    [InlineData("https://cdn.example.test")]
    [InlineData("cdn.example.test/path")]
    [InlineData("cdn.example.test?x=1")]
    [InlineData("cdn example.test")]
    public void MalformedNodeAddressesAreRejected(string value)
    {
        Assert.Contains(value, DownloadNodes.Validate(value));
        Assert.Contains(value, Program.ValidateWorkOptions(new MyOption { Url = "BV1", UposHost = value }));
    }

    [Fact]
    public void RoutingKeepsTheSignatureTheApiGaveForThatHost()
    {
        Assert.Equal(Cosov.Replace("upos-sz-mirrorcosov.bilivideo.com", Host08c), DownloadNodes.Route(Cosov, [Cosov, Akamai], Host08c));
        Assert.Equal(Akamai, DownloadNodes.Route(Cosov, [Cosov, Akamai], "upos-hz-mirrorakam.akamaized.net"));
        Assert.Null(DownloadNodes.Route(Cosov, [Cosov], "upos-hz-mirrorakam.akamaized.net"));
    }

    [Theory]
    [InlineData("08c", "upos-sz-mirror08c.bilivideo.com")]
    [InlineData("akamai", "upos-sz-mirrorcosov.bilivideo.com")]
    public void DownloadsUseTheChosenNodeOrKeepTheOriginal(string node, string expected)
    {
        var video = new Video { id = "80", dfn = "1080P", codecs = "AVC", baseUrl = Cosov, urls = [Cosov] };

        Program.HandlePcdn(new MyOption { UposHost = node }, video, null);

        Assert.Equal(expected, new Uri(video.baseUrl).Host);
    }

    [Theory]
    [InlineData(true, false, Akamai, Cosov, "音频")]
    [InlineData(false, true, Cosov, Akamai, null)]
    [InlineData(false, false, Cosov, Cosov, "该视频不支持此节点，已使用原节点")]
    public void OnlyStreamsWithoutAnAddressOnTheNodeKeepTheOriginal(
        bool videoOffered, bool audioOffered, string expectedVideo, string expectedAudio, string? warning)
    {
        var video = new Video { id = "80", dfn = "1080P", codecs = "AVC", baseUrl = Cosov, urls = videoOffered ? [Cosov, Akamai] : [Cosov] };
        var audio = new Audio { id = "30280", dfn = "30280", codecs = "M4A", bandwith = 128, dur = 1, baseUrl = Cosov, urls = audioOffered ? [Cosov, Akamai] : [Cosov] };
        var problems = Logger.CaptureProblems();

        Program.HandlePcdn(new MyOption { UposHost = "akamai" }, video, audio);

        Assert.Equal(expectedVideo, video.baseUrl);
        Assert.Equal(expectedAudio, audio.baseUrl);
        if (warning is not null) Assert.Contains(warning, problems.Warning);
    }

    [Fact]
    public void ParsedTracksKeepEveryAddressTheApiReturned()
    {
        var root = Parser.ParseJsonRoot($$$"""
            {"dash":{"video":[{"id":80,"base_url":"{{{Cosov}}}","backup_url":["{{{Akamai}}}"],"bandwidth":1000,"codecid":7}],
              "audio":[{"id":30280,"base_url":"{{{Akamai}}}","backup_url":null,"bandwidth":1000,"codecs":"mp4a.40.2"}]}}
            """);
        var result = new BBDownT.Core.Entity.ParsedResult();

        PlayResponseMapper.MapDashVideos(root, result, 1, true, false, _ => false);
        PlayResponseMapper.MapDashAudioAndDubbing(root, root, result, 1, "1", "2", true, false, false, _ => false);

        Assert.Equal([Cosov, Akamai], Assert.Single(result.VideoTracks).urls);
        Assert.Equal([Akamai], Assert.Single(result.AudioTracks).urls);
    }

    [Fact]
    public void AppTracksKeepEveryAddressTheApiReturned()
    {
        var root = Parser.ParseJsonRoot($$$"""
            {"data":{"video_info":{"timelength":1000,
              "stream_list":[{"stream_info":{"quality":80},"dash_video":{"base_url":"{{{Cosov}}}","backup_url":["{{{Akamai}}}"],"bandwidth":1000,"codecid":7}}],
              "dash_audio":[{"id":30280,"base_url":"{{{Cosov}}}","backup_url":["{{{Akamai}}}"],"bandwidth":1000}]
            } } }
            """);
        var result = new BBDownT.Core.Entity.ParsedResult();

        PlayResponseMapper.MapIntl(root, result, _ => false);

        Assert.Equal([Cosov, Akamai], Assert.Single(result.VideoTracks).urls);
        Assert.Equal([Cosov, Akamai], Assert.Single(result.AudioTracks).urls);
    }

    [Fact]
    public async Task SpeedTest_SplitsTheSampleAcrossConnections()
    {
        var ranges = new ConcurrentBag<(long From, long To)>();
        using var client = new HttpClient(new Handler(request =>
        {
            var range = Assert.Single(request.Headers.Range!.Ranges);
            ranges.Add((range.From!.Value, range.To!.Value));
            return new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent(new byte[range.To.Value - range.From.Value + 1]) };
        }));

        var speed = await NodeSpeedTest.MeasureAsync(Cosov, 1600, client, TimeSpan.FromSeconds(30), default);

        Assert.Null(speed.Problem);
        Assert.False(speed.Unstable);
        Assert.True(speed.BytesPerSecond > 0);
        Assert.Equal(Enumerable.Range(0, 16).Select(i => (i * 100L, i * 100L + 99)), ranges.OrderBy(range => range.From));
    }

    [Fact]
    public async Task SpeedTest_ReportsRefusedUnreachableAndSlowNodes()
    {
        using var refused = new HttpClient(new Handler(_ => new HttpResponseMessage(HttpStatusCode.Forbidden)));
        using var unreachable = new HttpClient(new Handler(_ => throw new HttpRequestException("no route")));
        using var stalled = new HttpClient(new StalledHandler());

        Assert.Contains("403", (await NodeSpeedTest.MeasureAsync(Cosov, 1600, refused, TimeSpan.FromSeconds(30), default)).Problem);
        Assert.NotNull((await NodeSpeedTest.MeasureAsync(Cosov, 1600, unreachable, TimeSpan.FromSeconds(30), default)).Problem);
        Assert.NotNull((await NodeSpeedTest.MeasureAsync(Cosov, 1600, stalled, TimeSpan.FromMilliseconds(50), default)).Problem);
        using var cancel = new CancellationTokenSource(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => NodeSpeedTest.MeasureAsync(Cosov, 1600, stalled, TimeSpan.FromSeconds(30), cancel.Token));
    }

    [Fact]
    public async Task SpeedTest_StopsEveryConnectionOnceTheLimitIsReached()
    {
        var sent = 0L;
        using var client = new HttpClient(new Handler(_ => new HttpResponseMessage(HttpStatusCode.PartialContent)
        {
            Content = new StreamContent(new EndlessStream(count => Interlocked.Add(ref sent, count)))
        }));

        var speed = await NodeSpeedTest.MeasureAsync(Cosov, NodeSpeedTest.BytesPerNode * 10, client, TimeSpan.FromSeconds(30), default);

        Assert.False(speed.Unstable);
        Assert.InRange(sent, NodeSpeedTest.BytesPerNode, NodeSpeedTest.BytesPerNode + 16 * 65536);
    }

    [Fact]
    public async Task SpeedTest_MarksNodesWhereOnlySomeConnectionsAnswer()
    {
        using var client = new HttpClient(new StalledHandler(request => request.Headers.Range!.Ranges.Single().From >= 200));

        var speed = await NodeSpeedTest.MeasureAsync(Cosov, 1600, client, TimeSpan.FromMilliseconds(200), default);

        Assert.Null(speed.Problem);
        Assert.True(speed.BytesPerSecond > 0);
        Assert.True(speed.Unstable);
    }

    [Fact]
    public async Task SpeedTest_UsesTheNextSampleAndSkipsNodesTheApiDidNotOffer()
    {
        var samples = 0;
        var hosts = new ConcurrentBag<string>();
        using var client = new HttpClient(new Handler(request =>
        {
            hosts.Add(request.RequestUri!.Host);
            return new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent(new byte[10]) };
        }));
        var results = new Dictionary<string, NodeSpeed>();

        await NodeSpeedTest.RunAsync([DownloadNodes.Find("08c")!, DownloadNodes.Find("akamai")!], _ => { },
            (node, speed) => results[node.Id] = speed, default, client,
            _ => Task.FromResult(samples++ == 0 ? "{\"code\":-404,\"message\":\"啥都木有\"}"
                : $$$$"""{"data":{"dash":{"video":[{"base_url":"http://small.test/a","size":5},{"base_url":"{{{{Cosov}}}}","size":1600}]}}}"""));

        Assert.Equal(2, samples);
        Assert.Equal([Host08c], hosts.Distinct());
        Assert.Null(results["08c"].Problem);
        Assert.NotNull(results["akamai"].Problem);
    }

    [Fact]
    public void NodeListPutsTheFastestStableNodeFirstAndUnusableLast()
    {
        var speeds = new Dictionary<string, NodeSpeed>
        {
            ["ali"] = new(0, "x"), ["hwb"] = new(20_000_000, Unstable: true), ["cosov"] = new(5_000_000), ["08c"] = new(9_000_000)
        };

        var sorted = TuiApp.NodeRows("cdn.example.test", speeds, null, sorted: true);
        var untouched = TuiApp.NodeRows("", speeds, "coso1", sorted: false);

        Assert.Equal(["", "08c", "cosov", "hwb"], sorted.Take(4).Select(row => row.Key));
        Assert.Equal(["hwb", "ali"], sorted.Where(row => row.State.Length > 0).Select(row => row.Key));
        Assert.Equal("ali", sorted[^2].Key);
        Assert.Equal("cdn.example.test", sorted[^1].Detail);
        Assert.Equal(DownloadNodes.All.Select(node => node.Id), untouched.Skip(1).SkipLast(1).Select(row => row.Key));
        Assert.Equal(UiText.T("测速中", "testing"), untouched.Single(row => row.Key == "coso1").State);
    }

    [Theory]
    [InlineData(80, true)]
    [InlineData(34, false)]
    public void NarrowNodeListsKeepTheSpeedAndDropTheProvider(int room, bool provider)
    {
        var speeds = new Dictionary<string, NodeSpeed> { ["ali"] = new(0, "HTTP 403"), ["hwb"] = new(20_000_000, Unstable: true), ["cosov"] = new(98_000_000) };

        var texts = TuiApp.NodeTexts(TuiApp.NodeRows("", speeds, null, sorted: true), room);

        var fastest = texts.Single(text => text.StartsWith("cosov", StringComparison.Ordinal));
        Assert.EndsWith("93.5 MB/s", fastest);
        Assert.Equal(provider, fastest.Contains(DownloadNodes.Find("cosov")!.ProviderName));
        Assert.Contains(texts, text => text.Contains("19.1 MB/s") && text.EndsWith(UiText.T("不稳定", "unstable"), StringComparison.Ordinal));
        Assert.All(texts, text => Assert.InRange(Logger.ProgressLine.GetDisplayWidth(text), 0, room));
    }

    [Theory]
    [InlineData(13_946_061, "13.3 MB/s")]
    [InlineData(37_000, "36 KB/s")]
    public void SpeedsUseAReadableUnit(double bytesPerSecond, string expected) =>
        Assert.Equal(expected, NodeSpeedTest.DescribeSpeed(new NodeSpeed(bytesPerSecond)));

    [Fact]
    public async Task NodesCommand_ReturnsItsExitCodeWithoutDownloading()
    {
        var calls = 0;
        var exit = await Program.InvokeCommandLineAsync(["nodes"],
            _ => throw new Exception("Download must not run"),
            () => throw new Exception("Migration must not run"),
            nodes: _ => { calls++; return Task.FromResult(3); });

        Assert.Equal(3, exit);
        Assert.Equal(1, calls);
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }

    private sealed class EndlessStream(Action<int> onRead) : MemoryStream
    {
        public override bool CanRead => true;

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            onRead(buffer.Length);
            return buffer.Length;
        }
    }

    private sealed class StalledHandler(Func<HttpRequestMessage, bool>? stalls = null) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (stalls?.Invoke(request) ?? true) await Task.Delay(Timeout.Infinite, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent(new byte[100]) };
        }
    }
}
