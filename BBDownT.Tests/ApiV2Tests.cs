using System.CommandLine;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using BBDownT.Server;

namespace BBDownT.Tests;

public class ApiV2Tests
{
    private const string Token = "configured-token";
    private const string Video = """{"url":"BV1xx411c7mD"}""";

    [Fact]
    public async Task EveryConfiguredToken_OpensBothApis()
    {
        await using var server = await RunningServer.StartAsync(new FakeRunner(), Token, otherTokens: ", second-token ,");
        using var client = new HttpClient { BaseAddress = server.Client.BaseAddress };

        async Task<HttpStatusCode[]> OpenWith(string token)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var v1 = await client.GetAsync("/get-tasks/");
            using var v2 = await client.GetAsync("/v2/tasks");
            return [v1.StatusCode, v2.StatusCode];
        }

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK], await OpenWith(Token));
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK], await OpenWith("second-token"));
        Assert.Equal([HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized], await OpenWith("third-token"));
        Assert.Equal([HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized], await OpenWith(""));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(Token)]
    public async Task OneTokenOpensBothApis_AndNeitherWorksWithoutIt(string? configuredToken)
    {
        await using var server = await RunningServer.StartAsync(new FakeRunner(), configuredToken);
        using var anonymous = new HttpClient { BaseAddress = server.Client.BaseAddress };

        using var v1 = await anonymous.GetAsync("/get-tasks/");
        using var v2 = await anonymous.GetAsync("/v2/tasks");
        using var unknown = await anonymous.GetAsync("/v2/unknown");

        Assert.Equal(HttpStatusCode.Unauthorized, v1.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, v2.StatusCode);
        Assert.Equal("application/problem+json", v2.Content.Headers.ContentType?.MediaType);
        Assert.Equal("Bearer", v2.Headers.WwwAuthenticate.ToString());
        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await server.SendAsync("GET", "/v2/tasks")).Status);
        Assert.Equal(HttpStatusCode.OK, (await server.SendAsync("GET", "/get-tasks/")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await server.SendAsync("GET", "/v2/unknown")).Status);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await server.SendAsync("PUT", "/v2/tasks")).Status);
    }

    [Fact]
    public async Task Submit_OverridesTheOperatorsConfigWithTheRequest()
    {
        using var files = new MediaTestDirectory();
        var config = files.Write("test.config", """
            --listen http://127.0.0.1:1
            --cookie SESSDATA=operator
            --sponsor-server https://sponsor.example.test
            --upos-host custom.example.test
            --interactive
            --only-show-info
            --skip-subtitle
            --skip-cover
            --work-dir /elsewhere
            --file-pattern <bvid>
            --multi-file-pattern /elsewhere/<bvid>
            """);
        var rootCommand = CommandLineInvoker.GetRootCommand(_ => Task.CompletedTask);
        rootCommand.Subcommands.Add(new Command("serve") { new Option<string>("--listen") });
        var defaults = CommandLineInvoker.ReadTaskDefaults(rootCommand.Parse(["serve", "--config-file", config]), rootCommand);
        var runner = new FakeRunner();
        await using var server = await RunningServer.StartAsync(runner, Token, defaults, files.Root);

        var (status, _) = await server.SendAsync("POST", "/v2/tasks", Video);
        var inherited = (await runner.NextAsync()).Request;
        await server.SendAsync("POST", "/v2/tasks",
            """{"URL":" BV1xx411c7mD ","SkipSubtitle":false,"skipCover":null,"uposHost":"ali","filePattern":"<aid>"}""");
        var overridden = (await runner.NextAsync()).Request;

        Assert.Equal(HttpStatusCode.Created, status);
        Assert.All([inherited, overridden], request =>
        {
            Assert.Equal("BV1xx411c7mD", request.Url);
            Assert.Equal("SESSDATA=operator", request.Cookie);
            Assert.Equal("https://sponsor.example.test", request.SponsorServer);
            Assert.Equal(files.Root, request.WorkDir);
            Assert.Equal(files.Root, request.RestrictedOutputRoot);
            Assert.False(request.Interactive);
            Assert.False(request.OnlyShowInfo);
            Assert.True(request.SkipCover);
            Assert.Equal("", request.MultiFilePattern);
        });
        Assert.Equal(("custom.example.test", "<bvid>", true), (inherited.UposHost, inherited.FilePattern, inherited.SkipSubtitle));
        Assert.Equal(("ali", "<aid>", false), (overridden.UposHost, overridden.FilePattern, overridden.SkipSubtitle));
    }

    [Theory]
    [InlineData("\"sponsorServer\":\"https://example.test\"", "sponsorServer")]
    [InlineData("\"restrictedOutputRoot\":\"/\"", "restrictedOutputRoot")]
    [InlineData("\"onlyShowInfo\":true", "onlyShowInfo")]
    [InlineData("\"skipCover\":\"true\"", "skipCover")]
    [InlineData("\"delayPerVideo\":1.5", "delayPerVideo")]
    [InlineData("\"filePattern\":\"../<aid>\"", "")]
    [InlineData("\"ffmpegPath\":\"/bin/sh\"", "FFmpegPath")]
    [InlineData("\"uposHost\":\"evil.example.test\"", "Host")]
    [InlineData("\"skipCover\":", "")]
    public async Task Submit_RejectsWhatARequestMayNotSet(string field, string named)
    {
        await using var server = await RunningServer.StartAsync(new FakeRunner(), Token);

        var (status, body) = await server.SendAsync("POST", "/v2/tasks", "{\"url\":\"BV1xx411c7mD\"," + field + "}");

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Contains(named, (string)body!["detail"]!);
        Assert.Equal(0, (int)(await server.SendAsync("GET", "/v2/tasks")).Body!["total"]!);
    }

    [Fact]
    public async Task CancelRetryAndDelete_DependOnTheStateOfTheTask()
    {
        var runner = new FakeRunner();
        await using var server = await RunningServer.StartAsync(runner, Token);
        await using var events = await server.OpenEventsAsync();
        var task = $"/v2/tasks/{(string)(await server.SendAsync("POST", "/v2/tasks", Video)).Body!["id"]!}";
        await runner.NextAsync();

        Assert.Equal(HttpStatusCode.Conflict, (await server.SendAsync("DELETE", task)).Status);
        Assert.Equal(HttpStatusCode.Conflict, (await server.SendAsync("POST", task + "/retry")).Status);
        Assert.Equal(HttpStatusCode.Accepted, (await server.SendAsync("POST", task + "/cancel")).Status);
        await events.UntilAsync(change => (string?)change["status"] == "canceled");
        Assert.Equal(HttpStatusCode.Conflict, (await server.SendAsync("POST", task + "/cancel")).Status);

        Assert.Equal(HttpStatusCode.Accepted, (await server.SendAsync("POST", task + "/retry")).Status);
        (await runner.NextAsync()).Result.SetResult(new TaskResult(true, null));
        await events.UntilAsync(change => (string?)change["status"] == "succeeded");
        Assert.Equal(HttpStatusCode.Conflict, (await server.SendAsync("POST", task + "/retry")).Status);

        foreach (var query in new[] { "?stats=failed", "?status=", "?status=running" })
            Assert.Equal(HttpStatusCode.BadRequest, (await server.SendAsync("DELETE", "/v2/tasks" + query)).Status);
        Assert.Equal(0, (int)(await server.SendAsync("DELETE", "/v2/tasks?status=failed")).Body!["removed"]!);
        Assert.Equal(1, (int)(await server.SendAsync("GET", "/v2/tasks")).Body!["total"]!);

        Assert.Equal(HttpStatusCode.NoContent, (await server.SendAsync("DELETE", task)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await server.SendAsync("GET", task)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await server.SendAsync("POST", task + "/cancel")).Status);
    }

    [Fact]
    public async Task Parse_ListsThePartsFirst_ThenDescribesTheChosenOne()
    {
        var runner = new FakeRunner();
        await using var server = await RunningServer.StartAsync(runner, Token);

        async Task<(HttpStatusCode Status, string Body, ServeRequestOptions Request)> Parse(string path, TaskResult result)
        {
            var parsing = server.SendAsync("POST", path, """{"url":"BV1xx411c7mD","useTvApi":true}""");
            var run = await runner.NextAsync();
            run.Result.SetResult(result);
            var (status, body) = await parsing;
            return (status, body!.ToJsonString(new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }), run.Request);
        }

        var video = await Parse("/v2/parse", new TaskResult(true, null, Parsed));
        Assert.Equal((true, false, ""), (video.Request.UseTvApi, video.Request.SelectPageSpecified, video.Request.SelectPage));
        Assert.Equal(HttpStatusCode.OK, video.Status);
        Assert.Equal("""
            {"videoId":"1","title":"title","description":null,"cover":null,"publishedAt":"1970-01-01T00:00:01+00:00","uploader":{"id":"2","name":"up"},"selectedPart":null,"parts":[{"index":1,"title":"part","duration":60,"bvid":"BV1","cid":"3","episodeId":null}]}
            """, video.Body);

        var part = await Parse("/v2/parse/3", new TaskResult(true, null, Part: ParsedPart));
        Assert.Equal((true, "3"), (part.Request.SelectPageSpecified, part.Request.SelectPage));
        Assert.Equal(HttpStatusCode.OK, part.Status);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""
            {"index":3,"title":"part","duration":60,"bvid":"BV1","cid":"3","episodeId":null,"previewOnly":false,"videos":[{"quality":"1080P","codec":"AVC","resolution":null,"frameRate":null,"bitrate":1000,"size":7680000,"unwatermarked":true,"urls":["video"]}],"audios":[{"codec":"M4A","bitrate":128,"size":983040,"url":"audio"}],"backgroundAudios":[],"dubbings":[{"title":"role","person":"actor","audios":[]}],"audioLanguages":[{"code":"en","title":"English","isAi":true,"isDefault":false,"isCurrent":false}],"subtitles":[{"language":"zh","name":"Chinese","format":"srt","source":"cc","selected":true}],"chapters":[{"title":"chapter","start":0,"end":60}],"skipSegments":[{"start":1.5,"end":2,"category":"sponsor"}]}
            """), JsonNode.Parse(part.Body)), part.Body);

        var failed = await Parse("/v2/parse/3", new TaskResult(false, "reason"));
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "reason"), (failed.Status, (string?)JsonNode.Parse(failed.Body)!["detail"]));
        foreach (var body in new[] { "{}", """{"url":"BV1xx411c7mD","selectPage":"3"}""" })
            Assert.Equal(HttpStatusCode.BadRequest, (await server.SendAsync("POST", "/v2/parse", body)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await server.SendAsync("POST", "/v2/parse/all", Video)).Status);
        Assert.Equal(0, (int)(await server.SendAsync("GET", "/v2/tasks")).Body!["total"]!);
    }

    [Fact]
    public async Task ChangedConcurrency_IsSavedWithoutTouchingTheRestOfTheConfig()
    {
        using var files = new MediaTestDirectory();
        var config = files.Write("BBDownT.Server.config", "# mine\n--server-concurrency 2\n--api-token secret\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(config, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        await using var server = await RunningServer.StartAsync(new FakeRunner(), Token, configFile: config);

        foreach (var concurrency in new[] { 4, 5 })
            Assert.Equal(concurrency, (int)(await server.SendAsync("PATCH", "/v2/server", $$"""{"concurrency":{{concurrency}}}""")).Body!["concurrency"]!);
        Assert.Equal(HttpStatusCode.BadRequest, (await server.SendAsync("PATCH", "/v2/server", """{"concurrency":0}""")).Status);

        Assert.Equal("# mine\n--api-token secret\n--server-concurrency 5\n", await File.ReadAllTextAsync(config));
        if (!OperatingSystem.IsWindows())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(config));
    }

    [Fact]
    public async Task AbandonedParses_MakeRoomForTheNext()
    {
        var runner = new FakeRunner();
        await using var server = await RunningServer.StartAsync(runner, Token);
        using var abandon = new CancellationTokenSource();
        var abandoned = Enumerable.Range(0, ApiV2.MaxConcurrentParses).Select(_ => server.Client.PostAsync("/v2/parse",
            new StringContent(Video, Encoding.UTF8, "application/json"), abandon.Token)).ToArray();
        foreach (var _ in abandoned) await runner.NextAsync();

        var parsing = server.SendAsync("POST", "/v2/parse", Video);
        var next = runner.NextAsync();
        await Task.Delay(200);
        Assert.False(next.IsCompleted);
        abandon.Cancel();
        (await next).Result.SetResult(new TaskResult(true, null, Parsed));

        Assert.Equal(HttpStatusCode.OK, (await parsing).Status);
        foreach (var request in abandoned) await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
    }

    private static readonly ParsedVideo Parsed = new("1", "title", null, null, DateTimeOffset.FromUnixTimeSeconds(1),
        new("2", "up"), null, [new(1, "part", 60, "BV1", "3", null)]);

    private static readonly ParsedPart ParsedPart = new(3, "part", 60, "BV1", "3", null, false,
        [new("1080P", "AVC", null, null, 1000, 7680000, true, ["video"])], [new("M4A", 128, 983040, "audio")], [],
        [new("role", "actor", [])], [new("en", "English", true, false, false)],
        [new("zh", "Chinese", "srt", "cc", true)], [new("chapter", 0, 60)], [new(1.5, 2, "sponsor")]);

    private sealed record Run(ServeRequestOptions Request, TaskCompletionSource<TaskResult> Result);

    private sealed class FakeRunner : ITaskRunner
    {
        private readonly Channel<Run> runs = Channel.CreateUnbounded<Run>();

        public Task<TaskResult> RunAsync(string taskId, ServeRequestOptions request, Action<TaskProgress> report,
            CancellationToken cancellationToken)
        {
            var run = new Run(request, new(TaskCreationOptions.RunContinuationsAsynchronously));
            runs.Writer.TryWrite(run);
            return run.Result.Task.WaitAsync(cancellationToken);
        }

        public Task<TaskResult> ParseAsync(ServeRequestOptions request, CancellationToken cancellationToken)
            => RunAsync("", request, _ => { }, cancellationToken);

        internal Task<Run> NextAsync() => runs.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(30));
    }

    private sealed class EventStream(HttpResponseMessage response, StreamReader reader) : IAsyncDisposable
    {
        internal async Task UntilAsync(Func<JsonNode, bool> matches)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            while (await reader.ReadLineAsync(timeout.Token) is { } line)
                if (line.StartsWith("data: ") && matches(JsonNode.Parse(line["data: ".Length..])!)) return;
            Assert.Fail("The event stream ended early");
        }

        public ValueTask DisposeAsync()
        {
            reader.Dispose();
            response.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class RunningServer(BBDownTApiServer server, Task run, TextWriter console, HttpClient client) : IAsyncDisposable
    {
        internal HttpClient Client => client;

        internal static async Task<RunningServer> StartAsync(ITaskRunner runner, string? token,
            ServeRequestOptions? defaults = null, string? root = null, string otherTokens = "", string? configFile = null)
        {
            var console = Console.Out;
            var output = new StringWriter();
            Console.SetOut(output);
            var server = new BBDownTApiServer(new BBDownTServerOptions { DownloadRoot = root ?? Path.GetTempPath(), ConfigFile = configFile },
                defaults, runner);
            server.SetUpServer();
            var started = new TaskCompletionSource();
            server.App!.Lifetime.ApplicationStarted.Register(started.SetResult);
            var run = Task.Run(() => server.Run("http://127.0.0.1:0", token + otherTokens));
            await await Task.WhenAny(started.Task, run);

            var client = new HttpClient { BaseAddress = new Uri(server.App.Urls.Single()) };
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
                token ?? Regex.Match(output.ToString(), "[0-9a-f]{64}").Value);
            return new RunningServer(server, run, console, client);
        }

        internal async Task<(HttpStatusCode Status, JsonNode? Body)> SendAsync(string method, string path, string? body = null)
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), path);
            if (body is not null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
            using var response = await client.SendAsync(request);
            var text = await response.Content.ReadAsStringAsync();
            if ((int)response.StatusCode >= 400) Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            return (response.StatusCode, text.Length > 0 ? JsonNode.Parse(text) : null);
        }

        internal async Task<EventStream> OpenEventsAsync()
        {
            var response = await client.GetAsync("/v2/events", HttpCompletionOption.ResponseHeadersRead);
            return new EventStream(response, new StreamReader(await response.Content.ReadAsStreamAsync()));
        }

        public async ValueTask DisposeAsync()
        {
            client.Dispose();
            await server.App!.StopAsync();
            await run;
            Console.SetOut(console);
        }
    }
}
