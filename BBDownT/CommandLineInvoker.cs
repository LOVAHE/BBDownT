using System;
using System.Collections.Generic;
using System.CommandLine;
using System.CommandLine.Help;
using System.CommandLine.Parsing;
using System.Linq;
using System.Threading.Tasks;
using BBDownT.Core;
using static BBDownT.Core.UiText;

namespace BBDownT;

internal static class CommandLineInvoker
{
    private static readonly Argument<string> Url = new("url") { Description = T("视频地址 或 av|bv|BV|ep|ss", "Video URL, or an av|bv|BV|ep|ss ID") };
    private static readonly Option<bool> UseTvApi = Create<bool>(["--use-tv-api", "-tv"], T("使用TV端解析模式", "Use the TV API"));
    private static readonly Option<bool> UseAppApi = Create<bool>(["--use-app-api", "-app"], T("使用APP端解析模式", "Use the app API"));
    private static readonly Option<bool> UseIntlApi = Create<bool>(["--use-intl-api", "-intl"], T("使用国际版(东南亚视频)解析模式", "Use the international (Bstation) API for Southeast Asian videos"));
    private static readonly Option<bool> UseMP4box = Create<bool>(["--use-mp4box"], T("使用MP4Box来混流", "Mux with MP4Box"));
    private static readonly Option<string> EncodingPriority = Create<string>(["--encoding-priority", "-e"], T("视频及音频编码的选择优先级, 用逗号分割 例: \"hevc,av1,avc,flac,eac3,m4a\"；与 -q 同时使用时越靠前越优先", "Video and audio codec priority, comma-separated, e.g. \"hevc,av1,avc,flac,eac3,m4a\"; with -q, whichever option comes first takes precedence"));
    private static readonly Option<string> DfnPriority = Create<string>(["--dfn-priority", "-q"], T("画质优先级,用逗号分隔 例: \"8K 超高清, 1080P 高码率, HDR 真彩, 杜比视界\"；与 -e 同时使用时越靠前越优先", "Quality priority, comma-separated, e.g. \"8K, 1080P+, HDR, Dolby Vision\" (Chinese names also work); with -e, whichever option comes first takes precedence"));
    private static readonly Option<bool> OnlyShowInfo = Create<bool>(["--only-show-info", "-info"], T("仅解析音视频和字幕信息，不下载；配合 --sub-only 仅列出字幕", "Show stream and subtitle info without downloading; with --sub-only, list subtitles only"));
    private static readonly Option<bool> HideStreams = Create<bool>(["--hide-streams", "-hs"], T("不要显示所有可用音视频流", "Don't list all available streams"));
    private static readonly Option<bool> Interactive = Create<bool>(["--interactive", "-ia"], T("交互式选择音视频和字幕；字幕支持多选", "Pick streams and subtitles interactively; multiple subtitles can be selected"));
    private static readonly Option<bool> ShowAll = Create<bool>(["--show-all"], T("展示所有分P标题", "Show all part titles"));
    private static readonly Option<bool> UseAria2c = Create<bool>(["--use-aria2c", "-aria2"], T("调用aria2c进行下载(你需要自行准备好二进制可执行文件)", "Download with aria2c (bring your own binary)"));
    private static readonly Option<string> Aria2cArgs = Create<string>(["--aria2c-args"], T("调用aria2c的附加参数(默认参数包含\"-x16 -s16 -j16 -k 5M\", 使用时注意字符串转义)", "Extra aria2c arguments (defaults include \"-x16 -s16 -j16 -k 5M\"; mind the quoting)"));
    private static readonly Option<bool> MultiThread = Create<bool>(["--multi-thread", "-mt"], T("使用多线程下载(默认开启)", "Download with multiple threads (on by default)"));
    private static readonly Option<string> SelectPage = Create<string>(["--select-page", "-p"], T("选择指定分p或分p范围: (-p 8 或 -p 1,2 或 -p 3-5 或 -p ALL 或 -p LAST 或 -p 3,5,LATEST)", "Select parts or a range of parts: (-p 8, -p 1,2, -p 3-5, -p ALL, -p LAST or -p 3,5,LATEST)"));
    private static readonly Option<bool> SimplyMux = Create<bool>(["--simply-mux"], T("精简混流，不增加描述、作者等信息", "Mux without description, author and other metadata"));
    private static readonly Option<bool> AudioOnly = Create<bool>(["--audio-only"], T("仅下载音频；与 --video-only 同时使用时下载两条独立主流并跳过混流，源不支持时失败", "Download audio only; with --video-only, save both main streams separately without muxing (fails if the source doesn't support it)"));
    private static readonly Option<bool> VideoOnly = Create<bool>(["--video-only"], T("仅下载视频；与 --audio-only 同时使用时下载两条独立主流并跳过混流，源不支持时失败", "Download video only; with --audio-only, save both main streams separately without muxing (fails if the source doesn't support it)"));
    private static readonly Option<bool> DanmakuOnly = Create<bool>(["--danmaku-only"], T("仅下载弹幕", "Download danmaku only"));
    private static readonly Option<bool> CoverOnly = Create<bool>(["--cover-only"], T("仅下载封面", "Download the cover only"));
    private static readonly Option<bool> SubOnly = Create<bool>(["--sub-only"], T("仅下载字幕", "Download subtitles only"));
    internal static readonly Option<bool> Debug = Create<bool>(["--debug"], T("输出调试日志", "Print debug logs"));
    private static readonly Option<bool> SkipMux = Create<bool>(["--skip-mux"], T("跳过混流步骤", "Skip muxing"));
    private static readonly Option<bool> SkipSubtitle = Create<bool>(["--skip-subtitle"], T("跳过字幕下载", "Skip subtitles"));
    private static readonly Option<bool> SkipCover = Create<bool>(["--skip-cover"], T("跳过封面下载", "Skip the cover"));
    private static readonly Option<bool> ForceHttp = Create<bool>(["--force-http"], T("下载音视频时强制使用HTTP协议替换HTTPS（国内模式默认开启，国际模式默认关闭）", "Force HTTP instead of HTTPS for audio and video (on by default for mainland, off for international)"));
    private static readonly Option<bool> DownloadDanmaku = Create<bool>(["--download-danmaku", "-dd"], T("下载弹幕", "Download danmaku"));
    private static readonly Option<string> DownloadDanmakuFormats = Create<string>(["--download-danmaku-formats", "-ddf"], T($"指定需下载的弹幕格式, 用逗号分隔, 可选 {string.Join('/', BBDownTDanmakuFormatInfo.AllFormatNames)}, 默认: \"{string.Join(',', BBDownTDanmakuFormatInfo.DefaultFormatsNames)}\"", $"Danmaku formats to download, comma-separated: {string.Join('/', BBDownTDanmakuFormatInfo.AllFormatNames)}; default: \"{string.Join(',', BBDownTDanmakuFormatInfo.DefaultFormatsNames)}\""));
    private static readonly Option<bool> SkipAi = Create<bool>(["--skip-ai"], description: T("跳过AI字幕下载(默认开启)", "Skip AI subtitles (on by default)"));
    private static readonly Option<string> SubtitleLanguage = Create<string>(["--subtitle-language"], T("筛选字幕语言，逗号分隔；zh/en 匹配语言族，zh-Hans/ai-zh 精确匹配", "Filter subtitle languages, comma-separated; zh/en match a language family, zh-Hans/ai-zh match exactly"));
    private static readonly Option<string> AiSubtitlePolicy = Create<string>(["--ai-subtitle-policy"], T("字幕AI策略: exclude/include/prefer-human/only；显式指定时优先于 --skip-ai", "AI subtitle policy: exclude/include/prefer-human/only; overrides --skip-ai when set"));

