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
            requests.Add(request.Headers.Range!.ToString());
            var response = new HttpResponseMessage(HttpStatusCode.PartialContent)
            {
                Content = new ByteArrayContent("NEW!"u8.ToArray())
            };
            response.Content.Headers.ContentRange = new ContentRangeHeaderValue(0, 3, 4);
            return response;
        }));

        var config = new BBDownTDownloadUtil.DownloadConfig { ResourceIdentity = "track" };
        var manifest = await BBDownTDownloadUtil.MultiThreadDownloadFileAsync(
            "https://cdn.test/new-quality.mp4", destination, config, client);

        Assert.Equal(new[] { "bytes=0-0", "bytes=0-3" }, requests);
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
            response.Headers.ETag = new EntityTagHeaderValue(request.IsSizeProbe() ? "\"node-a\"" : "\"node-b\"");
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

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, true)]
    [InlineData(false, false, false)]
    public async Task ServerWithoutStableVersionsOrRanges_FallsBackToOneWholeDownload(bool tagsProbe, bool tagsFirstClip, bool servesRanges)
    {
        using var files = new MediaTestDirectory();
        var destination = files.FilePath("track.mp4");
        foreach (var name in new[] { "track.mp4", "track.mp4.tmp", "00000_track.vclip", "00001_track.vclip" })
        {
            files.FilePath(name);
            files.FilePath(name + ".resume");
        }
        var body = "ABCDEFGH"u8.ToArray();
        using var client = new HttpClient(new DelegateHandler(request =>
        {
            var range = request.Headers.Range!.Ranges.Single();
            var (from, to) = ((int)range.From!, (int)range.To!);
            var probe = request.IsSizeProbe();
            var partial = servesRanges && !probe;
            var response = new HttpResponseMessage(partial ? HttpStatusCode.PartialContent : HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(partial ? body[from..(to + 1)] : body)
            };
            if (partial) response.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, to, body.Length);
            if (probe ? tagsProbe : tagsFirstClip && to == 3) response.Headers.ETag = new EntityTagHeaderValue("\"v1\"");
            else response.Content.Headers.LastModified = DateTimeOffset.UnixEpoch;
            return response;
        }));

        var manifest = await BBDownTDownloadUtil.MultiThreadDownloadFileAsync("https://cdn.test/track.mp4", destination,
            new() { ResourceIdentity = "track", ClipSize = 4, RetryDelay = (_, _) => Task.CompletedTask }, client);

        Assert.Empty(manifest);
        Assert.Equal(body, await File.ReadAllBytesAsync(destination));
    }

    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 0)]
    public async Task Md5TagsInAnotherLetterCase_KeepClipsUnlessTheServerRefusesThem(bool servesRanges, int expectedClips)
    {
        using var files = new MediaTestDirectory();
        var destination = files.FilePath("track.mp4");
        foreach (var name in new[] { "track.mp4.tmp", "track.mp4", "00000_track.vclip", "00001_track.vclip" })
            files.FilePath(name + ".resume");
        files.FilePath("track.mp4.tmp");
        files.FilePath("00000_track.vclip");
        files.FilePath("00001_track.vclip");
        var body = "ABCDEFGH"u8.ToArray();
        const string tag = "\"7AB7C65AAC4D3C8E6FBE6575C1E6C497\"";
        using var client = new HttpClient(new DelegateHandler(request =>
        {
            var range = request.Headers.Range?.Ranges.Single();
            var clip = range!.To - range.From == 3;
            var response = clip && servesRanges
                ? new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent(body[(int)range.From!..((int)range.To! + 1)]) }
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };
            if (clip && servesRanges) response.Content.Headers.ContentRange = new ContentRangeHeaderValue(range.From!.Value, range.To!.Value, body.Length);
            response.Headers.ETag = new EntityTagHeaderValue(clip ? tag.ToLowerInvariant() : tag);
            return response;
        }));
        var config = new BBDownTDownloadUtil.DownloadConfig
        {
            ResourceIdentity = "track", ClipSize = 4, RetryDelay = (_, _) => Task.CompletedTask
        };

        var manifest = await BBDownTDownloadUtil.MultiThreadDownloadFileAsync(
            "https://cdn.test/track.mp4", destination, config, client);
        await BBDownTDownloadUtil.MergeTrackClipsAsync(manifest, destination, config);

        Assert.Equal(expectedClips, manifest.Length);
        Assert.Equal(body, await File.ReadAllBytesAsync(destination));
    }

    [Fact]
    public async Task FailedReplacementPreservesThePreviouslyCompletedTrack()
    {
        using var files = new MediaTestDirectory();
        var destination = files.Write("track.mp4", "OLD!");
        files.FilePath("00000_track.vclip");
        using var client = new HttpClient(new DelegateHandler(request => request.IsSizeProbe()
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent("NEW!"u8.ToArray()) }
            : throw new HttpRequestException("new resource unavailable")));

        await Assert.ThrowsAnyAsync<Exception>(() => BBDownTDownloadUtil.MultiThreadDownloadFileAsync(
            "https://cdn.test/new-quality.mp4", destination,
            new() { RetryDelay = (_, _) => Task.CompletedTask }, client));

        Assert.Equal("OLD!", File.ReadAllText(destination));
    }
}
