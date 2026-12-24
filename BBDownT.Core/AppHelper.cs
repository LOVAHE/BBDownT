using BBDownT.Core.Protobuf;
using BBDownT.Core.Util;
using Google.Protobuf;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using static BBDownT.Core.Util.HTTPUtil;
using static BBDownT.Core.Logger;
using static BBDownT.Core.UiText;

namespace BBDownT.Core;

static class AppHelper
{
    private static readonly string dalvikVer = "2.1.0";
    private static readonly string osVer = "11";
    private static readonly string brand = "M2012K11AC";
    private static readonly string model = "Build/RKQ1.200826.002";
    private static readonly string appVer = "7.32.0";
    private static readonly int build = 7320200; // 新版才能抓到配音
    private static readonly string channel = "xiaomi_cn_tv.danmaku.bili_zm20200902";
    private static readonly Network.Types.TYPE networkType = Network.Types.TYPE.Wifi;
    private static readonly string networkOid = "46007";
    private static readonly string cronet = "1.36.1";
    private static readonly string buvid = "";
    private static readonly string mobiApp = "android";
    private static readonly string appKey = "android64";
    private static readonly string sessionId = "dedf8669";
    private static readonly string platform = "android";
    private static readonly string env = "prod";
    private static readonly int appId = 1;
    private static readonly string region = "CN";
    private static readonly string language = "zh";

    private static PlayViewReq.Types.CodeType GetVideoCodeType(string code)
    {
        return code switch
        {
            "AVC" => PlayViewReq.Types.CodeType.Code264,
            "HEVC" => PlayViewReq.Types.CodeType.Code265,
            "AV1" => PlayViewReq.Types.CodeType.Codeav1,
            _ => PlayViewReq.Types.CodeType.Code265
        };
    }

    /// <summary>
    /// 发起请求并返回响应报文(protobuf -> json)
    /// </summary>
    public static async Task<string> DoReqAsync(string aid, string cid, string epId, bool bangumi, string encoding)
    {

        var headers = GetHeader();
        LogDebug("App-Req-Headers: {0}", string.Join(", ", headers.Keys));
        byte[] data;
        // 只有pgc接口才有配音和片头尾信息
        if (bangumi)
        {
            if (!(string.IsNullOrEmpty(encoding) || encoding == "HEVC"))
                LogWarn(T("APP的番剧不支持 HEVC 以外的编码", "The app API only supports HEVC for bangumi"));
            var body = GetPayload(Convert.ToInt64(epId), Convert.ToInt64(cid), PlayViewReq.Types.CodeType.Code265);
            data = await GetPostResponseAsync(BilibiliAppProtocol.PgcPlayViewEndpoint, body, headers);
        }
        else
        {
            var body = GetPayload(Convert.ToInt64(aid), Convert.ToInt64(cid), GetVideoCodeType(encoding));
            data = await GetPostResponseAsync(BilibiliAppProtocol.UgcPlayViewEndpoint, body, headers);
        }
        var resp = new MessageParser<PlayViewReply>(() => new PlayViewReply()).ParseFrom(ReadMessage(data));
        if (resp.VideoInfo is null) throw new InvalidDataException(T("APP接口没有返回播放信息", "The app API returned no playback info"));

        if (Config.DEBUG_LOG) LogDebug("PlayViewReplyPlain: {0}", resp);
        return ConvertToDashJson(resp);
    }

    internal static async Task<IEnumerable<DanmakuEntry>> FetchDanmakuAsync(string cid, int segment)
    {
        var request = new DanmakuSegmentRequest { Oid = Convert.ToInt64(cid), Type = 1, SegmentIndex = segment };
        try
        {
            var data = await GetPostResponseAsync(BilibiliAppProtocol.DanmakuEndpoint, PackMessage(request.ToByteArray()), GetHeader());
            return data.Length == 0 ? [] : DanmakuSegment.Parser.ParseFrom(ReadMessage(data)).Entries;
        }
        catch (BilibiliApiException ex) when (ex.Code == 2 && ex.Message.Contains("-304", StringComparison.Ordinal))
        {
            return [];
        }
    }

