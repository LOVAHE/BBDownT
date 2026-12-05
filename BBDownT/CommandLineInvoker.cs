using System;
using System.CommandLine;
using System.CommandLine.Help;
using System.CommandLine.Parsing;
using System.Linq;
using System.Threading.Tasks;

namespace BBDownT;

internal static class CommandLineInvoker
{
    private static readonly Argument<string> Url = new("url") { Description = "视频地址 或 av|bv|BV|ep|ss" };
    private static readonly Option<bool> UseTvApi = Create<bool>(["--use-tv-api", "-tv"], "使用TV端解析模式");
    private static readonly Option<bool> UseAppApi = Create<bool>(["--use-app-api", "-app"], "使用APP端解析模式");
    private static readonly Option<bool> UseIntlApi = Create<bool>(["--use-intl-api", "-intl"], "使用国际版(东南亚视频)解析模式");
    private static readonly Option<bool> UseMP4box = Create<bool>(["--use-mp4box"], "使用MP4Box来混流");
    private static readonly Option<string> EncodingPriority = Create<string>(["--encoding-priority", "-e"], "视频及音频编码的选择优先级, 用逗号分割 例: \"hevc,av1,avc,flac,eac3,m4a\"；与 -q 同时使用时越靠前越优先");
    private static readonly Option<string> DfnPriority = Create<string>(["--dfn-priority", "-q"], "画质优先级,用逗号分隔 例: \"8K 超高清, 1080P 高码率, HDR 真彩, 杜比视界\"；与 -e 同时使用时越靠前越优先");
    private static readonly Option<bool> OnlyShowInfo = Create<bool>(["--only-show-info", "-info"], "仅解析音视频和字幕信息，不下载；配合 --sub-only 仅列出字幕");
    private static readonly Option<bool> HideStreams = Create<bool>(["--hide-streams", "-hs"], "不要显示所有可用音视频流");
    private static readonly Option<bool> Interactive = Create<bool>(["--interactive", "-ia"], "交互式选择音视频和字幕；字幕支持多选");
    private static readonly Option<bool> ShowAll = Create<bool>(["--show-all"], "展示所有分P标题");
    private static readonly Option<bool> UseAria2c = Create<bool>(["--use-aria2c", "-aria2"], "调用aria2c进行下载(你需要自行准备好二进制可执行文件)");
    private static readonly Option<string> Aria2cArgs = Create<string>(["--aria2c-args"], "调用aria2c的附加参数(默认参数包含\"-x16 -s16 -j16 -k 5M\", 使用时注意字符串转义)");
    private static readonly Option<bool> MultiThread = Create<bool>(["--multi-thread", "-mt"], "使用多线程下载(默认开启)");
    private static readonly Option<string> SelectPage = Create<string>(["--select-page", "-p"], "选择指定分p或分p范围: (-p 8 或 -p 1,2 或 -p 3-5 或 -p ALL 或 -p LAST 或 -p 3,5,LATEST)");
    private static readonly Option<bool> SimplyMux = Create<bool>(["--simply-mux"], "精简混流，不增加描述、作者等信息");
    private static readonly Option<bool> AudioOnly = Create<bool>(["--audio-only"], "仅下载音频；与 --video-only 同时使用时下载两条独立主流并跳过混流，源不支持时失败");
    private static readonly Option<bool> VideoOnly = Create<bool>(["--video-only"], "仅下载视频；与 --audio-only 同时使用时下载两条独立主流并跳过混流，源不支持时失败");
    private static readonly Option<bool> DanmakuOnly = Create<bool>(["--danmaku-only"], "仅下载弹幕");
    private static readonly Option<bool> CoverOnly = Create<bool>(["--cover-only"], "仅下载封面");
    private static readonly Option<bool> SubOnly = Create<bool>(["--sub-only"], "仅下载字幕");
    internal static readonly Option<bool> Debug = Create<bool>(["--debug"], "输出调试日志");
    private static readonly Option<bool> SkipMux = Create<bool>(["--skip-mux"], "跳过混流步骤");
    private static readonly Option<bool> SkipSubtitle = Create<bool>(["--skip-subtitle"], "跳过字幕下载");
    private static readonly Option<bool> SkipCover = Create<bool>(["--skip-cover"], "跳过封面下载");
    private static readonly Option<bool> ForceHttp = Create<bool>(["--force-http"], "下载音视频时强制使用HTTP协议替换HTTPS（国内模式默认开启，国际模式默认关闭）");
    private static readonly Option<bool> DownloadDanmaku = Create<bool>(["--download-danmaku", "-dd"], "下载弹幕");
    private static readonly Option<string> DownloadDanmakuFormats = Create<string>(["--download-danmaku-formats", "-ddf"], $"指定需下载的弹幕格式, 用逗号分隔, 可选 {string.Join('/', BBDownTDanmakuFormatInfo.AllFormatNames)}, 默认: \"{string.Join(',', BBDownTDanmakuFormatInfo.DefaultFormatsNames)}\"");
    private static readonly Option<bool> SkipAi = Create<bool>(["--skip-ai"], description: "跳过AI字幕下载(默认开启)");
    private static readonly Option<string> SubtitleLanguage = Create<string>(["--subtitle-language"], "筛选字幕语言，逗号分隔；zh/en 匹配语言族，zh-Hans/ai-zh 精确匹配");
    private static readonly Option<string> AiSubtitlePolicy = Create<string>(["--ai-subtitle-policy"], "字幕AI策略: exclude/include/prefer-human/only；显式指定时优先于 --skip-ai");