    static CommandLineInvoker()
    {
        AddValidator(AudioLanguage, AudioLanguageSelection.ValidateCode);
        AddValidator(SubtitleLanguage, SubtitleSelection.ValidateLanguage);
        AddValidator(AiSubtitlePolicy, SubtitleSelection.ValidatePolicy);
        AddValidator(SponsorServer, SponsorSegments.ValidateServer);
        AddValidator(SponsorAction, SponsorSegments.ValidateAction);
        AddValidator(SponsorCategories, SponsorSegments.ValidateCategories);
        AddValidator(UiLang, UiText.Validate);
    }
    private static readonly Option<string> SponsorServer = Create<string>(["--sponsor-server"], T("空降助手兼容服务器地址；设置后会查询视频里的恰饭等片段", "SponsorBlock-compatible server URL; when set, sponsor and similar segments are looked up"));
    private static readonly Option<string> SponsorAction = Create<string>(["--sponsor-action"], T("查到片段后的处理方式：ask 每次询问（仅交互界面），chapter 写成章节，cut 直接剪掉，none 不处理；交互界面默认 ask，命令行默认不处理", "What to do with found segments: ask (prompt each time, interactive UI only), chapter (write as chapters), cut (remove them), none (leave them); defaults to ask in the interactive UI and none on the command line"));
    private static readonly Option<string> SponsorCategories = Create<string>(["--sponsor-categories"], T($"要处理的片段类型，逗号分隔，默认 {SponsorSegments.DefaultCategories}；可选 sponsor,selfpromo,interaction,intro,outro,preview,filler,music_offtopic,padding", $"Segment categories to handle, comma-separated; default {SponsorSegments.DefaultCategories}; available: sponsor,selfpromo,interaction,intro,outro,preview,filler,music_offtopic,padding"));
    private static readonly Option<string> UiLang = Create<string>(["--ui-lang"], T("界面语言：auto 跟随系统，zh 中文，en 英文", "Interface language: auto (follow system), zh, en"));
    private static readonly Option<bool> VideoAscending = Create<bool>(["--video-ascending"], T("视频升序(最小体积优先)", "Sort video ascending (smallest first)"));
    private static readonly Option<bool> AudioAscending = Create<bool>(["--audio-ascending"], T("音频升序(最小体积优先)", "Sort audio ascending (smallest first)"));
    private static readonly Option<bool> AllowPcdn = Create<bool>(["--allow-pcdn"], T("不替换PCDN域名, 仅在正常情况与--upos-host均无法下载时使用", "Don't replace PCDN hosts; use only when neither the default nor --upos-host works"));
    private static readonly Option<string> Language = Create<string>(["--language"], T("设置混流的音频语言(代码), 如chi, jpn等", "Audio language code for muxing, e.g. chi, jpn"));
    private static readonly Option<string> AudioLanguage = Create<string>(["--audio-language"], T("选择配音语言，精确匹配 -info 列出的代码；仅默认WEB/DASH模式，输出文件附加语言后缀", "Pick a dubbing language by its exact code from -info; default WEB/DASH mode only; adds a language suffix to output files"));
    private static readonly Option<string> UserAgent = Create<string>(["--user-agent", "-ua"], T("指定user-agent；登录态默认使用持久化浏览器配置，匿名默认使用随机user-agent", "Set the user agent; signed-in sessions default to the saved browser profile, anonymous ones to a random user agent"));
    private static readonly Option<string> Cookie = Create<string>(["--cookie", "-c"], T("设置字符串cookie用以下载网页接口的会员内容", "Cookie string for downloading premium content via the web API"));
    private static readonly Option<string> AccessToken = Create<string>(["--access-token", "-token"], T("设置access_token用以下载TV/APP接口的会员内容", "access_token for downloading premium content via the TV/app API"));
    private static readonly Option<string> WorkDir = Create<string>(["--work-dir"], T("设置程序的工作目录", "Set the working directory"));
    private static readonly Option<string> FFmpegPath = Create<string>(["--ffmpeg-path"], T("设置ffmpeg的路径", "Path to ffmpeg"));
    private static readonly Option<string> Mp4boxPath = Create<string>(["--mp4box-path"], T("设置mp4box的路径", "Path to MP4Box"));
    private static readonly Option<string> Aria2cPath = Create<string>(["--aria2c-path"], T("设置aria2c的路径", "Path to aria2c"));
    private static readonly Option<string> UposHost = Create<string>(["--upos-host"], T("自定义upos服务器", "Custom upos server"));
    private static readonly Option<bool> ForceReplaceHost = Create<bool>(["--force-replace-host"], T("强制替换下载服务器host(默认开启)", "Force replacing the download server host (on by default)"));
    private static readonly Option<bool> SaveArchivesToFile = Create<bool>(["--save-archives-to-file"], T("按视频和分P记录下载结果，用于后续跳过已完成的分P", "Record results per video and part so finished parts are skipped next time"));
    private static readonly Option<string> DelayPerPage = Create<string>(["--delay-per-page"], T("设置下载合集分P之间的下载间隔时间(单位: 秒, 默认无间隔)", "Delay between parts of a collection, in seconds (no delay by default)"));
    private static readonly Option<bool> DownloadAll = Create<bool>(["--download-all"], T("导出UP主空间TXT清单后，按清单逐条下载全部投稿", "Export the uploader's uploads to a TXT list, then download every item on it"));
    private static readonly Option<int> DelayPerVideo = Create<int>(["--delay-per-video"], T("批量下载时视频之间的间隔秒数，默认10，0为不等待", "Delay between videos in batch downloads, in seconds (default 10, 0 for none)"));
    private static readonly Option<string> FilePattern = Create<string>(["--file-pattern", "-F"], T(
        $"使用内置变量自定义单P存储文件名:\r\n\r\n" + 
        $"<videoTitle>: 视频主标题\r\n" + 
        $"<pageNumber>: 视频分P序号\r\n" + 
        $"<pageNumberWithZero>: 视频分P序号(按总分P数位数补零)\r\n" +
        $"<pageNumberWithZero:N>: 视频分P序号(固定至少N位, 1～10)\r\n" +
        $"<pageTitle>: 视频分P标题\r\n" + 
        $"<bvid>: 视频BV号\r\n" + 
        $"<aid>: 视频aid\r\n" + 
        $"<cid>: 视频cid\r\n" + 
        $"<dfn>: 视频清晰度\r\n" + 
        $"<res>: 视频分辨率\r\n" + 
        $"<fps>: 视频帧率\r\n" + 
        $"<videoCodecs>: 视频编码\r\n" + 
        $"<videoBandwidth>: 视频码率\r\n" + 
        $"<audioCodecs>: 音频编码\r\n" + 
        $"<audioBandwidth>: 音频码率\r\n" + 
        $"<ownerName>: 上传者名称\r\n" + 
        $"<ownerMid>: 上传者mid\r\n" + 
        $"<publishDate>: 收藏夹/番剧/合集发布时间\r\n" + 
        $"<videoDate>: 视频发布时间(分p视频发布时间与<publishDate>相同)\r\n" + 
        $"<apiType>: API类型(TV/APP/INTL/WEB)\r\n\r\n" + 
        $"默认为: {Program.SinglePageDefaultSavePath}\r\n",
        $"Custom file name for single-part videos, using built-in variables:\r\n\r\n" +
        $"<videoTitle>: video title\r\n" +
        $"<pageNumber>: part number\r\n" +
        $"<pageNumberWithZero>: part number, zero-padded to the digits of the part count\r\n" +
        $"<pageNumberWithZero:N>: part number, padded to at least N digits (1-10)\r\n" +
        $"<pageTitle>: part title\r\n" +
        $"<bvid>: BV ID\r\n" +
        $"<aid>: aid\r\n" +
        $"<cid>: cid\r\n" +
        $"<dfn>: quality\r\n" +
        $"<res>: resolution\r\n" +
        $"<fps>: frame rate\r\n" +
        $"<videoCodecs>: video codec\r\n" +
        $"<videoBandwidth>: video bitrate\r\n" +
        $"<audioCodecs>: audio codec\r\n" +
        $"<audioBandwidth>: audio bitrate\r\n" +
        $"<ownerName>: uploader name\r\n" +
        $"<ownerMid>: uploader mid\r\n" +
        $"<publishDate>: publish time of the favorites, bangumi or collection\r\n" +
        $"<videoDate>: video publish time (same as <publishDate> for multi-part videos)\r\n" +
        $"<apiType>: API type (TV/APP/INTL/WEB)\r\n\r\n" +
        $"Default: {Program.SinglePageDefaultSavePath}\r\n"));
    private static readonly Option<string> MultiFilePattern = Create<string>(["--multi-file-pattern", "-M"], T($"使用内置变量自定义多P存储文件名:\r\n\r\n默认为: {Program.MultiPageDefaultSavePath}\r\n", $"Custom file name for multi-part videos, using built-in variables:\r\n\r\nDefault: {Program.MultiPageDefaultSavePath}\r\n"));
    private static readonly Option<string> Host = Create<string>(["--host"], T("指定BiliPlus host(使用BiliPlus需要access_token, 不需要cookie, 解析服务器能够获取你账号的大部分权限!)", "BiliPlus host (needs access_token, not cookie; the parse server gets access to most of your account!)"));
    private static readonly Option<string> EpHost = Create<string>(["--ep-host"], T("指定BiliPlus EP host(用于代理api.bilibili.com/pgc/view/web/season, 大部分解析服务器不支持代理该接口)", "BiliPlus EP host (proxies api.bilibili.com/pgc/view/web/season; most parse servers don't support it)"));
    private static readonly Option<string> TvHost = Create<string>(["--tv-host"], T("自定义tv端接口请求Host(用于代理api.snm0516.aisee.tv)", "Custom TV API host (proxies api.snm0516.aisee.tv)"));
    private static readonly Option<string> Area = Create<string>(["--area"], T("(hk|tw|th) 使用BiliPlus时必选, 指定BiliPlus area", "(hk|tw|th) BiliPlus area, required with BiliPlus"));
    internal static readonly Option<string> ConfigFile = Create<string>(["--config-file"], T("读取指定的BBDownT本地配置文件(默认为: BBDownT.config)", "Read this BBDownT config file (default: BBDownT.config)"));//以下仅为兼容旧版本命令行, 不建议使用
    private static readonly Option<string> Aria2cProxy = Create<string>(["--aria2c-proxy"], T("调用aria2c进行下载时的代理地址配置", "Proxy for aria2c downloads"), hidden: true);
    private static readonly Option<bool> OnlyHevc = Create<bool>(["--only-hevc", "-hevc"], T("只下载hevc编码", "Download HEVC only"), hidden: true);
    private static readonly Option<bool> OnlyAvc = Create<bool>(["--only-avc", "-avc"], T("只下载avc编码", "Download AVC only"), hidden: true);
    private static readonly Option<bool> OnlyAv1 = Create<bool>(["--only-av1", "-av1"], T("只下载av1编码", "Download AV1 only"), hidden: true);
    private static readonly Option<bool> AddDfnSubfix = Create<bool>(["--add-dfn-subfix"], T("为文件加入清晰度后缀, 如XXX[1080P 高码率]", "Add a quality suffix to file names, e.g. XXX[1080P 高码率]"), hidden: true);
    private static readonly Option<bool> NoPaddingPageNum = Create<bool>(["--no-padding-page-num"], T("不给分P序号补零", "Don't zero-pad part numbers"), hidden: true);
    private static readonly Option<bool> BandwithAscending = Create<bool>(["--bandwith-ascending"], T("比特率升序(最小体积优先)", "Sort by bitrate ascending (smallest first)"), hidden: true);


