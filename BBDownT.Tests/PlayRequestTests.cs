using BBDownT.Core;

namespace BBDownT.Tests;

public class PlayRequestTests : IDisposable
{
    private readonly string originalKey = Config.WBI;

    public PlayRequestTests() => Config.WBI = WbiKeyTests.MixinKey;

    public void Dispose() => Config.WBI = originalKey;

    [Fact]
    public async Task BangumiWeb_KeepsV2AndOmitsBrowserHint()
    {
        var urls = new List<Uri>();
        const string response = "{\"code\":0,\"result\":{\"play_check\":{\"limit_play_reason\":\"DRM_UNSUPPORTED\"}}}";

        var actual = await Parser.GetPlayJsonAsync("", "ep:808545", "538011486", "1387128145", "808545",
            false, false, false, "0", null, url =>
            {
                urls.Add(new Uri(url));
                return Task.FromResult(response);
            });

        var request = Assert.Single(urls);
        Assert.Equal("/pgc/player/web/v2/playurl", request.AbsolutePath);
        Assert.DoesNotContain("from_client", request.Query);
        Assert.DoesNotContain("drm_tech_type", request.Query);
        Assert.Contains("fnval=4048", request.Query);
        Assert.Contains("qn=0", request.Query);
        Assert.Contains("support_multi_audio=true", request.Query);
        Assert.Equal(response, actual);
    }

    [Theory]
    [InlineData("BV", "/x/player/wbi/playurl")]
    [InlineData("cheese:1", "/pugv/player/web/playurl")]
    public async Task NonPgcWeb_PreservesBrowserHint(string aidOri, string path)
    {
        var requests = new List<Uri>();
        await Parser.GetPlayJsonAsync("", aidOri, "1", "2", "3", false, false, false,
            fetchWeb: url => { requests.Add(new Uri(url)); return Task.FromResult("{}"); });

        var request = Assert.Single(requests);
        Assert.Equal(path, request.AbsolutePath);
        Assert.Contains("from_client=BROWSER", request.Query);
    }

    [Fact]
    public async Task BangumiTv_KeepsItsEndpointAndSigning()
    {
        Uri? request = null;
        await Parser.GetPlayJsonAsync("", "ep:1", "1", "2", "3", true, false, false,
            fetchWeb: url => { request = new Uri(url); return Task.FromResult("{}"); });

        Assert.Equal("/pgc/player/api/playurltv", request!.AbsolutePath);
        Assert.Contains("sign=", request.Query);
        Assert.Contains("ep_id=3", request.Query);
        Assert.DoesNotContain("is_proj", request.Query);
    }

    [Theory]
    [InlineData(false, "&fourk=1&mid=0&")]
    [InlineData(true, "&fourk=1&is_proj=1&mid=0&")]
    public async Task VideoTv_RequestsProjectionStreamsOnlyWhenAsked(bool projection, string expected)
    {
        Uri? request = null;
        await Parser.GetPlayJsonAsync("", "BV", "1", "2", "", true, false, false,
            fetchWeb: url => { request = new Uri(url); return Task.FromResult("{}"); }, tvProjection: projection);

        Assert.Equal("/x/tv/playurl", request!.AbsolutePath);
        Assert.Contains(expected, request.Query);
        Assert.Contains("sign=", request.Query);
    }
}
