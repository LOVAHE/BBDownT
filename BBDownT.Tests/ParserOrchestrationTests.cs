using BBDownT.Core;
using BBDownT.Core.Entity;
using BBDownT.Core.Util;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BBDownT.Tests;

public class ParserOrchestrationTests
{
    [Theory]
    [InlineData("<script>window.__playinfo__={\"code\":0}</script>", "{\"code\":0}")]
    [InlineData("<html></html>", "{\"code\":-10403,\"message\":\"大会员专享限制\"}")]
    public async Task PremiumEpisode_KeepsTheApiErrorWhenThePageHasNoPlaybackData(string page, string expected)
    {
        var responses = new Queue<string>(["{\"code\":-10403,\"message\":\"大会员专享限制\"}", page]);

        Assert.Equal(expected, await Parser.GetPlayJsonAsync("", "ep:1", "2", "3", "1", false, false, false,
            fetchWeb: _ => Task.FromResult(responses.Dequeue())));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DashPreviewStatus_SurvivesTheQualityRefetch(bool initialPreview)
    {
        var preview = JsonNode.Parse(DashFixture("https://cdn.test/preview-v.m4s", "https://cdn.test/preview-a.m4s"))!;
        preview["data"]!["is_preview"] = 1;
        string[] bodies = initialPreview
            ? [preview.ToJsonString(), "{\"code\":-1}"]
            : [DashFixture("https://cdn.test/full-v.m4s", "https://cdn.test/full-a.m4s"), preview.ToJsonString()];
        var responses = new Queue<string>(bodies);

        var result = await Parser.ExtractTracksWithFetcherAsync("ep:1", "2", "3", false, false, false, "0",
            _ => Task.FromResult(responses.Dequeue()), (_, _) => throw new Exception("No intl requests"));

        Assert.True(result.IsPreviewOnly);
        Assert.Single(result.VideoTracks);
        Assert.Single(result.AudioTracks);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task DurlReplacement_PreviewStatusFollowsTheAcceptedResponse(bool initialPreview, bool finalPreview)
    {
        string Response(bool preview) => $$$"""
            {"result":{"is_preview":{{{(preview ? 1 : 0)}}},"quality":16,"video_codecid":7,
            "durl":[{"url":"https://cdn.test/clip.mp4","size":100,"length":1000}]}}
            """;
        var responses = new Queue<string>([Response(initialPreview), Response(finalPreview)]);

        var result = await Parser.ExtractTracksWithFetcherAsync("ep:1", "2", "3", false, false, false, "0",
            _ => Task.FromResult(responses.Dequeue()), (_, _) => throw new Exception("No intl requests"));

        Assert.Equal(finalPreview, result.IsPreviewOnly);
        Assert.Single(result.Clips);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task IntlAccumulatedTracks_PreserveEitherVariantsPreviewStatus(bool initialPreview, bool finalPreview)
    {
        var initial = JsonNode.Parse(IntlFixture("https://cdn.test/preview-v.m4s", "https://cdn.test/preview-a.m4s"))!;
        initial["data"]!["video_info"]!["is_preview"] = initialPreview;
        var final = JsonNode.Parse(IntlFixture("https://cdn.test/full-v.m4s", "https://cdn.test/full-a.m4s", 80))!;
        final["data"]!["video_info"]!["is_preview"] = finalPreview;

        var result = await Parser.ExtractTracksWithFetcherAsync("ep:1", "2", "3", false, true, false, "0",
            _ => Task.FromResult(initial.ToJsonString()),
            (_, _) => Task.FromResult(final.ToJsonString()));

        Assert.True(result.IsPreviewOnly);
        Assert.Equal(2, result.VideoTracks.Count);
        Assert.Equal(2, result.AudioTracks.Count);
    }

    private const string RiskControlVoucher =
        "{\"code\":0,\"message\":\"OK\",\"data\":{\"v_voucher\":\"voucher-test\"}}";

    [Fact]
    public async Task RiskControlVoucher_StopsAfterBoundedRetries()
    {
        var requests = 0;
        var delays = 0;
        var rotations = 0;

        var response = await Parser.FetchPlayResponseWithRiskControlRetryAsync(
            () =>
            {
                requests++;
                return Task.FromResult(RiskControlVoucher);
            },
            _ =>
            {
                delays++;
                return Task.CompletedTask;
            },
            () =>
            {
                rotations++;
                return true;
            });

        Assert.Equal(RiskControlVoucher, response);
        Assert.Equal(3, requests);
        Assert.Equal(2, delays);
        Assert.Equal(2, rotations);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HdrVivid_MapsReturnedTrackAndRequestsNewMaximum(bool tvApi)
    {
        var requestedQns = new List<string>();
        var result = await Parser.ExtractTracksWithFetcherAsync(
            "BV", "2", "3", tvApi, false, false, "0",
            qn =>
            {
                requestedQns.Add(qn);
                return Task.FromResult(DashFixture(
                    "https://cdn.test/hdr-vivid.m4s",
                    "https://cdn.test/audio.m4s",
                    quality: 129));
            },
            (_, _) => throw new InvalidOperationException("Intl fetch should not run"));

        Assert.Equal(new[] { "0", "129" }, requestedQns);
        var video = Assert.Single(result.VideoTracks);
        Assert.Equal("129", video.id);
        Assert.Equal("HDR Vivid", video.dfn);
        Assert.Equal("https://cdn.test/hdr-vivid.m4s", video.baseUrl);
        Assert.Single(result.AudioTracks);
    }

    [Fact]
    public async Task TvVideo_KeepsUnwatermarkedFullHdWithoutProjection()
    {
        var tv = TvFixture([112, 80, 64], [false, false, false], (80, 1352, "tv-1080"), (64, 860, "tv-720"));

        var result = await ExtractTvAsync("BV", tv, _ => throw new InvalidOperationException("Projection should not run"));

        Assert.Equal(new[] { "tv-1080", "tv-720" }, result.VideoTracks.Select(video => video.baseUrl));
        Assert.All(result.VideoTracks, video => Assert.True(video.unwatermarked));
    }

    [Fact]
    public async Task TvVideo_ProjectionOnlyAddsQualitiesAboveTheUnwatermarkedOnes()
    {
        var requestedQns = new List<string>();
        var tv = TvFixture([32], [false], (32, 472, "tv-480"));
        var projection = TvFixture([80, 64, 32, 16], null,
            (80, 1929, "proj-1080"), (64, 907, "proj-720"), (32, 503, "proj-480"), (16, 325, "proj-360"));

        var result = await ExtractTvAsync("BV", tv, qn =>
        {
            requestedQns.Add(qn);
            return Task.FromResult(projection);
        });

        Assert.Equal(new[] { Config.qualitys.Keys.First() }, requestedQns);
        Assert.Equal(new[] { "tv-480", "proj-1080", "proj-720" }, result.VideoTracks.Select(video => video.baseUrl));
        Assert.Equal(new[] { "tv-480" }, result.VideoTracks.Where(video => video.unwatermarked).Select(video => video.baseUrl));
        Assert.Equal("tv-480-audio", Assert.Single(result.AudioTracks).baseUrl);
    }

    [Fact]
    public async Task TvVideo_WatermarkedStreamsAreCompletedByProjectionWithoutDuplicates()
    {
        var tv = TvFixture([80, 64], [true, true], (64, 991, "shared-720"));
        var projection = TvFixture([80, 64], null, (80, 2121, "proj-1080"), (64, 991, "shared-720"));

        var result = await ExtractTvAsync("BV", tv, _ => Task.FromResult(projection));

        Assert.Equal(new[] { "shared-720", "proj-1080" }, result.VideoTracks.Select(video => video.baseUrl));
        Assert.DoesNotContain(result.VideoTracks, video => video.unwatermarked);
    }

    [Fact]
    public async Task TvVideo_RefusedProjectionKeepsTvStreams()
    {
        var tv = TvFixture([32], [false], (32, 472, "tv-480"));

        var result = await ExtractTvAsync("BV", tv, _ => Task.FromResult("{\"code\":-404,\"message\":\"啥都木有\"}"));

        Assert.Equal("tv-480", Assert.Single(result.VideoTracks).baseUrl);
    }

    [Theory]
    [InlineData("ep:1")]
    [InlineData("cheese:1")]
    public async Task TvSeason_NeverRequestsProjection(string aidOri)
    {
        var result = await ExtractTvAsync(aidOri, TvFixture([32], null, (32, 472, "tv-480")),
            _ => throw new InvalidOperationException("Projection should not run"));

        Assert.Equal("tv-480", Assert.Single(result.VideoTracks).baseUrl);
    }

    [Fact]
    public async Task WebDash_RefetchesMaximumQualityAndMapsAudioAndClipsFromFinalResponse()
    {
        var requestedQns = new List<string>();
        var responses = new Queue<string>(
        [
            DashFixture("https://cdn.test/video-first.m4s", "https://cdn.test/audio-first.m4s"),
            DashFixture(
                "https://cdn.test/video-final.m4s",
                "https://cdn.test/audio-final.m4s",
                includeClip: true)
        ]);

        var result = await Parser.ExtractTracksWithFetcherAsync(
            "ep:1", "2", "3", false, false, false, "0",
            qn =>
            {
                requestedQns.Add(qn);
                return Task.FromResult(responses.Dequeue());
            },
            (_, _) => throw new InvalidOperationException("Intl fetch should not run"));

        Assert.Equal(new[] { "0", Config.qualitys.Keys.First() }, requestedQns);
        Assert.Equal("https://cdn.test/audio-final.m4s", Assert.Single(result.AudioTracks).baseUrl);
        Assert.Contains(result.ExtraPoints, point => point.title == "片头");
    }

    [Fact]
    public async Task Durl_MapsOnlyMaximumQualityRefetch()
    {
        var requestedQns = new List<string>();
        var responses = new Queue<string>(
        [
            "{\"data\":{\"durl\":[]}}",
            """
            {
              "data": {
                "quality": 64,
                "video_codecid": 7,
                "accept_quality": [64],
                "durl": [{
                  "url": "https://cdn.test/final.flv",
                  "size": 100,
                  "length": 1000
                }]
              }
            }
            """
        ]);

        var result = await Parser.ExtractTracksWithFetcherAsync(
            "BV", "2", "3", false, false, false, "0",
            qn =>
            {
                requestedQns.Add(qn);
                return Task.FromResult(responses.Dequeue());
            },
            (_, _) => throw new InvalidOperationException("Intl fetch should not run"));

        Assert.Equal(new[] { "0", Config.qualitys.Keys.First() }, requestedQns);
        Assert.Equal(new[] { "https://cdn.test/final.flv" }, result.Clips);
    }

    [Fact]
    public async Task Durl_ExplicitQualityMapsRequestedResponseWithoutRefetch()
    {
        var requestedQns = new List<string>();

        var result = await Parser.ExtractTracksWithFetcherAsync(
            "BV", "2", "3", false, false, false, "32",
            qn =>
            {
                requestedQns.Add(qn);
                return Task.FromResult(DurlFixture("https://cdn.test/480p.flv", 32));
            },
            (_, _) => throw new InvalidOperationException("Intl fetch should not run"));

        Assert.Equal(new[] { "32" }, requestedQns);
        Assert.Equal(new[] { "https://cdn.test/480p.flv" }, result.Clips);
        Assert.Equal("32", Assert.Single(result.VideoTracks).id);
    }

    [Fact]
    public async Task Durl_InvalidMaximumRefetchKeepsInitialResponse()
    {
        var responses = new Queue<string>([DurlFixture("https://cdn.test/first.flv", 64), "{\"code\":-1}"]);

        var result = await Parser.ExtractTracksWithFetcherAsync(
            "BV", "2", "3", false, false, false, "0",
            _ => Task.FromResult(responses.Dequeue()),
            (_, _) => throw new InvalidOperationException("Intl fetch should not run"));

        Assert.Empty(responses);
        Assert.Equal(new[] { "https://cdn.test/first.flv" }, result.Clips);
        Assert.Equal("64", Assert.Single(result.VideoTracks).id);
    }

    [Theory]
    [InlineData("{\"code\":-352,\"message\":\"风控校验失败\"}", -352)]
    [InlineData("{\"code\":-10403,\"message\":\"抱歉您所在地区不可观看！\",\"result\":null}", -10403)]
    public async Task PlayApiRefusal_IsRaisedInsteadOfAnEmptyResult(string response, int code)
    {
        var requests = 0;

        var error = await Assert.ThrowsAsync<BilibiliApiException>(() => Parser.ExtractTracksWithFetcherAsync(
            "ep:1", "2", "3", false, false, false, "0",
            _ =>
            {
                requests++;
                return Task.FromResult(response);
            },
            (_, _) => throw new InvalidOperationException("Intl fetch should not run")));

        Assert.Equal(code, error.Code);
        Assert.Equal(1, requests);
    }

    [Fact]
    public async Task RiskControlVoucher_AfterBoundedRetriesIsReportedAsRateLimited()
    {
        var error = await Assert.ThrowsAsync<BilibiliApiException>(() => Parser.ExtractTracksWithFetcherAsync(
            "BV", "2", "3", false, false, false, "0",
            _ => Task.FromResult(RiskControlVoucher),
            (_, _) => throw new InvalidOperationException("Intl fetch should not run"),
            riskControlDelay: _ => Task.CompletedTask,
            rotateUserAgent: () => true));

        Assert.Equal(-352, error.Code);
        Assert.True(new PageDownloadRetry().TryGetDelay(error, out _));
    }

    private static Task<ParsedResult> ExtractTvAsync(string aidOri, string tvResponse, Func<string, Task<string>> fetchProjection)
        => Parser.ExtractTracksWithFetcherAsync(aidOri, "2", "3", true, false, false, "0",
            _ => Task.FromResult(tvResponse),
            (_, _) => throw new InvalidOperationException("Intl fetch should not run"),
            fetchTvProjection: fetchProjection);

    private static string TvFixture(int[] qualities, bool[]? watermarks, params (int Quality, int Kbps, string Url)[] videos)
        => JsonSerializer.Serialize(new
        {
            data = new
            {
                accept_quality = qualities,
                accept_watermark = watermarks,
                dash = new
                {
                    duration = 3,
                    video = videos.Select(video => new
                    {
                        id = video.Quality,
                        base_url = video.Url,
                        bandwidth = video.Kbps * 1000,
                        codecid = 7
                    }),
                    audio = new[]
                    {
                        new { id = 30280, base_url = videos[0].Url + "-audio", bandwidth = 192000, codecs = "mp4a.40.2" }
                    }
                }
            }
        });

    private static string DurlFixture(string url, int quality) => $$$"""
        {"data":{"quality":{{{quality}}},"video_codecid":7,"accept_quality":[80,64,32],
          "durl":[{"url":"{{{url}}}","size":100,"length":1000}]}}
        """;

    private static string IntlFixture(string videoUrl, string audioUrl, int quality = 64)
    {
        return $$"""
            {
              "data": {
                "video_info": {
                  "timelength": 1000,
                  "stream_list": [{
                    "stream_info": { "quality": {{quality}} },
                    "dash_video": {
                      "base_url": "{{videoUrl}}",
                      "backup_url": [],
                      "bandwidth": 1000000,
                      "codecid": 7
                    }
                  }],
                  "dash_audio": [{
                    "id": {{30200 + quality}},
                    "base_url": "{{audioUrl}}",
                    "backup_url": [],
                    "bandwidth": 192000
                  }]
                }
              }
            }
            """;
    }

    private static string DashFixture(string videoUrl, string audioUrl, bool includeClip = false, int quality = 64)
    {
        var clip = includeClip
            ? ",\"clip_info_list\":[{\"toastText\":\"即将跳过片头\",\"start\":1,\"end\":2}]"
            : string.Empty;
        return $$"""
            {
              "data": {
                "dash": {
                  "duration": 3,
                  "video": [{
                    "id": {{quality}},
                    "base_url": "{{videoUrl}}",
                    "backup_url": [],
                    "bandwidth": 1000000,
                    "codecid": 7,
                    "width": 1280,
                    "height": 720,
                    "frame_rate": "30"
                  }],
                  "audio": [{
                    "id": 30280,
                    "base_url": "{{audioUrl}}",
                    "backup_url": [],
                    "bandwidth": 192000,
                    "codecs": "mp4a.40.2"
                  }]
                }
                {{clip}}
              }
            }
            """;
    }
}