    private static Option<T> Create<T>(string[] aliases, string description, bool hidden = false) =>
        new(aliases[0], aliases[1..]) { Description = description, Hidden = hidden };

    private static void AddValidator(Option<string> option, Func<string?, string?> validate)
    {
        option.Validators.Add(result =>
        {
            if (validate(result.GetValueOrDefault<string>()) is { } error) result.AddError(error);
        });
    }

    private static class MyOptionBinder
    {
        internal static T Bind<T>(ParseResult parseResult) where T : MyOption, new()
        {
            var option = new T
            {
                Url = parseResult.GetValue(Url)!,
                EncodingPriorityFirst = CommandLineOptionOrder.EncodingPrecedesQuality(
                    parseResult.Tokens.Select(token => token.Value))
            };

            if (parseResult.GetResult(UseTvApi) is { Implicit: false }) option.UseTvApi = parseResult.GetValue(UseTvApi)!;
            if (parseResult.GetResult(UseAppApi) is { Implicit: false }) option.UseAppApi = parseResult.GetValue(UseAppApi)!;
            if (parseResult.GetResult(UseIntlApi) is { Implicit: false }) option.UseIntlApi = parseResult.GetValue(UseIntlApi)!;
            if (parseResult.GetResult(UseMP4box) is { Implicit: false }) option.UseMP4box = parseResult.GetValue(UseMP4box)!;
            if (parseResult.GetResult(EncodingPriority) is { Implicit: false }) option.EncodingPriority = parseResult.GetValue(EncodingPriority)!;
            if (parseResult.GetResult(DfnPriority) is { Implicit: false }) option.DfnPriority = parseResult.GetValue(DfnPriority)!;
            if (parseResult.GetResult(OnlyShowInfo) is { Implicit: false }) option.OnlyShowInfo = parseResult.GetValue(OnlyShowInfo)!;
            if (parseResult.GetResult(ShowAll) is { Implicit: false }) option.ShowAll = parseResult.GetValue(ShowAll)!;
            if (parseResult.GetResult(UseAria2c) is { Implicit: false }) option.UseAria2c = parseResult.GetValue(UseAria2c)!;
            if (parseResult.GetResult(Interactive) is { Implicit: false }) option.Interactive = parseResult.GetValue(Interactive)!;
            if (parseResult.GetResult(HideStreams) is { Implicit: false }) option.HideStreams = parseResult.GetValue(HideStreams)!;
            if (parseResult.GetResult(MultiThread) is { Implicit: false }) option.MultiThread = parseResult.GetValue(MultiThread)!;
            if (parseResult.GetResult(SimplyMux) is { Implicit: false }) option.SimplyMux = parseResult.GetValue(SimplyMux)!;
            if (parseResult.GetResult(VideoOnly) is { Implicit: false }) option.VideoOnly = parseResult.GetValue(VideoOnly)!;
            if (parseResult.GetResult(AudioOnly) is { Implicit: false }) option.AudioOnly = parseResult.GetValue(AudioOnly)!;
            if (parseResult.GetResult(DanmakuOnly) is { Implicit: false }) option.DanmakuOnly = parseResult.GetValue(DanmakuOnly)!;
            if (parseResult.GetResult(CoverOnly) is { Implicit: false }) option.CoverOnly = parseResult.GetValue(CoverOnly)!;
            if (parseResult.GetResult(SubOnly) is { Implicit: false }) option.SubOnly = parseResult.GetValue(SubOnly)!;
            if (parseResult.GetResult(Debug) is { Implicit: false }) option.Debug = parseResult.GetValue(Debug)!;
            if (parseResult.GetResult(SkipMux) is { Implicit: false }) option.SkipMux = parseResult.GetValue(SkipMux)!;
            if (parseResult.GetResult(SkipSubtitle) is { Implicit: false }) option.SkipSubtitle = parseResult.GetValue(SkipSubtitle)!;
            if (parseResult.GetResult(SkipCover) is { Implicit: false }) option.SkipCover = parseResult.GetValue(SkipCover)!;
            if (parseResult.GetResult(ForceHttp) is { Implicit: false }) option.ForceHttp = parseResult.GetValue(ForceHttp)!;
            if (parseResult.GetResult(DownloadDanmaku) is { Implicit: false }) option.DownloadDanmaku = parseResult.GetValue(DownloadDanmaku)!;
            if (parseResult.GetResult(DownloadDanmakuFormats) is { Implicit: false }) option.DownloadDanmakuFormats = parseResult.GetValue(DownloadDanmakuFormats)!;
            if (parseResult.GetResult(SkipAi) is { Implicit: false }) option.SkipAi = parseResult.GetValue(SkipAi)!;
            if (parseResult.GetResult(SubtitleLanguage) is { Implicit: false }) option.SubtitleLanguage = parseResult.GetValue(SubtitleLanguage);
            if (parseResult.GetResult(AiSubtitlePolicy) is { Implicit: false }) option.AiSubtitlePolicy = parseResult.GetValue(AiSubtitlePolicy);
            if (parseResult.GetResult(SponsorServer) is { Implicit: false }) option.SponsorServer = parseResult.GetValue(SponsorServer);
            if (parseResult.GetResult(SponsorAction) is { Implicit: false }) option.SponsorAction = parseResult.GetValue(SponsorAction);
            if (parseResult.GetResult(SponsorCategories) is { Implicit: false }) option.SponsorCategories = parseResult.GetValue(SponsorCategories);
            if (parseResult.GetResult(VideoAscending) is { Implicit: false }) option.VideoAscending = parseResult.GetValue(VideoAscending)!;
            if (parseResult.GetResult(AudioAscending) is { Implicit: false }) option.AudioAscending = parseResult.GetValue(AudioAscending)!;
            if (parseResult.GetResult(AllowPcdn) is { Implicit: false }) option.AllowPcdn = parseResult.GetValue(AllowPcdn)!;
            if (parseResult.GetResult(FilePattern) is { Implicit: false }) option.FilePattern = parseResult.GetValue(FilePattern)!;
            if (parseResult.GetResult(MultiFilePattern) is { Implicit: false }) option.MultiFilePattern = parseResult.GetValue(MultiFilePattern)!;
            if (parseResult.GetResult(SelectPage) is { Implicit: false })
            {
                option.SelectPage = parseResult.GetValue(SelectPage)!;
                option.SelectPageSpecified = true;
            }
            if (parseResult.GetResult(Language) is { Implicit: false }) option.Language = parseResult.GetValue(Language)!;
            if (parseResult.GetResult(AudioLanguage) is { Implicit: false }) option.AudioLanguage = parseResult.GetValue(AudioLanguage);
            if (parseResult.GetResult(UserAgent) is { Implicit: false }) option.UserAgent = parseResult.GetValue(UserAgent)!;
            if (parseResult.GetResult(Cookie) is { Implicit: false }) option.Cookie = parseResult.GetValue(Cookie)!;
            if (parseResult.GetResult(AccessToken) is { Implicit: false }) option.AccessToken = parseResult.GetValue(AccessToken)!;
            if (parseResult.GetResult(Aria2cArgs) is { Implicit: false }) option.Aria2cArgs = parseResult.GetValue(Aria2cArgs)!;
            if (parseResult.GetResult(WorkDir) is { Implicit: false }) option.WorkDir = parseResult.GetValue(WorkDir)!;
            if (parseResult.GetResult(FFmpegPath) is { Implicit: false }) option.FFmpegPath = parseResult.GetValue(FFmpegPath)!;
            if (parseResult.GetResult(Mp4boxPath) is { Implicit: false }) option.Mp4boxPath = parseResult.GetValue(Mp4boxPath)!;
            if (parseResult.GetResult(Aria2cPath) is { Implicit: false }) option.Aria2cPath = parseResult.GetValue(Aria2cPath)!;
            if (parseResult.GetResult(UposHost) is { Implicit: false }) option.UposHost = parseResult.GetValue(UposHost)!;
            if (parseResult.GetResult(ForceReplaceHost) is { Implicit: false }) option.ForceReplaceHost = parseResult.GetValue(ForceReplaceHost)!;
            if (parseResult.GetResult(SaveArchivesToFile) is { Implicit: false }) option.SaveArchivesToFile = parseResult.GetValue(SaveArchivesToFile)!;
            if (parseResult.GetResult(DelayPerPage) is { Implicit: false }) option.DelayPerPage = parseResult.GetValue(DelayPerPage)!;
            if (parseResult.GetResult(DownloadAll) is { Implicit: false }) option.DownloadAll = parseResult.GetValue(DownloadAll);
            if (parseResult.GetResult(DelayPerVideo) is { Implicit: false }) option.DelayPerVideo = parseResult.GetValue(DelayPerVideo);
            if (parseResult.GetResult(Host) is { Implicit: false }) option.Host = parseResult.GetValue(Host)!;
            if (parseResult.GetResult(EpHost) is { Implicit: false }) option.EpHost = parseResult.GetValue(EpHost)!;
            if (parseResult.GetResult(TvHost) is { Implicit: false }) option.TvHost = parseResult.GetValue(TvHost)!;
            if (parseResult.GetResult(Area) is { Implicit: false }) option.Area = parseResult.GetValue(Area)!;
            if (parseResult.GetResult(Aria2cProxy) is { Implicit: false }) option.Aria2cProxy = parseResult.GetValue(Aria2cProxy)!;
            if (parseResult.GetResult(OnlyHevc) is { Implicit: false }) option.OnlyHevc = parseResult.GetValue(OnlyHevc)!;
            if (parseResult.GetResult(OnlyAvc) is { Implicit: false }) option.OnlyAvc = parseResult.GetValue(OnlyAvc)!;
            if (parseResult.GetResult(OnlyAv1) is { Implicit: false }) option.OnlyAv1 = parseResult.GetValue(OnlyAv1)!;
            if (parseResult.GetResult(AddDfnSubfix) is { Implicit: false }) option.AddDfnSubfix = parseResult.GetValue(AddDfnSubfix)!;
            if (parseResult.GetResult(NoPaddingPageNum) is { Implicit: false }) option.NoPaddingPageNum = parseResult.GetValue(NoPaddingPageNum)!;
            if (parseResult.GetResult(BandwithAscending) is { Implicit: false }) option.BandwithAscending = parseResult.GetValue(BandwithAscending)!;
            return option;
        }
    }

