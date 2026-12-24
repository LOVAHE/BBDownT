using System.Collections.Concurrent;
using System.Net;
using BBDownT.Core.Entity;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using static BBDownT.Core.Entity.Entity;

namespace BBDownT.Tests;

public class PageDownloadTests
{
    [Theory]
    [InlineData("favId:1:2", "9", "ep:9")]
    [InlineData("favId:1:2", "", "favId:1:2")]
    [InlineData("cheese:9", "9", "cheese:9")]
    [InlineData("1", "9", "1")]
    public void OnlyEpisodesFromFavoritesReplaceTheRequestedId(string fetchedAid, string epid, string expected)
        => Assert.Equal(expected, Program.MediaId(fetchedAid, new Page(1, "1", "2", epid, "Part", 1, 0)));

    [Fact]
    public async Task RefusedNode_IsReplacedByTheOriginalAddressWithoutAskingAgain()
    {
        var requests = new ConcurrentQueue<string>();
        await using var server = await StartServerAsync(requests, refusedHost: "localhost");
        var answers = new StringReader("1\n0\nunused");
        var ids = new List<string>();

        await DownloadAsync(server, new MyOption { Interactive = true }, answers, id =>
        {
            ids.Add(id);
            return ids.Count == 1 ? CreateTracks(server, "80", "64") : CreateTracks(server, "112", "80", "64");
        });

        Assert.Equal(new[] { "ep:9", "ep:9" }, ids);
        Assert.Equal("unused", answers.ReadToEnd());
        Assert.Equal(new[] { "localhost/64", "127.0.0.1/64", "127.0.0.1/audio" }, requests.Distinct());
    }

    [Fact]
    public async Task RefusedPlaybackRequest_KeepsTheChosenNode()
    {
        var requests = new ConcurrentQueue<string>();
        await using var server = await StartServerAsync(requests, refusedHost: null);
        var calls = 0;

        await DownloadAsync(server, new MyOption(), TextReader.Null, _ => calls++ == 0
            ? throw new HttpRequestException("Forbidden", null, HttpStatusCode.Forbidden)
            : CreateTracks(server, "80"));

        Assert.Equal(2, calls);
        Assert.Equal(new[] { "localhost/80", "localhost/audio" }, requests.Distinct());
    }

    [Theory]
    [InlineData(true, 1500000000, true)]
    [InlineData(false, 1500000000, false)]
    [InlineData(true, 0, false)]
    public async Task PublishTime_IsAppliedToSavedFilesOnlyWhenRequestedAndKnown(bool enabled, long publishTime, bool applied)
    {
        await using var server = await StartServerAsync(new(), refusedHost: null);
        var expected = DateTimeOffset.FromUnixTimeSeconds(1500000000).UtcDateTime;

        await DownloadAsync(server, new MyOption { UsePublishTime = enabled }, TextReader.Null, _ => CreateTracks(server, "80"),
            publishTime, path => Assert.Equal(applied, File.GetLastWriteTimeUtc(path) == expected));
    }

    private static async Task DownloadAsync(WebApplication server, MyOption option, TextReader input, Func<string, ParsedResult> fetch,
        long publishTime = 0, Action<string>? check = null)
    {
        using var files = new MediaTestDirectory();
        files.CreateDirectory("1");
        var video = files.FilePath("1/1.P1.2.mp4");
        var audio = files.FilePath("1/1.P1.2.m4a");
        files.FilePath("1/1.P1.2.mp4.resume");
        files.FilePath("1/1.P1.2.m4a.resume");
        option.Url = "https://www.bilibili.com/video/av1";
        option.UseIntlApi = option.SkipCover = option.SkipSubtitle = option.SkipMux = true;
        option.MultiThread = false;
        option.UposHost = $"localhost:{Port(server)}";
        var info = new VInfo
        {
            Title = "Video", Desc = "", Pic = "", PubTime = 0, PagesInfo = [new Page(1, "1", "2", "9", "Part", 1, publishTime)]
        };
        var task = new DownloadTask("1", option.Url, 1);
        var previous = (Environment.CurrentDirectory, Console.In);
        try
        {
            Environment.CurrentDirectory = files.Root;
            Console.SetIn(input);
            await Program.DownloadPagesAsync(option, info, new WorkSettings(new(), new(), "", false, [], 0),
                "favId:1:2", "INTL", task, (id, _, _) => Task.FromResult(fetch(id)));

            Assert.Equal(new[] { "1/1.P1.2.mp4", "1/1.P1.2.m4a" }, task.CreateSnapshot().SavePaths);
            Assert.Equal("data", File.ReadAllText(video));
            Assert.Equal("data", File.ReadAllText(audio));
            Array.ForEach([video, audio], path => check?.Invoke(path));
        }
        finally
        {
            Environment.CurrentDirectory = previous.CurrentDirectory;
            Console.SetIn(previous.In);
        }
    }

    private static ParsedResult CreateTracks(WebApplication server, params string[] videos)
    {
        var address = $"http://127.0.0.1:{Port(server)}/";
        return new ParsedResult
        {
            VideoTracks = videos.Select(id => new Video
            {
                id = id, dfn = id, codecs = "AVC", bandwith = 1000, dur = 1, baseUrl = address + id, urls = [address + id]
            }).ToList(),
            AudioTracks =
            [
                new Audio { id = "30280", dfn = "30280", codecs = "M4A", bandwith = 128, dur = 1, baseUrl = address + "audio" }
            ]
        };
    }

    private static int Port(WebApplication server) => new Uri(server.Urls.Single()).Port;

    private static async Task<WebApplication> StartServerAsync(ConcurrentQueue<string> requests, string? refusedHost)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var server = builder.Build();
        server.Run(async context =>
        {
            var host = context.Request.Host.Host;
            requests.Enqueue(host + context.Request.Path);
            if (host == refusedHost)
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
            context.Response.Headers.ETag = "\"version\"";
            context.Response.ContentLength = 4;
            await context.Response.WriteAsync("data");
        });
        await server.StartAsync();
        return server;
    }
}
