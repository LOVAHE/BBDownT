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
    internal static readonly Argument<string> Url = new("url") { Description = T("视频地址 或 av|bv|BV|ep|ss", "Video URL, or an av|bv|BV|ep|ss ID") };
    internal static readonly Option<string> ConfigFile;
    internal static readonly Option<bool> Debug;
    private static readonly List<Option> Options = [];
    private static readonly List<Action<ParseResult, MyOption>> Binders = [];

    static CommandLineInvoker()
    {
        Add<bool>(["--use-tv-api", "-tv"], (option, value) => option.UseTvApi = value,
            T("使用TV端解析模式", "Use the TV API"));
        Add<bool>(["--use-app-api", "-app"], (option, value) => option.UseAppApi = value,
            T("使用APP端解析模式", "Use the app API"));
        Add<bool>(["--use-intl-api", "-intl"], (option, value) => option.UseIntlApi = value,
            T("使用国际版(东南亚视频)解析模式", "Use the international (Bstation) API for Southeast Asian videos"));
        Add<bool>(["--use-mp4box"], (option, value) => option.UseMP4box = value,
            T("使用MP4Box来混流", "Mux with MP4Box"));
        Add<string>(["--encoding-priority", "-e"], (option, value) => option.EncodingPriority = value,
            T("视频及音频编码的选择优先级, 用逗号分割 例: \"hevc,av1,avc,flac,eac3,m4a\"；与 -q 同时使用时越靠前越优先", "Video and audio codec priority, comma-separated, e.g. \"hevc,av1,avc,flac,eac3,m4a\"; with -q, whichever option comes first takes precedence"));
        Add<string>(["--dfn-priority", "-q"], (option, value) => option.DfnPriority = value,
            T("画质优先级,用逗号分隔 例: \"8K 超高清, 1080P 高码率, HDR 真彩, 杜比视界\"；与 -e 同时使用时越靠前越优先", "Quality priority, comma-separated, e.g. \"8K, 1080P+, HDR, Dolby Vision\" (Chinese names also work); with -e, whichever option comes first takes precedence"));
        Add<bool>(["--only-show-info", "-info"], (option, value) => option.OnlyShowInfo = value,
            T("仅解析音视频和字幕信息，不下载；配合 --sub-only 仅列出字幕", "Show stream and subtitle info without downloading; with --sub-only, list subtitles only"));
        Add<bool>(["--show-all"], (option, value) => option.ShowAll = value,
            T("展示所有分P标题", "Show all part titles"));
        Add<bool>(["--use-aria2c", "-aria2"], (option, value) => option.UseAria2c = value,
            T("调用aria2c进行下载(你需要自行准备好二进制可执行文件)", "Download with aria2c (bring your own binary)"));
        Add<bool>(["--interactive", "-ia"], (option, value) => option.Interactive = value,
            T("交互式选择音视频和字幕；字幕支持多选", "Pick streams and subtitles interactively; multiple subtitles can be selected"));
        Add<bool>(["--hide-streams", "-hs"], (option, value) => option.HideStreams = value,
            T("不要显示所有可用音视频流", "Don't list all available streams"));
        Add<bool>(["--multi-thread", "-mt"], (option, value) => option.MultiThread = value,
            T("使用多线程下载(默认开启)", "Download with multiple threads (on by default)"));
        Add<bool>(["--simply-mux"], (option, value) => option.SimplyMux = value,
            T("精简混流，不增加描述、作者等信息", "Mux without description, author and other metadata"));
        Add<bool>(["--video-only"], (option, value) => option.VideoOnly = value,
            T("仅下载视频；与 --audio-only 同时使用时下载两条独立主流并跳过混流，源不支持时失败", "Download video only; with --audio-only, save both main streams separately without muxing (fails if the source doesn't support it)"));
        Add<bool>(["--audio-only"], (option, value) => option.AudioOnly = value,
            T("仅下载音频；与 --video-only 同时使用时下载两条独立主流并跳过混流，源不支持时失败", "Download audio only; with --video-only, save both main streams separately without muxing (fails if the source doesn't support it)"));
        Add<bool>(["--danmaku-only"], (option, value) => option.DanmakuOnly = value,
            T("仅下载弹幕", "Download danmaku only"));
        Add<bool>(["--sub-only"], (option, value) => option.SubOnly = value,
            T("仅下载字幕", "Download subtitles only"));
        Add<bool>(["--cover-only"], (option, value) => option.CoverOnly = value,
            T("仅下载封面", "Download the cover only"));
        Add<bool>(["--skip-mux"], (option, value) => option.SkipMux = value,
            T("跳过混流步骤", "Skip muxing"));
        Add<bool>(["--skip-subtitle"], (option, value) => option.SkipSubtitle = value,
            T("跳过字幕下载", "Skip subtitles"));
        Add<bool>(["--skip-cover"], (option, value) => option.SkipCover = value,
            T("跳过封面下载", "Skip the cover"));
        Add<bool>(["--force-http"], (option, value) => option.ForceHttp = value,
            T("下载音视频时强制使用HTTP协议替换HTTPS（国内模式默认开启，国际模式默认关闭）", "Force HTTP instead of HTTPS for audio and video (on by default for mainland, off for international)"));
        Add<bool>(["--download-danmaku", "-dd"], (option, value) => option.DownloadDanmaku = value,
            T("下载弹幕", "Download danmaku"));
        Add<string>(["--download-danmaku-formats", "-ddf"], (option, value) => option.DownloadDanmakuFormats = value,
            T($"指定需下载的弹幕格式, 用逗号分隔, 可选 {string.Join('/', BBDownTDanmakuFormatInfo.AllFormatNames)}, 默认: \"{string.Join(',', BBDownTDanmakuFormatInfo.DefaultFormatsNames)}\"", $"Danmaku formats to download, comma-separated: {string.Join('/', BBDownTDanmakuFormatInfo.AllFormatNames)}; default: \"{string.Join(',', BBDownTDanmakuFormatInfo.DefaultFormatsNames)}\""));
        Add<bool>(["--skip-ai"], (option, value) => option.SkipAi = value,
            T("跳过AI字幕下载(默认开启)", "Skip AI subtitles (on by default)"));
        Add<string>(["--subtitle-language"], (option, value) => option.SubtitleLanguage = value,
            T("筛选字幕语言，逗号分隔；zh/en 匹配语言族，zh-Hans/ai-zh 精确匹配", "Filter subtitle languages, comma-separated; zh/en match a language family, zh-Hans/ai-zh match exactly"), SubtitleSelection.ValidateLanguage);
        Add<string>(["--ai-subtitle-policy"], (option, value) => option.AiSubtitlePolicy = value,
            T("字幕AI策略: exclude/include/prefer-human/only；显式指定时优先于 --skip-ai", "AI subtitle policy: exclude/include/prefer-human/only; overrides --skip-ai when set"), SubtitleSelection.ValidatePolicy);
        Add<string>(["--sponsor-server"], (option, value) => option.SponsorServer = value,
            T("空降助手兼容服务器地址；设置后会查询视频里的恰饭等片段", "SponsorBlock-compatible server URL; when set, sponsor and similar segments are looked up"), SponsorSegments.ValidateServer);
        Add<string>(["--sponsor-action"], (option, value) => option.SponsorAction = value,
            T("查到片段后的处理方式：ask 每次询问（仅交互界面），chapter 写成章节，cut 直接剪掉，none 不处理；交互界面默认 ask，命令行默认不处理", "What to do with found segments: ask (prompt each time, interactive UI only), chapter (write as chapters), cut (remove them), none (leave them); defaults to ask in the interactive UI and none on the command line"), SponsorSegments.ValidateAction);
        Add<string>(["--sponsor-categories"], (option, value) => option.SponsorCategories = value,
            T($"要处理的片段类型，逗号分隔，默认 {SponsorSegments.DefaultCategories}；可选 sponsor,selfpromo,interaction,intro,outro,preview,filler,music_offtopic,padding", $"Segment categories to handle, comma-separated; default {SponsorSegments.DefaultCategories}; available: sponsor,selfpromo,interaction,intro,outro,preview,filler,music_offtopic,padding"), SponsorSegments.ValidateCategories);
        Add<bool>(["--video-ascending"], (option, value) => option.VideoAscending = value,
            T("视频升序(最小体积优先)", "Sort video ascending (smallest first)"));
        Add<bool>(["--audio-ascending"], (option, value) => option.AudioAscending = value,
            T("音频升序(最小体积优先)", "Sort audio ascending (smallest first)"));
        Add<bool>(["--allow-pcdn"], (option, value) => option.AllowPcdn = value,
            T("不替换PCDN域名, 仅在正常情况与--upos-host均无法下载时使用", "Don't replace PCDN hosts; use only when neither the default nor --upos-host works"));
        Add<string>(["--file-pattern", "-F"], (option, value) => option.FilePattern = value,
            T(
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
        Add<string>(["--multi-file-pattern", "-M"], (option, value) => option.MultiFilePattern = value,
            T($"使用内置变量自定义多P存储文件名:\r\n\r\n默认为: {Program.MultiPageDefaultSavePath}\r\n", $"Custom file name for multi-part videos, using built-in variables:\r\n\r\nDefault: {Program.MultiPageDefaultSavePath}\r\n"));
        Add<bool>(["--mtime"], (option, value) => option.UsePublishTime = value,
            T("将文件的修改时间设为视频发布时间", "Set the modification time of saved files to the video's publish time"));
        Add<string>(["--select-page", "-p"], (option, value) => (option.SelectPage, option.SelectPageSpecified) = (value, true),
            T("选择指定分p或分p范围: (-p 8 或 -p 1,2 或 -p 3-5 或 -p ALL 或 -p LAST 或 -p 3,5,LATEST)", "Select parts or a range of parts: (-p 8, -p 1,2, -p 3-5, -p ALL, -p LAST or -p 3,5,LATEST)"));
        Add<string>(["--language"], (option, value) => option.Language = value,
            T("设置混流的音频语言(代码), 如chi, jpn等", "Audio language code for muxing, e.g. chi, jpn"));
        Add<string>(["--audio-language"], (option, value) => option.AudioLanguage = value,
            T("选择配音语言，精确匹配 -info 列出的代码；仅默认WEB/DASH模式，输出文件附加语言后缀", "Pick a dubbing language by its exact code from -info; default WEB/DASH mode only; adds a language suffix to output files"), AudioLanguageSelection.ValidateCode);
        Add<string>(["--user-agent", "-ua"], (option, value) => option.UserAgent = value,
            T("指定user-agent；登录态默认使用持久化浏览器配置，匿名默认使用随机user-agent", "Set the user agent; signed-in sessions default to the saved browser profile, anonymous ones to a random user agent"));
        Add<string>(["--cookie", "-c"], (option, value) => option.Cookie = value,
            T("设置字符串cookie用以下载网页接口的会员内容", "Cookie string for downloading premium content via the web API"));
        Add<string>(["--access-token", "-token"], (option, value) => option.AccessToken = value,
            T("设置access_token用以下载TV/APP接口的会员内容", "access_token for downloading premium content via the TV/app API"));
        Add<string>(["--aria2c-args"], (option, value) => option.Aria2cArgs = value,
            T("调用aria2c的附加参数(默认参数包含\"-x16 -s16 -j16 -k 5M\", 使用时注意字符串转义)", "Extra aria2c arguments (defaults include \"-x16 -s16 -j16 -k 5M\"; mind the quoting)"));
        Add<string>(["--work-dir"], (option, value) => option.WorkDir = value,
            T("设置程序的工作目录", "Set the working directory"));
        Add<string>(["--ffmpeg-path"], (option, value) => option.FFmpegPath = value,
            T("设置ffmpeg的路径", "Path to ffmpeg"));
        Add<string>(["--mp4box-path"], (option, value) => option.Mp4boxPath = value,
            T("设置mp4box的路径", "Path to MP4Box"));
        Add<string>(["--aria2c-path"], (option, value) => option.Aria2cPath = value,
            T("设置aria2c的路径", "Path to aria2c"));
        Add<string>(["--upos-host"], (option, value) => option.UposHost = value,
            T("自定义upos服务器", "Custom upos server"));
        Add<bool>(["--force-replace-host"], (option, value) => option.ForceReplaceHost = value,
            T("强制替换下载服务器host(默认开启)", "Force replacing the download server host (on by default)"));
        Add<bool>(["--save-archives-to-file"], (option, value) => option.SaveArchivesToFile = value,
            T("按视频和分P记录下载结果，用于后续跳过已完成的分P", "Record results per video and part so finished parts are skipped next time"));
        Add<string>(["--delay-per-page"], (option, value) => option.DelayPerPage = value,
            T("设置下载合集分P之间的下载间隔时间(单位: 秒, 默认无间隔)", "Delay between parts of a collection, in seconds (no delay by default)"));
        Add<bool>(["--download-all"], (option, value) => option.DownloadAll = value,
            T("导出UP主空间TXT清单后，按清单逐条下载全部投稿", "Export the uploader's uploads to a TXT list, then download every item on it"));
        Add<int>(["--delay-per-video"], (option, value) => option.DelayPerVideo = value,
            T("批量下载时视频之间的间隔秒数，默认10，0为不等待", "Delay between videos in batch downloads, in seconds (default 10, 0 for none)"));
        Add<string>(["--host"], (option, value) => option.Host = value,
            T("指定BiliPlus host(使用BiliPlus需要access_token, 不需要cookie, 解析服务器能够获取你账号的大部分权限!)", "BiliPlus host (needs access_token, not cookie; the parse server gets access to most of your account!)"));
        Add<string>(["--ep-host"], (option, value) => option.EpHost = value,
            T("指定BiliPlus EP host(用于代理api.bilibili.com/pgc/view/web/season, 大部分解析服务器不支持代理该接口)", "BiliPlus EP host (proxies api.bilibili.com/pgc/view/web/season; most parse servers don't support it)"));
        Add<string>(["--tv-host"], (option, value) => option.TvHost = value,
            T("自定义tv端接口请求Host(用于代理api.snm0516.aisee.tv)", "Custom TV API host (proxies api.snm0516.aisee.tv)"));
        Add<string>(["--area"], (option, value) => option.Area = value,
            T("(hk|tw|th) 使用BiliPlus时必选, 指定BiliPlus area", "(hk|tw|th) BiliPlus area, required with BiliPlus"));
        ConfigFile = Create<string>(["--config-file"],
            T("读取指定的BBDownT本地配置文件(默认为: BBDownT.config)", "Read this BBDownT config file (default: BBDownT.config)"));
        ConfigFile.Recursive = true;
        Options.Add(ConfigFile);
        Debug = Add<bool>(["--debug"], (option, value) => option.Debug = value,
            T("输出调试日志", "Print debug logs"));
        Debug.Recursive = true;
        var uiLang = Create<string>(["--ui-lang"],
            T("界面语言：auto 跟随系统，zh 中文，en 英文", "Interface language: auto (follow system), zh, en"), UiText.Validate);
        uiLang.Recursive = true;
        Options.Add(uiLang);
    }

    internal static Option<T> Create<T>(string[] names, string description, Func<T?, string?>? validate = null)
    {
        var option = new Option<T>(names[0], names[1..]) { Description = description };
        if (validate is not null)
        {
            option.Validators.Add(result =>
            {
                if (validate(result.GetValueOrDefault<T>()) is { } error) result.AddError(error);
            });
        }
        return option;
    }

    private static Option<T> Add<T>(string[] names, Action<MyOption, T> set, string description, Func<T?, string?>? validate = null)
    {
        var option = Create<T>(names, description, validate);
        Options.Add(option);
        Binders.Add((parseResult, target) =>
        {
            if (parseResult.GetResult(option) is { Implicit: false }) set(target, parseResult.GetValue(option)!);
        });
        return option;
    }

    private static T Bind<T>(ParseResult parseResult) where T : MyOption, new()
    {
        var option = new T
        {
            Url = parseResult.GetValue(Url)!,
            EncodingPriorityFirst = CommandLineOptionOrder.EncodingPrecedesQuality(
                parseResult.Tokens.Select(token => token.Value))
        };
        foreach (var bind in Binders) bind(parseResult, option);
        return option;
    }

    internal static ServeRequestOptions? ReadTaskDefaults(ParseResult serveCommand, RootCommand rootCommand)
    {
        List<string> arguments = ["config-validation-placeholder"];
        if (serveCommand.GetValue(ConfigFile) is { } path) arguments.Add($"--config-file={path}");
        return BBDownTConfigParser.HandleServerConfig(arguments, rootCommand, quiet: true)
            ? Bind<ServeRequestOptions>(rootCommand.Parse(arguments))
            : null;
    }

    public static RootCommand GetRootCommand(Func<MyOption, Task> action)
    {
        var rootCommand = new RootCommand { Url };
        foreach (var option in Options) rootCommand.Options.Add(option);
        foreach (var option in rootCommand.Options)
        {
            if (option is HelpOption) option.Description = T("显示帮助", "Show help");
            else if (option is VersionOption) option.Description = T("显示版本", "Show version");
        }
        rootCommand.SetAction(parseResult => action(Bind<MyOption>(parseResult)));

        return rootCommand;
    }
}
