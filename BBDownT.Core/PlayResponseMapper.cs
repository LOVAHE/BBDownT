using System.Text.Json;
using System.Text.RegularExpressions;
using BBDownT.Core.Entity;
using BBDownT.Core.Util;
using static BBDownT.Core.Entity.Entity;
using static BBDownT.Core.Util.JsonFields;

namespace BBDownT.Core;

internal static partial class PlayResponseMapper
{
    // Current BiliBili WEB and yt-dlp's BiliIntl extractor both consume
    // playurl.video[].video_resource and playurl.audio_resource[].
    internal static void MapIntlWeb(JsonElement playurl, ParsedResult result)
    {
        var duration = playurl.TryGetProperty("duration", out var time) ? (int)(time.GetDouble() / 1000) : 0;
        if (TryGet(playurl, "video", JsonValueKind.Array, out var streams))
        {
            foreach (var stream in streams.EnumerateArray())
            {
                if (!TryGet(stream, "video_resource", JsonValueKind.Object, out var resource)
                    || ReadText(resource, "url").Length == 0) continue;
                TryGet(stream, "stream_info", JsonValueKind.Object, out var info);
                var quality = ReadText(resource, "quality");
                if (quality.Length == 0) quality = ReadText(info, "quality");
                var urls = ReadUrls(resource, "url");
                AddUnique(result.VideoTracks, new Video
                {
                    id = quality,
                    dfn = IntlQualityLabel(quality, ReadText(info, "desc_words")),
                    dur = duration,
                    baseUrl = SelectPreferredUrl(urls),
                    urls = urls,
                    bandwith = (long)(ReadNumber(resource, "bandwidth") / 1000),
                    codecs = ReadIntlVideoCodec(resource),
                    size = ReadNumber(resource, "size"),
                    res = resource.TryGetProperty("width", out var width) && resource.TryGetProperty("height", out var height)
                        ? $"{width}x{height}" : "",
                    fps = ReadText(resource, "frame_rate")
                });
            }
        }
        if (TryGet(playurl, "audio_resource", JsonValueKind.Array, out var audios))
        {
            foreach (var resource in audios.EnumerateArray())
            {
                if (ReadText(resource, "url").Length == 0) continue;
                var id = ReadText(resource, "quality");
                if (id.Length == 0) id = ReadText(resource, "id");
                var urls = ReadUrls(resource, "url");
                AddUnique(result.AudioTracks, new Audio
                {
                    id = id,
                    dfn = id,
                    dur = duration,
                    baseUrl = SelectPreferredUrl(urls),
                    urls = urls,
                    bandwith = (long)(ReadNumber(resource, "bandwidth") / 1000),
                    codecs = NormalizeAudioCodec(ReadText(resource, "codecs"))
                });
            }
        }
    }

    private static void AddUnique<T>(List<T> tracks, T track)
    {
        if (!tracks.Contains(track)) tracks.Add(track);
    }

    private static string IntlQualityLabel(string quality, string apiLabel)
    {
        if (Config.qualitys.TryGetValue(quality, out var label)) return label;
        apiLabel = apiLabel.Trim();
        return apiLabel.Length > 0 ? apiLabel : quality;
    }

    private static string ReadIntlVideoCodec(JsonElement resource)
    {
        var codec = GetVideoCodec(ReadText(resource, "codec_id"));
        if (codec != "UNKNOWN") return codec;
        var name = ReadText(resource, "codecs");
        if (name.StartsWith("avc", StringComparison.OrdinalIgnoreCase)) return "AVC";
        if (name.StartsWith("hev1", StringComparison.OrdinalIgnoreCase) || name.StartsWith("hvc1", StringComparison.OrdinalIgnoreCase)) return "HEVC";
        if (name.StartsWith("av01", StringComparison.OrdinalIgnoreCase)) return "AV1";
        return "UNKNOWN";
    }

    internal static void MapIntl(JsonElement documentRoot, ParsedResult parsedResult, int? maximumQuality = null)
    {
        var videoInfo = documentRoot.GetProperty("data").GetProperty("video_info");
        var duration = videoInfo.GetProperty("timelength").GetInt32() / 1000;
        foreach (var stream in videoInfo.GetProperty("stream_list").EnumerateArray())
        {
            if (!TryGet(stream, "dash_video", JsonValueKind.Object, out var dashVideo)
                || string.IsNullOrEmpty(dashVideo.GetProperty("base_url").ToString()))
            {
                continue;
            }
            var streamInfo = stream.GetProperty("stream_info");
            var videoId = streamInfo.GetProperty("quality").ToString();
            // App responses may list login/Premium tiers with URLs even when
            // the server grants a lower quality to the current credentials.
            if (maximumQuality is not null && int.TryParse(videoId, out var quality) && quality > maximumQuality)
                continue;
            AddUnique(parsedResult.VideoTracks, MapVideo(dashVideo, duration, videoId,
                IntlQualityLabel(videoId, ReadText(streamInfo, "description"))));
        }

        foreach (var node in videoInfo.GetProperty("dash_audio").EnumerateArray())
        {
            AddUnique(parsedResult.AudioTracks, MapAudio(node, duration, "M4A"));
        }
    }