    internal static ServeRequestOptions? ReadTaskDefaults(ParseResult serveCommand, RootCommand rootCommand)
    {
        List<string> arguments = ["config-validation-placeholder"];
        if (serveCommand.GetValue(ConfigFile) is { } path) arguments.Add($"--config-file={path}");
        return BBDownTConfigParser.HandleServerConfig(arguments, rootCommand, quiet: true)
            ? MyOptionBinder.Bind<ServeRequestOptions>(rootCommand.Parse(arguments))
            : null;
    }

    public static RootCommand GetRootCommand(Func<MyOption, Task> action)
    {
        var rootCommand = new RootCommand
        {
            Url,
            UseTvApi,
            UseAppApi,
            UseIntlApi,
            UseMP4box,
            EncodingPriority,
            DfnPriority,
            OnlyShowInfo,
            ShowAll,
            UseAria2c,
            Interactive,
            HideStreams,
            MultiThread,
            SimplyMux,
            VideoOnly,
            AudioOnly,
            DanmakuOnly,
            SubOnly,
            CoverOnly,
            SkipMux,
            SkipSubtitle,
            SkipCover,
            ForceHttp,
            DownloadDanmaku,
            DownloadDanmakuFormats,
            SkipAi,
            SubtitleLanguage,
            AiSubtitlePolicy,
            SponsorServer,
            SponsorAction,
            SponsorCategories,
            VideoAscending,
            AudioAscending,
            AllowPcdn,
            FilePattern,
            MultiFilePattern,
            SelectPage,
            Language,
            AudioLanguage,
            UserAgent,
            Cookie,
            AccessToken,
            Aria2cArgs,
            WorkDir,
            FFmpegPath,
            Mp4boxPath,
            Aria2cPath,
            UposHost,
            ForceReplaceHost,
            SaveArchivesToFile,
            DelayPerPage,
            DownloadAll,
            DelayPerVideo,
            Host,
            EpHost,
            TvHost,
            Area,
            Aria2cProxy,
            OnlyHevc,
            OnlyAvc,
            OnlyAv1,
            AddDfnSubfix,
            NoPaddingPageNum,
            BandwithAscending
        };

        ConfigFile.Recursive = true;
        Debug.Recursive = true;
        rootCommand.Options.Add(ConfigFile);
        rootCommand.Options.Add(Debug);
        UiLang.Recursive = true;
        rootCommand.Options.Add(UiLang);
        foreach (var option in rootCommand.Options)
        {
            if (option is HelpOption) option.Description = T("显示帮助", "Show help");
            else if (option is VersionOption) option.Description = T("显示版本", "Show version");
        }
        rootCommand.SetAction(parseResult => action(MyOptionBinder.Bind<MyOption>(parseResult)));

        return rootCommand;
    }
}
