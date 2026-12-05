using System.Net;
using System.Net.Http.Headers;

namespace BBDownT.Tests;

public class MultiThreadDownloadTests
{
    [Fact]
    public async Task SameLengthOldTrackCannotReplaceTheNewResource()
    {
        using var files = new MediaTestDirectory();
        var destination = files.Write("track.mp4", "OLD!");
        var expectedClip = files.FilePath("00000_track.vclip");
        files.FilePath("00000_track.vclip.resume");
        files.FilePath("track.mp4.resume");
        var requests = new List<string>();
        using var client = new HttpClient(new DelegateHandler(request =>
        {
            requests.Add(request.Headers.Range?.ToString() ?? "size probe");
            var response = new HttpResponseMessage(request.Headers.Range is null
                ? HttpStatusCode.OK : HttpStatusCode.PartialContent)
            {
                Content = new ByteArrayContent("NEW!"u8.ToArray())
            };
            if (request.Headers.Range is not null)
                response.Content.Headers.ContentRange = new ContentRangeHeaderValue(0, 3, 4);
            return response;
        }));

        var config = new BBDownTDownloadUtil.DownloadConfig { ResourceIdentity = "track" };
        var manifest = await BBDownTDownloadUtil.MultiThreadDownloadFileAsync(
            "https://cdn.test/new-quality.mp4", destination, config, client);

        Assert.Equal(new[] { "size probe", "bytes=0-3" }, requests);
        Assert.Equal(new[] { expectedClip }, manifest);
        Assert.Equal("OLD!", File.ReadAllText(destination));
        await BBDownTDownloadUtil.MergeTrackClipsAsync(manifest, destination, config);
        Assert.Equal("NEW!", File.ReadAllText(destination));
        Assert.False(File.Exists(expectedClip));
    }

    [Fact]
    public async Task ClipsServedFromAnotherCdnVariant_FallBackToOneWholeDownload()
    {
        using var files = new MediaTestDirectory();
        var destination = files.FilePath("track.mp4");
        files.FilePath("track.mp4.tmp");
        files.FilePath("track.mp4.tmp.resume");
        files.FilePath("track.mp4.resume");
        files.FilePath("00000_track.vclip");
        files.FilePath("00000_track.vclip.resume");
        files.FilePath("00001_track.vclip");
        files.FilePath("00001_track.vclip.resume");
        var body = "ABCDEFGH"u8.ToArray();
        using var client = new HttpClient(new DelegateHandler(request =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };
            response.Headers.ETag = new EntityTagHeaderValue(request.Headers.Range is null ? "\"node-a\"" : "\"node-b\"");
            return response;
        }));

        var config = new BBDownTDownloadUtil.DownloadConfig
        {
            ResourceIdentity = "track", ClipSize = 4, RetryDelay = (_, _) => Task.CompletedTask
        };
        var manifest = await BBDownTDownloadUtil.MultiThreadDownloadFileAsync(
            "https://cdn.test/track.mp4", destination, config, client);

        Assert.Empty(manifest);
        Assert.Equal(body, await File.ReadAllBytesAsync(destination));
    }

    [Fact]
    public async Task FailedReplacementPreservesThePreviouslyCompletedTrack()
    {
        using var files = new MediaTestDirectory();
        var destination = files.Write("track.mp4", "OLD!");
        files.FilePath("00000_track.vclip");
        using var client = new HttpClient(new DelegateHandler(request => request.Headers.Range is null
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent("NEW!"u8.ToArray()) }
            : throw new HttpRequestException("new resource unavailable")));

        await Assert.ThrowsAnyAsync<Exception>(() => BBDownTDownloadUtil.MultiThreadDownloadFileAsync(
            "https://cdn.test/new-quality.mp4", destination,
            new() { RetryDelay = (_, _) => Task.CompletedTask }, client));

        Assert.Equal("OLD!", File.ReadAllText(destination));
    }
}