    internal static int GetDurationSeconds(JsonElement root)
    {
        var duration = 0;
        if (TryGet(root, "dash", JsonValueKind.Object, out var dash)
            && dash.TryGetProperty("duration", out var dashDuration)
            && dashDuration.TryGetInt32(out var durationSeconds))
        {
            duration = durationSeconds;
        }
        if (root.TryGetProperty("timelength", out var timeLength)
            && timeLength.TryGetInt32(out var durationMilliseconds))
        {
            duration = durationMilliseconds / 1000;
        }
        return duration;
    }

    internal static HashSet<int> GetUnwatermarkedQualities(JsonElement root)
    {
        if (!TryGet(root, "accept_quality", JsonValueKind.Array, out var qualities)
            || !TryGet(root, "accept_watermark", JsonValueKind.Array, out var watermarks))
        {
            return [];
        }
        return qualities.EnumerateArray()
            .Zip(watermarks.EnumerateArray())
            .Where(pair => pair.Second.ValueKind == JsonValueKind.False)
            .Select(pair => pair.First.GetInt32())
            .ToHashSet();
    }

    internal static void MapDashVideos(
        JsonElement root,
        ParsedResult parsedResult,
        int duration,
        bool tvApi,
        bool appApi,
        int aboveQuality = 0)
    {
        if (!TryGet(root, "dash", JsonValueKind.Object, out var dash)
            || !TryGet(dash, "video", JsonValueKind.Array, out var video))
        {
            return;
        }

        foreach (var node in video.EnumerateArray())
        {
            var videoId = node.GetProperty("id").ToString();
            if (Convert.ToInt32(videoId) <= aboveQuality) continue;
            var mappedVideo = MapVideo(node, duration, videoId, Config.qualitys.GetValueOrDefault(videoId, videoId));
            if (!tvApi && !appApi)
            {
                mappedVideo.res = node.GetProperty("width") + "x" + node.GetProperty("height");
                mappedVideo.fps = node.GetProperty("frame_rate").ToString();
            }
            AddUnique(parsedResult.VideoTracks, mappedVideo);
        }
    }

    internal static void MapDashAudioAndDubbing(
        JsonElement documentRoot,
        JsonElement root,
        ParsedResult parsedResult,
        int duration,
        string aid,
        string cid,
        bool tvApi,
        bool appApi,
        bool bangumi)
    {
        if (!TryGet(root, "dash", JsonValueKind.Object, out var dash))
        {
            return;
        }
        var audio = new List<JsonElement>();
        if (TryGet(dash, "audio", JsonValueKind.Array, out var regularAudio))
        {
            audio.AddRange(regularAudio.EnumerateArray());
            if (!tvApi
                && TryGet(dash, "dolby", JsonValueKind.Object, out var dolby)
                && TryGet(dolby, "audio", JsonValueKind.Array, out var dolbyAudio))
            {
                audio.AddRange(dolbyAudio.EnumerateArray());
            }
            if (!tvApi
                && TryGet(dash, "flac", JsonValueKind.Object, out var flac)
                && TryGet(flac, "audio", JsonValueKind.Object, out var flacAudio))
            {
                audio.Add(flacAudio);
            }
        }

        foreach (var node in audio)
        {
            parsedResult.AudioTracks.Add(MapAudio(node, duration, NormalizeAudioCodec(node.GetProperty("codecs").ToString())));
        }

        if (!appApi
            || !bangumi
            || !TryGet(documentRoot, "dubbing_info", JsonValueKind.Object, out var dubbingInfo)
            || !TryGet(dubbingInfo, "background_audio", JsonValueKind.Array, out var backgroundAudio)
            || !TryGet(dubbingInfo, "role_audio_list", JsonValueKind.Array, out var roleAudio))
        {
            return;
        }

        foreach (var node in backgroundAudio.EnumerateArray())
        {
            parsedResult.BackgroundAudioTracks.Add(MapAudio(node, duration, node.GetProperty("codecs").ToString()));
        }
        foreach (var role in roleAudio.EnumerateArray())
        {
            var roleAudioTracks = role.GetProperty("audio")
                .EnumerateArray()
                .Select(node => MapAudio(node, duration, node.GetProperty("codecs").ToString()))
                .ToList();
            parsedResult.RoleAudioList.Add(new AudioMaterialInfo
            {
                title = role.GetProperty("title").ToString(),
                personName = role.GetProperty("person_name").ToString(),
                path = $"{PathSegmentSanitizer.Sanitize(aid)}/{PathSegmentSanitizer.Sanitize(aid)}.{PathSegmentSanitizer.Sanitize(cid)}.{PathSegmentSanitizer.Sanitize(role.GetProperty("audio_id").ToString())}.m4a",
                audio = roleAudioTracks
            });
        }
    }