    /// <summary>
    /// 将protobuf转换成网页那种json 这样就不用修改之前的解析逻辑了
    /// </summary>
    internal static string ConvertToDashJson(PlayViewReply resp)
    {
        static DashAudioInfo ToAudio(DashItem item, string codecs = "M4A") =>
            new(item.Id, item.BaseUrl, item.BackupUrl.ToList(), item.Bandwidth, codecs);

        var videos = new List<DashVideoInfo>();
        var seconds = resp.VideoInfo.Timelength / 1000;
        foreach (var item in resp.VideoInfo.StreamList)
        {
            if (item.DashVideo != null && item.StreamInfo != null)
            {
                videos.Add(new DashVideoInfo(
                    item.StreamInfo.Quality,
                    item.DashVideo.BaseUrl,
                    item.DashVideo.BackupUrl.ToList(),
                    item.DashVideo.Bandwidth > 0 ? item.DashVideo.Bandwidth
                        : seconds > 0 ? (uint)(item.DashVideo.Size * 8 / seconds) : 0,
                    item.DashVideo.Codecid
                ));
            }
        }

        var audios = resp.VideoInfo.DashAudio.Select(item => ToAudio(item)).ToList();
        if (resp.VideoInfo.Flac?.Audio is { } flac) audios.Add(ToAudio(flac, "FLAC"));
        if (resp.VideoInfo.Dolby?.Audio is { } dolby) audios.Add(ToAudio(dolby, "E-AC-3"));

        var clips = new List<DashClip>();
        if (resp.Business != null)
        {
            clips.AddRange(resp.Business.ClipInfo.Select(clip => new DashClip(clip.Start, clip.End, clip.ToastText)));
        }

        var backgroundAudios = new List<DashAudioInfo>();
        var roles = new List<AudioMaterial>();
        if (resp.PlayExtInfo?.PlayDubbingInfo is { BackgroundAudio: not null } dubInfo)
        {
            backgroundAudios.AddRange(dubInfo.BackgroundAudio.Audio.Select(item => ToAudio(item)));
            roles.AddRange(dubInfo.RoleAudioList.SelectMany(item => item.AudioMaterialList).Select(role => new AudioMaterial(
                role.AudioId,
                string.IsNullOrEmpty(role.Title) ? role.AudioId : role.Title,
                string.IsNullOrEmpty(role.PersonName) ? role.Edition : role.PersonName,
                role.Audio.Select(item => ToAudio(item)).ToList()
            )));
        }

        var json = new DashJson(
            0,
            "0",
            1,
            new DashData(
                resp.VideoInfo.Timelength,
                new DashInfo(
                    videos,
                    audios
                ),
                clips,
                resp.Business?.IsPreview == true
            ),
            new DubbingInfo(
                backgroundAudios,
                roles
            )
        );

        return JsonSerializer.Serialize(json, JsonContext.Default.DashJson);
    }

    internal static byte[] GetPayload(long aid, long cid, PlayViewReq.Types.CodeType codec)
    {
        var obj = new PlayViewReq
        {
            EpId = aid,
            Cid = cid,
            // Request the full quality set; user preference is applied to returned tracks.
            Qn = BilibiliAppProtocol.MaximumQuality,
            Fnval = 4048,
            Fourk = true,
            Spmid = "main.ugc-video-detail.0.0",
            FromSpmid = "main.my-history.0.0",
            PreferCodecType = codec,
            Download = 0, //0:播放 1:flv下载 2:dash下载
            ForceHost = 2 //0:允许使用ip 1:使用http 2:使用https
        };
        if (Config.DEBUG_LOG) LogDebug("PayLoadPlain: {0}", obj);
        return PackMessage(obj.ToByteArray());
    }


    #region 生成Headers相关方法

    internal static Dictionary<string, string> GetHeader()
    {
        return new Dictionary<string, string>()
        {
            ["Host"] = BilibiliAppProtocol.GrpcAuthority,
            ["user-agent"] = $"Dalvik/{dalvikVer} (Linux; U; Android {osVer}; {brand} {model}) {appVer} os/android model/{brand} mobi_app/android build/{build} channel/{channel} innerVer/{build} osVer/{osVer} network/2 grpc-java-cronet/{cronet}",
            ["te"] = "trailers",
            ["x-bili-fawkes-req-bin"] = ToBase64(new FawkesReq
            {
                Appkey = appKey,
                Env = env,
                SessionId = sessionId
            }),
            ["x-bili-metadata-bin"] = ToBase64(new Metadata
            {
                AccessKey = Config.TOKEN,
                MobiApp = mobiApp,
                Build = build,
                Channel = channel,
                Buvid = buvid,
                Platform = platform
            }),
            ["authorization"] = $"identify_v1 {Config.TOKEN}",
            ["x-bili-device-bin"] = ToBase64(new Device
            {
                AppId = appId,
                Build = build,
                Buvid = buvid,
                MobiApp = mobiApp,
                Platform = platform,
                Channel = channel,
                Brand = brand,
                Model = model,
                Osver = osVer
            }),
            ["x-bili-network-bin"] = ToBase64(new Network
            {
                Type = networkType,
                Oid = networkOid
            }),
            ["x-bili-restriction-bin"] = "",
            ["x-bili-locale-bin"] = ToBase64(new Locale
            {
                CLocale = new Locale.Types.LocaleIds
                {
                    Language = language,
                    Region = region
                }
            }),
            ["x-bili-exps-bin"] = "",
            ["grpc-encoding"] = "gzip",
            ["grpc-accept-encoding"] = "identity,gzip",
            ["grpc-timeout"] = "17996161u",
        };
    }