    static CommandLineInvoker()
    {
        AddValidator(AudioLanguage, AudioLanguageSelection.ValidateCode);
        AddValidator(SubtitleLanguage, SubtitleSelection.ValidateLanguage);
        AddValidator(AiSubtitlePolicy, SubtitleSelection.ValidatePolicy);
        AddValidator(SponsorServer, SponsorSegments.ValidateServer);
        AddValidator(SponsorAction, SponsorSegments.ValidateAction);
        AddValidator(SponsorCategories, SponsorSegments.ValidateCategories);
    }
    private static readonly Option<string> SponsorServer = Create<string>(["--sponsor-server"], "空降助手兼容服务器地址；设置后会查询视频里的恰饭等片段");
    private static readonly Option<string> SponsorAction = Create<string>(["--sponsor-action"], "查到片段后的处理方式：ask 每次询问（仅交互界面），chapter 写成章节，cut 直接剪掉，none 不处理；交互界面默认 ask，命令行默认不处理");
    private static readonly Option<string> SponsorCategories = Create<string>(["--sponsor-categories"], $"要处理的片段类型，逗号分隔，默认 {SponsorSegments.DefaultCategories}；可选 sponsor,selfpromo,interaction,intro,outro,preview,filler,music_offtopic,padding");
    private static readonly Option<bool> VideoAscending = Create<bool>(["--video-ascending"], "视频升序(最小体积优先)");
    private static readonly Option<bool> AudioAscending = Create<bool>(["--audio-ascending"], "音频升序(最小体积优先)");
    private static readonly Option<bool> AllowPcdn = Create<bool>(["--allow-pcdn"], "不替换PCDN域名, 仅在正常情况与--upos-host均无法下载时使用");
    private static readonly Option<string> Language = Create<string>(["--language"], "设置混流的音频语言(代码), 如chi, jpn等");
    private static readonly Option<string> AudioLanguage = Create<string>(["--audio-language"], "选择配音语言，精确匹配 -info 列出的代码；仅默认WEB/DASH模式，输出文件附加语言后缀");
    private static readonly Option<string> UserAgent = Create<string>(["--user-agent", "-ua"], "指定user-agent；登录态默认使用持久化浏览器配置，匿名默认使用随机user-agent");
    private static readonly Option<string> Cookie = Create<string>(["--cookie", "-c"], "设置字符串cookie用以下载网页接口的会员内容");
    private static readonly Option<string> AccessToken = Create<string>(["--access-token", "-token"], "设置access_token用以下载TV/APP接口的会员内容");
    private static readonly Option<string> WorkDir = Create<string>(["--work-dir"], "设置程序的工作目录");
    private static readonly Option<string> FFmpegPath = Create<string>(["--ffmpeg-path"], "设置ffmpeg的路径");
    private static readonly Option<string> Mp4boxPath = Create<string>(["--mp4box-path"], "设置mp4box的路径");
    private static readonly Option<string> Aria2cPath = Create<string>(["--aria2c-path"], "设置aria2c的路径");
    private static readonly Option<string> UposHost = Create<string>(["--upos-host"], "自定义upos服务器");
    private static readonly Option<bool> ForceReplaceHost = Create<bool>(["--force-replace-host"], "强制替换下载服务器host(默认开启)");
    private static readonly Option<bool> SaveArchivesToFile = Create<bool>(["--save-archives-to-file"], "按视频和分P记录下载结果，用于后续跳过已完成的分P");
    private static readonly Option<string> DelayPerPage = Create<string>(["--delay-per-page"], "设置下载合集分P之间的下载间隔时间(单位: 秒, 默认无间隔)");
    private static readonly Option<bool> DownloadAll = Create<bool>(["--download-all"], "导出UP主空间TXT清单后，按清单逐条下载全部投稿");
    private static readonly Option<int> DelayPerVideo = Create<int>(["--delay-per-video"], "批量下载时视频之间的间隔秒数，默认10，0为不等待");
    private static readonly Option<string> FilePattern = Create<string>(["--file-pattern", "-F"], 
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
        $"默认为: {Program.SinglePageDefaultSavePath}\r\n");
    private static readonly Option<string> MultiFilePattern = Create<string>(["--multi-file-pattern", "-M"], $"使用内置变量自定义多P存储文件名:\r\n\r\n默认为: {Program.MultiPageDefaultSavePath}\r\n");
    private static readonly Option<string> Host = Create<string>(["--host"], "指定BiliPlus host(使用BiliPlus需要access_token, 不需要cookie, 解析服务器能够获取你账号的大部分权限!)");
    private static readonly Option<string> EpHost = Create<string>(["--ep-host"], "指定BiliPlus EP host(用于代理api.bilibili.com/pgc/view/web/season, 大部分解析服务器不支持代理该接口)");
    private static readonly Option<string> TvHost = Create<string>(["--tv-host"], "自定义tv端接口请求Host(用于代理api.snm0516.aisee.tv)");
    private static readonly Option<string> Area = Create<string>(["--area"], "(hk|tw|th) 使用BiliPlus时必选, 指定BiliPlus area");
    private static readonly Option<string> ConfigFile = Create<string>(["--config-file"], "读取指定的BBDownT本地配置文件(默认为: BBDownT.config)");//以下仅为兼容旧版本命令行, 不建议使用
    private static readonly Option<string> Aria2cProxy = Create<string>(["--aria2c-proxy"], "调用aria2c进行下载时的代理地址配置", hidden: true);
    private static readonly Option<bool> OnlyHevc = Create<bool>(["--only-hevc", "-hevc"], "只下载hevc编码", hidden: true);
    private static readonly Option<bool> OnlyAvc = Create<bool>(["--only-avc", "-avc"], "只下载avc编码", hidden: true);
    private static readonly Option<bool> OnlyAv1 = Create<bool>(["--only-av1", "-av1"], "只下载av1编码", hidden: true);
    private static readonly Option<bool> AddDfnSubfix = Create<bool>(["--add-dfn-subfix"], "为文件加入清晰度后缀, 如XXX[1080P 高码率]", hidden: true);
    private static readonly Option<bool> NoPaddingPageNum = Create<bool>(["--no-padding-page-num"], "不给分P序号补零", hidden: true);
    private static readonly Option<bool> BandwithAscending = Create<bool>(["--bandwith-ascending"], "比特率升序(最小体积优先)", hidden: true);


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
        internal static MyOption Bind(ParseResult parseResult)
        {
            var option = new MyOption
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
        foreach (var option in rootCommand.Options)
        {
            if (option is HelpOption) option.Description = "显示帮助";
            else if (option is VersionOption) option.Description = "显示版本";
        }
        rootCommand.SetAction(parseResult => action(MyOptionBinder.Bind(parseResult)));

        return rootCommand;
    }
}