    internal static void MapDurl(JsonElement root, ParsedResult parsedResult)
    {
        var quality = root.GetProperty("quality").ToString();
        var videoCodecid = root.GetProperty("video_codecid").ToString();
        double size = 0;
        double length = 0;

        foreach (var node in root.GetProperty("durl").EnumerateArray())
        {
            parsedResult.Clips.Add(node.GetProperty("url").ToString());
            size += node.GetProperty("size").GetDouble();
            length += node.GetProperty("length").GetDouble();
        }

        if (root.TryGetProperty("qn_extras", out var qnExtras))
        {
            parsedResult.Dfns.AddRange(qnExtras.EnumerateArray()
                .Select(node => node.GetProperty("qn").ToString()));
        }
        else if (root.TryGetProperty("accept_quality", out var acceptQuality))
        {
            parsedResult.Dfns.AddRange(acceptQuality.EnumerateArray()
                .Select(node => node.ToString())
                .Where(qn => !string.IsNullOrEmpty(qn)));
        }

        AddUnique(parsedResult.VideoTracks, new Video
        {
            id = quality,
            dfn = Config.qualitys.GetValueOrDefault(quality, quality),
            baseUrl = string.Empty,
            codecs = GetVideoCodec(videoCodecid),
            dur = (int)length / 1000,
            size = size
        });
    }

    internal static void MapClipInfo(JsonElement root, ParsedResult parsedResult)
    {
        if (!TryGet(root, "clip_info_list", JsonValueKind.Array, out var clipList)) return;

        parsedResult.ExtraPoints.AddRange(clipList.EnumerateArray().Select(clip => new ViewPoint
        {
            title = clip.GetProperty("toastText").ToString().Replace("即将跳过", ""),
            start = clip.GetProperty("start").GetInt32(),
            end = clip.GetProperty("end").GetInt32()
        }));
        parsedResult.ExtraPoints.Sort((left, right) => left.start.CompareTo(right.start));

        var pointsWithMainSegments = new List<ViewPoint>();
        var lastEnd = 0;
        foreach (var point in parsedResult.ExtraPoints)
        {
            if (lastEnd < point.start)
            {
                pointsWithMainSegments.Add(new ViewPoint
                {
                    title = "正片",
                    start = lastEnd,
                    end = point.start
                });
            }
            pointsWithMainSegments.Add(point);
            lastEnd = point.end;
        }
        var duration = GetDurationSeconds(root);
        if (duration - lastEnd > 1)
        {
            pointsWithMainSegments.Add(new ViewPoint
            {
                title = "正片",
                start = lastEnd,
                end = duration
            });
        }
        parsedResult.ExtraPoints = pointsWithMainSegments;
    }

    internal static string GetVideoCodec(string code)
    {
        return code switch
        {
            "13" => "AV1",
            "12" => "HEVC",
            "7" => "AVC",
            _ => "UNKNOWN"
        };
    }

    internal static bool HasDashAudio(JsonElement root)
        => TryGet(root, "dash", JsonValueKind.Object, out var dash)
            && TryGet(dash, "audio", JsonValueKind.Array, out _);

    private static Video MapVideo(JsonElement node, int duration, string id, string label)
    {
        var urls = ReadUrls(node);
        return new Video
        {
            dur = duration,
            id = id,
            dfn = label,
            bandwith = Convert.ToInt64(node.GetProperty("bandwidth").ToString()) / 1000,
            baseUrl = SelectPreferredUrl(urls),
            urls = urls,
            codecs = GetVideoCodec(node.GetProperty("codecid").ToString()),
            size = node.TryGetProperty("size", out var size) ? Convert.ToDouble(size.ToString()) : 0
        };
    }

    private static Audio MapAudio(JsonElement node, int duration, string codec)
    {
        var audioId = node.GetProperty("id").ToString();
        var urls = ReadUrls(node);
        return new Audio
        {
            id = audioId,
            dfn = audioId,
            dur = duration,
            bandwith = Convert.ToInt64(node.GetProperty("bandwidth").ToString()) / 1000,
            baseUrl = SelectPreferredUrl(urls),
            urls = urls,
            codecs = codec
        };
    }

    private static string NormalizeAudioCodec(string codec)
    {
        return codec switch
        {
            "mp4a.40.2" or "mp4a.40.5" => "M4A",
            "ec-3" => "E-AC-3",
            "fLaC" => "FLAC",
            _ => codec
        };
    }

    private static string SelectPreferredUrl(List<string> urls)
        => urls.FirstOrDefault(url => !BaseUrlRegex().IsMatch(url), urls[0]);

    internal static List<string> ReadUrls(JsonElement node, string urlProperty = "base_url")
    {
        var urls = new List<string> { node.GetProperty(urlProperty).ToString() };
        if (TryGet(node, "backup_url", JsonValueKind.Array, out var backupUrl))
        {
            urls.AddRange(backupUrl.EnumerateArray().Select(item => item.ToString()));
        }
        return urls;
    }

    [GeneratedRegex("http.*:\\d+")]
    private static partial Regex BaseUrlRegex();
}