    private static string ToBase64(IMessage message) => Convert.ToBase64String(message.ToByteArray());

    #endregion

    /// <summary>
    /// 读取gRPC响应流 通过前5字节信息 解析/解压后面的报文体
    /// </summary>
    /// <returns>字节流</returns>
    public static byte[] ReadMessage(byte[] data)
    {
        if (data.Length < 5)
        {
            throw new InvalidDataException(T("gRPC响应报文长度不足", "The gRPC response is too short"));
        }

        var size = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(1, 4));
        if (size < 0 || size > Config.MAX_GRPC_MESSAGE_BYTES)
        {
            throw new InvalidDataException(T($"gRPC响应报文超过限制: {size} bytes", $"The gRPC response exceeds the limit: {size} bytes"));
        }

        if (data.Length < 5 + size)
        {
            throw new InvalidDataException(T("gRPC响应报文长度与头部声明不一致", "The gRPC response length doesn't match its header"));
        }

        var payload = data[5..(5 + size)];
        return data[0] == 1 ? GzipDecompress(payload, Config.MAX_GRPC_MESSAGE_BYTES) : payload;
    }

    /// <summary>
    /// 给请求载荷添加头部信息
    /// </summary>
    public static byte[] PackMessage(byte[] input)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream))
        {
            var comp = GzipCompress(input);
            var reverse = (stackalloc byte[4]);
            writer.Write((byte)1);
            BinaryPrimitives.WriteInt32BigEndian(reverse, comp.Length);
            writer.Write(reverse);
            writer.Write(comp);
        }
        return stream.ToArray();
    }

    /// <summary>
    /// gzip压缩
    /// </summary>
    private static byte[] GzipCompress(byte[] data)
    {
        using var output = new MemoryStream();
        using (var comp = new GZipStream(output, CompressionMode.Compress))
        {
            comp.Write(data, 0, data.Length);
        }
        return output.ToArray();
    }

    /// <summary>
    /// gzip解压
    /// </summary>
    private static byte[] GzipDecompress(byte[] data, int maxBytes)
    {
        using var output = new MemoryStream();
        using (var input = new MemoryStream(data))
        {
            using var decomp = new GZipStream(input, CompressionMode.Decompress);
            var buffer = new byte[81920];
            int read;
            while ((read = decomp.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (output.Length + read > maxBytes)
                {
                    throw new InvalidDataException(T($"gRPC gzip响应解压后超过限制: {maxBytes} bytes", $"The decompressed gRPC response exceeds the limit: {maxBytes} bytes"));
                }
                output.Write(buffer, 0, read);
            }
        }
        return output.ToArray();
    }
}


[JsonSourceGenerationOptions(
    GenerationMode = JsonSourceGenerationMode.Metadata,
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
[JsonSerializable(typeof(DashJson))]
internal partial class JsonContext : JsonSerializerContext { }

internal record AudioMaterial(string AudioId, string Title, string PersonName, List<DashAudioInfo> Audio);

internal record DubbingInfo(List<DashAudioInfo> BackgroundAudio, List<AudioMaterial> RoleAudioList);

internal record DashClip(int Start, int End, [property: JsonPropertyName("toastText")] string ToastText);

internal record DashAudioInfo(uint Id, string BaseUrl, List<string> BackupUrl, uint Bandwidth, string Codecs);

internal record DashVideoInfo(uint Id, string BaseUrl, List<string> BackupUrl, uint Bandwidth, uint Codecid);

internal record DashInfo(List<DashVideoInfo> Video, List<DashAudioInfo> Audio);

internal record DashData(ulong Timelength, DashInfo Dash, List<DashClip> ClipInfoList, bool IsPreview);

internal record DashJson(int Code, string Message, int Ttl, DashData Data, DubbingInfo DubbingInfo);
