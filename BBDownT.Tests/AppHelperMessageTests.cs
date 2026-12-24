using BBDownT.Core;
using BBDownT.Core.Protobuf;
using Google.Protobuf;
using System.Text.Json;

namespace BBDownT.Tests;

public class AppHelperMessageTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1024)]
    public void PackAndReadMessage_RoundTripsPayload(int length)
    {
        var payload = Enumerable.Range(0, length).Select(index => (byte)(index % 251)).ToArray();

        var decoded = AppHelper.ReadMessage(AppHelper.PackMessage(payload));

        Assert.Equal(payload, decoded);
    }

    [Fact]
    public void ReadMessage_RejectsTruncatedHeader()
    {
        Assert.Throws<InvalidDataException>(() => AppHelper.ReadMessage(new byte[4]));
    }

    [Fact]
    public void ReadMessage_RejectsDeclaredPayloadLargerThanAvailableData()
    {
        var frame = new byte[] { 0, 0, 0, 0, 10, 1, 2 };

        Assert.Throws<InvalidDataException>(() => AppHelper.ReadMessage(frame));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(null)]
    public async Task AppPreviewStatus_SurvivesConversionToParsedResult(bool? preview)
    {
        var fixture = CreatePlaybackReply(preview);
        var reply = PlayViewReply.Parser.ParseFrom(fixture.ToByteArray());
        var json = AppHelper.ConvertToDashJson(reply);
        using var document = JsonDocument.Parse(json);
        var data = document.RootElement.GetProperty("data");
        Assert.Equal(preview == true, data.GetProperty("is_preview").GetBoolean());
        Assert.Equal(reply.VideoInfo.Timelength, data.GetProperty("timelength").GetUInt64());

        var fetchCount = 0;
        var result = await Parser.ExtractTracksWithFetcherAsync(
            "ep:1", "2", "3", false, false, true, "0",
            _ =>
            {
                fetchCount++;
                return Task.FromResult(json);
            },
            (_, _) => throw new InvalidOperationException("APP playback must not request an international variant."));

        Assert.Equal(1, fetchCount);
        Assert.Equal(preview == true, result.IsPreviewOnly);
        var video = Assert.Single(result.VideoTracks);
        Assert.Equal("80", video.id);
        Assert.Equal("https://cdn.test/main-video.m4s", video.baseUrl);
        Assert.Equal("HEVC", video.codecs);
        var audio = Assert.Single(result.AudioTracks);
        Assert.Equal("30280", audio.id);
        Assert.Equal("https://cdn.test/main-audio.m4s", audio.baseUrl);
        Assert.Equal("M4A", audio.codecs);
        var background = Assert.Single(result.BackgroundAudioTracks);
        Assert.Equal("https://cdn.test/full-background.m4s", background.baseUrl);
        var role = Assert.Single(result.RoleAudioList);
        Assert.Equal("角色配音", role.title);
        Assert.Equal("配音演员", role.personName);
        Assert.Equal("https://cdn.test/full-role.m4s", Assert.Single(role.audio).baseUrl);
    }

    [Fact]
    public void ConvertToDashJson_WritesExactWebJson()
    {
        var flac = CreateAudio(30251, "flac");
        flac.BackupUrl.Add("https://backup.test/flac.m4s");
        var reply = new PlayViewReply
        {
            VideoInfo = new VideoInfo
            {
                Timelength = 10000,
                StreamList =
                {
                    new StreamItem
                    {
                        StreamInfo = new StreamInfo { Quality = 80 },
                        DashVideo = new DashVideo
                        {
                            BaseUrl = "https://cdn.test/avc.m4s?a=1&b=2",
                            BackupUrl = { "https://backup.test/1.m4s", "https://backup.test/2.m4s" },
                            Bandwidth = 1000,
                            Codecid = 7
                        }
                    },
                    new StreamItem
                    {
                        StreamInfo = new StreamInfo { Quality = 120 },
                        DashVideo = new DashVideo { BaseUrl = "https://cdn.test/hevc.m4s", Size = 5000, Codecid = 12 }
                    },
                    new StreamItem
                    {
                        StreamInfo = new StreamInfo { Quality = 127 },
                        DashVideo = new DashVideo { Codecid = 13 }
                    },
                    new StreamItem
                    {
                        StreamInfo = new StreamInfo { Quality = 64 },
                        SegmentVideo = new SegmentVideo
                        {
                            Segment = { new ResponseUrl { Url = "https://cdn.test/segment.flv" } }
                        }
                    }
                },
                DashAudio = { CreateAudio(30280, "main") },
                Dolby = new DolbyItem { Audio = CreateAudio(30250, "dolby") },
                Flac = new DolbyItem { Audio = flac }
            },
            Business = new BusinessInfo
            {
                IsPreview = true,
                ClipInfo = { new ClipInfo { Start = 1, End = 2, ToastText = "片头" }, new ClipInfo() }
            },
            PlayExtInfo = new PlayExtInfo
            {
                PlayDubbingInfo = new PlayDubbingInfo
                {
                    BackgroundAudio = new AudioMaterialProto { Audio = { CreateAudio(1, "background") } },
                    RoleAudioList =
                    {
                        new RoleAudioProto
                        {
                            AudioMaterialList =
                            {
                                new AudioMaterialProto
                                {
                                    AudioId = "role-1",
                                    Title = "Role",
                                    Edition = "Edition",
                                    PersonName = "Person",
                                    Audio = { CreateAudio(2, "role") }
                                },
                                new AudioMaterialProto { AudioId = "role-2", Edition = "Edition" }
                            }
                        }
                    }
                }
            }
        };

        var expected =
            """{"code":0,"message":"0","ttl":1,"data":{"timelength":10000,"dash":{"video":[""" +
            """{"id":80,"base_url":"https://cdn.test/avc.m4s?a=1\u0026b=2","backup_url":""" +
            """["https://backup.test/1.m4s","https://backup.test/2.m4s"],"bandwidth":1000,"codecid":7},""" +
            """{"id":120,"base_url":"https://cdn.test/hevc.m4s","backup_url":[],"bandwidth":4000,"codecid":12},""" +
            """{"id":127,"base_url":"","backup_url":[],"bandwidth":0,"codecid":13}],"audio":[""" +
            """{"id":30280,"base_url":"https://cdn.test/main.m4s","backup_url":[],"bandwidth":192000,"codecs":"M4A"},""" +
            """{"id":30251,"base_url":"https://cdn.test/flac.m4s","backup_url":""" +
            """["https://backup.test/flac.m4s"],"bandwidth":192000,"codecs":"FLAC"},""" +
            """{"id":30250,"base_url":"https://cdn.test/dolby.m4s","backup_url":[],"bandwidth":192000,"codecs":"E-AC-3"}""" +
            """]},"clip_info_list":[{"start":1,"end":2,"toastText":"\u7247\u5934"},""" +
            """{"start":0,"end":0,"toastText":""}],"is_preview":true},"dubbing_info":{"background_audio":[""" +
            """{"id":1,"base_url":"https://cdn.test/background.m4s","backup_url":[],"bandwidth":192000,"codecs":"M4A"}""" +
            """],"role_audio_list":[{"audio_id":"role-1","title":"Role","person_name":"Person","audio":[""" +
            """{"id":2,"base_url":"https://cdn.test/role.m4s","backup_url":[],"bandwidth":192000,"codecs":"M4A"}]},""" +
            """{"audio_id":"role-2","title":"role-2","person_name":"Edition","audio":[]}]}}""";

        Assert.Equal(expected, AppHelper.ConvertToDashJson(reply));
    }

    private static PlayViewReply CreatePlaybackReply(bool? preview)
    {
        var reply = new PlayViewReply
        {
            VideoInfo = new VideoInfo
            {
                Timelength = preview == true ? 360000UL : 1440000UL,
                StreamList =
                {
                    new StreamItem
                    {
                        StreamInfo = new StreamInfo { Quality = 80 },
                        DashVideo = new DashVideo
                        {
                            BaseUrl = "https://cdn.test/main-video.m4s",
                            Bandwidth = 2000000,
                            Codecid = 12
                        }
                    }
                },
                DashAudio = { CreateAudio(30280, "main-audio") }
            },
            PlayExtInfo = new PlayExtInfo
            {
                PlayDubbingInfo = new PlayDubbingInfo
                {
                    BackgroundAudio = new AudioMaterialProto
                    {
                        Audio = { CreateAudio(30280, "full-background") }
                    },
                    RoleAudioList =
                    {
                        new RoleAudioProto
                        {
                            AudioMaterialList =
                            {
                                new AudioMaterialProto
                                {
                                    AudioId = "role-1",
                                    Title = "角色配音",
                                    PersonName = "配音演员",
                                    Audio = { CreateAudio(30280, "full-role") }
                                }
                            }
                        }
                    }
                }
            }
        };
        if (preview.HasValue)
            reply.Business = new BusinessInfo { IsPreview = preview.Value };
        return reply;
    }

    private static DashItem CreateAudio(uint id, string name) => new()
    {
        Id = id,
        BaseUrl = $"https://cdn.test/{name}.m4s",
        Bandwidth = 192000
    };
}
