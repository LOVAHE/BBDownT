using System;
using System.Collections.Generic;
using System.CommandLine;
using System.CommandLine.Parsing;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using static BBDownT.Core.Entity.Entity;
using static BBDownT.BBDownTUtil;
using static BBDownT.Core.Logger;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using BBDownT.Core;
using static BBDownT.Core.UiText;
using BBDownT.Core.Util;
using System.CommandLine.Help;
using BBDownT.Core.Entity;
using BBDownT.Server;
using System.Globalization;

namespace BBDownT;

partial class Program
{
    private static readonly string BACKUP_HOST = DownloadNodes.DefaultHost;
    public static string SinglePageDefaultSavePath { get; set; } = "<videoTitle>";
    public static string MultiPageDefaultSavePath { get; set; } = "<videoTitle>/[P<pageNumberWithZero:2>]<pageTitle>";

    public static readonly string APP_DIR = Path.GetDirectoryName(Environment.ProcessPath)!;

    private static string FormatTimeStamp(long ts, string format, bool logErrors = true)
    {
        try
        {
            return ts == 0 ? "null" : DateTimeOffset.FromUnixTimeSeconds(ts).ToLocalTime().ToString(format);
        }
        catch (FormatException)
        {
            if (logErrors) LogError(T($"日期格式无效: {format}", $"Invalid date format: {format}"));
        }
        catch (ArgumentException)
        {
            if (logErrors) LogError(T($"时间戳超出范围: {ts}", $"Timestamp out of range: {ts}"));
        }
        return ts.ToString();
    }

    private static void Console_CancelKeyPress(object? sender, ConsoleCancelEventArgs e)
    {
        BBDownTLoginUtil.DeleteQrCodeIfShown();
        if (TuiApp.Active) TuiApp.Interrupt();
        else LogWarn("Force Exit...");
        try
        {
            Console.ResetColor();
            Console.CursorVisible = true;
            if (!OperatingSystem.IsWindows())
                System.Diagnostics.Process.Start("stty", "echo");
        }
        catch { }
        Environment.Exit(130);
    }

    public static Task<int> Main(params string[] args)
    {
        if (args is [TaskProcess.Argument]) return TaskWorker.RunAsync();
        UiText.ApplyForCommandLine(args, Path.Combine(APP_DIR, BBDownTConfigParser.FileName),
            Path.Combine(APP_DIR, BBDownTConfigParser.ServerFileName));
        if (args is not ["--update"])
        {
            Console.CancelKeyPress += Console_CancelKeyPress;
        }
        if (TuiApp.CanRun(args)) return TuiApp.RunAsync();
        return InvokeCommandLineAsync(
            args,
            RunApp,
            () => LegacyLocalFileMigration.Run(APP_DIR),
            BBDownTSelfUpdater.RunAsync,
            BBDownTIntlLoginUtil.RunAsync);
    }

    internal static async Task<int> InvokeCommandLineAsync(
        string[] args,
        Func<MyOption, Task> runApp,
        Func<int> migrate,
        Func<Task<int>>? update = null,
        Func<bool, Task<int>>? loginIntl = null,
        Func<Task<int>>? login = null,
        Func<Task<int>>? loginTv = null,
        Func<CancellationToken, Task<int>>? nodes = null)
    {
        var rootCommand = CommandLineInvoker.GetRootCommand(runApp);
        var updateOption = new Option<bool>("--update")
        {
            Description = T("将独立可执行程序更新到最新版本（测试版可更新到同版本号的后续测试版）；需单独使用", "Update the standalone executable to the latest version (betas can update to later betas of the same version); use on its own"),
            Arity = ArgumentArity.Zero
        };
        string updateUsageError = T("--update需要单独使用，不能与视频地址或其他参数一起传入", "--update must be used on its own, without a URL or other options");
        updateOption.Validators.Add(result =>
        {
            if (!result.Implicit) result.AddError(updateUsageError);
        });
        rootCommand.Options.Add(updateOption);
        var migrateOption = new Option<bool>("--migrate")
        {
            Description = T("手动迁移程序目录中的旧版BBDown配置、登录文件和下载记录", "Migrate the legacy BBDown config, login files and download archive in the program folder"),
            Arity = ArgumentArity.Zero
        };
        string migrationUsageError = T("--migrate需要单独使用，不能与视频地址或其他参数一起传入", "--migrate must be used on its own, without a URL or other options");
        migrateOption.Validators.Add(result =>
        {
            if (!result.Implicit) result.AddError(migrationUsageError);
        });
        rootCommand.Options.Add(migrateOption);
        Command loginCommand = new(
            "login",
            T("通过APP扫描二维码以登录您的WEB账号", "Sign in to the web API by scanning a QR code in the Bilibili app"));
        rootCommand.Subcommands.Add(loginCommand);
        Command loginTVCommand = new(
            "logintv",
            T("通过APP扫描二维码以登录您的TV账号", "Sign in to the TV API by scanning a QR code in the Bilibili app"));
        rootCommand.Subcommands.Add(loginTVCommand);
        var loginIntlCommand = new Command("loginintl", T("登录国际站 BiliBili（Bstation），默认使用国际版 App 扫码", "Sign in to Bilibili international (Bstation); scans a QR code in the Bstation app by default"));
        var importIntlCookie = new Option<bool>("--cookie", "--import-cookie")
        {
            Description = T("手动输入并保存国际站 Cookie（输入不回显）", "Enter and save an international cookie manually (input is hidden)"),
            Arity = ArgumentArity.Zero
        };
        loginIntlCommand.Options.Add(importIntlCookie);
        loginIntlCommand.SetAction(parseResult =>
            (loginIntl ?? BBDownTIntlLoginUtil.RunAsync)(parseResult.GetValue(importIntlCookie)));
        rootCommand.Subcommands.Add(loginIntlCommand);
        var nodesCommand = new Command("nodes", T("列出下载节点并测速", "List the download nodes and test their speed"));
        nodesCommand.SetAction((_, token) => (nodes ?? NodeSpeedTest.PrintAsync)(token));
        rootCommand.Subcommands.Add(nodesCommand);
        var serverUrlOpt = new Option<string>("--listen", "-l")
        {
            Description = T("服务器监听url", "URL for the server to listen on")
        };
        var serverTokenOpt = new Option<string>("--api-token")
        {
            Description = T("服务器API鉴权Token，多个Token用半角逗号分隔，未配置时会自动生成", "Server API tokens, comma-separated; generated automatically if not set")
        };
        var serverAllowAria2cArgsOpt = new Option<bool>("--server-allow-aria2c-args")
        {
            Description = T("允许服务器任务传入aria2c附加参数", "Allow server tasks to pass extra aria2c arguments")
        };
        var serverAllowCustomOutputOpt = new Option<bool>("--server-allow-custom-output")
        {
            Description = T("允许服务器任务自定义工作目录和绝对/上级输出路径", "Allow server tasks to set the working directory and absolute or parent output paths")
        };
        var serverAllowCustomNetworkHostsOpt = new Option<bool>("--server-allow-custom-network-hosts")
        {
            Description = T("允许服务器任务自定义解析和下载相关Host", "Allow server tasks to set custom API and download hosts")
        };
        var serverAllowPrivateCallbacksOpt = new Option<bool>("--server-allow-private-callbacks")
        {
            Description = T("允许服务器任务回调内网或本机地址", "Allow server task callbacks to private or local addresses")
        };
        var serverDownloadRootOpt = new Option<string>("--server-download-root")
        {
            Description = T("服务器下载根目录，默认使用当前工作目录", "Server download root (default: the current working directory)")
        };
        var serverMaxQueueOpt = new Option<int>("--server-max-queue")
        {
            Description = T("服务器任务队列最大长度，默认100", "Maximum server task queue length (default 100)")
        };
        var serverConcurrencyOpt = new Option<int>(ApiV2.ConcurrencyOption)
        {
            Description = T("并发任务数，默认 2", "Concurrent tasks (default 2)")
        };
        var serverMaxFinishedOpt = new Option<int>("--server-max-finished")
        {
            Description = T("服务器最多保留的已完成任务数，默认1000", "Maximum finished tasks the server keeps (default 1000)")
        };
        var serverFinishedRetentionHoursOpt = new Option<int>("--server-finished-retention-hours")
        {
            Description = T("服务器已完成任务保留小时数，默认24", "Hours the server keeps finished tasks (default 24)")
        };
        var allowInsecureTlsOpt = new Option<bool>("--allow-insecure-tls")
        {
            Description = T("允许忽略TLS证书错误", "Ignore TLS certificate errors")
        };
        var cookieAllowedDomainsOpt = new Option<string>("--cookie-allowed-domains")
        {
            Description = T("允许携带Cookie的域名列表，用逗号分隔", "Domains allowed to receive the cookie, comma-separated")
        };
        var maxGrpcMessageMbOpt = new Option<int>("--max-grpc-message-mb")
        {
            Description = T("gRPC响应最大解压大小(MiB)，默认64", "Maximum decompressed gRPC response size in MiB (default 64)")
        };
        serverTokenOpt.Recursive = true;
        rootCommand.Options.Add(serverTokenOpt);
        Command runAsServerCommand = new(
                "serve",
                T("以服务器模式运行", "Run in server mode"))
            { serverUrlOpt, serverAllowAria2cArgsOpt, serverAllowCustomOutputOpt, serverAllowCustomNetworkHostsOpt, serverAllowPrivateCallbacksOpt, serverDownloadRootOpt, serverMaxQueueOpt, serverConcurrencyOpt, serverMaxFinishedOpt, serverFinishedRetentionHoursOpt, allowInsecureTlsOpt, cookieAllowedDomainsOpt, maxGrpcMessageMbOpt };
        runAsServerCommand.SetAction(parseResult => StartServer(
            parseResult.GetValue(serverUrlOpt),
            parseResult.GetValue(serverTokenOpt),
            parseResult.GetValue(serverAllowAria2cArgsOpt),
            parseResult.GetValue(serverAllowCustomOutputOpt),
            parseResult.GetValue(serverAllowCustomNetworkHostsOpt),
            parseResult.GetValue(serverAllowPrivateCallbacksOpt),
            parseResult.GetValue(serverDownloadRootOpt),
            parseResult.GetValue(serverMaxQueueOpt),
            parseResult.GetValue(serverConcurrencyOpt),
            parseResult.GetValue(serverMaxFinishedOpt),
            parseResult.GetValue(serverFinishedRetentionHoursOpt),
            parseResult.GetValue(allowInsecureTlsOpt),
            parseResult.GetValue(cookieAllowedDomainsOpt),
            parseResult.GetValue(maxGrpcMessageMbOpt),
            parseResult.GetValue(CommandLineInvoker.Debug),
            Path.GetFullPath(parseResult.GetValue(CommandLineInvoker.ConfigFile)
                ?? Path.Combine(APP_DIR, BBDownTConfigParser.ServerFileName)),
            CommandLineInvoker.ReadTaskDefaults(parseResult, rootCommand)));
        rootCommand.Subcommands.Add(runAsServerCommand);
        rootCommand.Description = T("BBDownT是一个免费且便捷高效的哔哩哔哩下载/解析软件.", "BBDownT is a free, fast and easy Bilibili downloader.");
        rootCommand.TreatUnmatchedTokensAsErrors = true;
        rootCommand.Directives.Add(new DiagramDirective());
        rootCommand.Directives.Add(new EnvironmentVariablesDirective());

        //WEB登录
        loginCommand.SetAction(_ => (login ?? (() => BBDownTLoginUtil.LoginWEB()))());

        //TV登录
        loginTVCommand.SetAction(_ => (loginTv ?? (() => BBDownTLoginUtil.LoginTV()))());

        var parserConfiguration = new ParserConfiguration { EnablePosixBundling = false };
        var invocationConfiguration = new InvocationConfiguration
        {
            EnableDefaultExceptionHandler = false,
            ProcessTerminationTimeout = null
        };
        async Task<int> InvokeAsync(string[] arguments)
        {
            try
            {
                return await rootCommand.Parse(arguments, parserConfiguration).InvokeAsync(invocationConfiguration);
            }
            catch (Exception ex)
            {
                LogError(Config.DEBUG_LOG ? RedactSensitiveText(ex.ToString()) : ErrorText.Describe(ex));
                try { Console.CursorVisible = true; } catch { }
                Thread.Sleep(3000);
                Environment.Exit(1);
                return 1;
            }
        }

        // Let the built-in version middleware run before required-URL checks.
        // A standalone version query must not migrate or load user files.
        if (args.Length == 1 && args[0] == "--version")
        {
            return await InvokeAsync(args);
        }

        if (args.Any(arg => arg == "-update"))
        {
            Console.Error.WriteLine(T("无法识别选项 '-update'，请使用 '--update'", "Unknown option '-update'; did you mean '--update'?"));
            return 1;
        }

        if (args.Length == 1 && args[0] == "--update")
        {
            if (update is null)
            {
                Console.Error.WriteLine(T("当前命令入口未配置更新程序", "No updater is configured for this entry point"));
                return 1;
            }
            return await update();
        }

        if (args.Length == 1 && args[0] == "--migrate")
        {
            return migrate();
        }

        var newArgsList = new List<string>();
        var commandLineResult = rootCommand.Parse(args);

        if (commandLineResult.GetResult(updateOption) is { Implicit: false })
        {
            Console.Error.WriteLine(updateUsageError);
            return 1;
        }

        if (commandLineResult.GetResult(migrateOption) is { Implicit: false })
        {
            Console.Error.WriteLine(migrationUsageError);
            return 1;
        }

        //显式抛出异常
        if (commandLineResult.Errors.Any())
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.Error.WriteLine(RedactSensitiveText(CommandLineLogSanitizer.SanitizeText(commandLineResult.Errors.First().Message)));
            Console.ResetColor();
            Console.Error.WriteLine(T($"请使用 BBDownT --help 查看帮助", "Run BBDownT --help for usage"));
            return 1;
        }

        if (commandLineResult.UnmatchedTokens.Count > 0)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.Error.WriteLine(RedactSensitiveText(CommandLineLogSanitizer.SanitizeText($"Unrecognized command or argument '{commandLineResult.UnmatchedTokens[0]}'.")));
            Console.ResetColor();
            Console.Error.WriteLine(T($"请使用 BBDownT --help 查看帮助", "Run BBDownT --help for usage"));
            return 1;
        }

        Config.DEBUG_LOG = commandLineResult.GetValue(CommandLineInvoker.Debug);

        if (commandLineResult.CommandResult.Command.Name == "loginintl")
        {
            if (!args.Any(argument => argument is "--help" or "-h" or "-?"))
                return await InvokeAsync(args);
            var parentSymbols = rootCommand.Arguments.Cast<Symbol>().Concat(rootCommand.Options)
                .Where(symbol => symbol is not HelpOption && symbol != CommandLineInvoker.Debug)
                .Select(symbol => (Symbol: symbol, WasHidden: symbol.Hidden)).ToArray();
            try
            {
                foreach (var state in parentSymbols) state.Symbol.Hidden = true;
                return await InvokeAsync(args);
            }
            finally
            {
                foreach (var state in parentSymbols) state.Symbol.Hidden = state.WasHidden;
            }
        }

        if (commandLineResult.CommandResult.Command != rootCommand)
        {
            // 服务器模式需要完整的arg列表
            if (commandLineResult.CommandResult.Command.Name.ToLower() == "serve")
            {
                newArgsList.AddRange(args);
                if (!BBDownTConfigParser.HandleServerConfig(newArgsList, rootCommand, "serve"))
                {
                    return 1;
                }
                return await InvokeAsync(newArgsList.ToArray());
            }
            newArgsList.Add(commandLineResult.CommandResult.Command.Name);
            if (commandLineResult.Action is HelpAction) newArgsList.Add("--help");
            return await InvokeAsync(newArgsList.ToArray());
        }

        foreach (var a in commandLineResult.CommandResult.Children.OfType<ArgumentResult>().Where(result => result.Tokens.Count > 0))
        {
            newArgsList.Add(a.Tokens[0].Value);
        }
        foreach (var o in CommandLineOptionOrder.ByAppearance(
            commandLineResult.CommandResult.Children.OfType<OptionResult>(),
            args))
        {
            newArgsList.AddRange(CommandLineOptionOrder.Arguments(o));
        }

        Console.BackgroundColor = ConsoleColor.DarkBlue;
        Console.ForegroundColor = ConsoleColor.White;
        var ver = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version!;
        var version = BBDownTSelfUpdater.CurrentVersion()?.ToString() ?? $"{ver.Major}.{ver.Minor}.{ver.Build}";
        Console.Write($"BBDownT version {version}, Bilibili Downloader.\r\n");
        Console.ResetColor();
        Console.Write(T("遇到问题请首先到以下地址查阅有无相关信息：\r\nhttps://github.com/LOVAHE/BBDownT/issues\r\n", "Having trouble? Check the issues first:\r\nhttps://github.com/LOVAHE/BBDownT/issues\r\n"));
        Console.WriteLine();

        //处理配置文件
        if (!BBDownTConfigParser.HandleConfig(newArgsList, rootCommand))
        {
            return 1;
        }

        return await InvokeAsync(newArgsList.ToArray());
    }

    private static Task RunApp(MyOption myOption)
    {
        //检测更新
        _ = CheckUpdateAsync();
        return DoWorkAsync(myOption);
    }

    private static int StartServer(
        string? listenUrl,
        string? apiToken,
        bool allowAria2cArgs,
        bool allowCustomOutput,
        bool allowCustomNetworkHosts,
        bool allowPrivateCallbacks,
        string? downloadRoot,
        int maxQueueLength,
        int concurrency,
        int maxFinishedTasks,
        int finishedRetentionHours,
        bool allowInsecureTls,
        string? cookieAllowedDomains,
        int maxGrpcMessageMb,
        bool debug,
        string configFile,
        ServeRequestOptions? taskDefaults)
    {
        if (taskDefaults is null) return 1;
        Config.DEBUG_LOG = ServerDebug = debug;
        var defaultListenUrl = "http://127.0.0.1:23333";
        var actualListenUrl = string.IsNullOrEmpty(listenUrl) ? defaultListenUrl : listenUrl;
        ApplyServeSecurityOptions(allowInsecureTls, cookieAllowedDomains, maxGrpcMessageMb);
        var defaults = new BBDownTServerOptions();
        var serverOptions = defaults with
        {
            AllowAria2cArgs = allowAria2cArgs,
            AllowCustomOutput = allowCustomOutput,
            AllowCustomNetworkHosts = allowCustomNetworkHosts,
            AllowPrivateCallbacks = allowPrivateCallbacks,
            DownloadRoot = string.IsNullOrWhiteSpace(downloadRoot) ? defaults.DownloadRoot : downloadRoot,
            MaxQueueLength = maxQueueLength > 0 ? maxQueueLength : defaults.MaxQueueLength,
            Concurrency = concurrency > 0 ? concurrency : defaults.Concurrency,
            MaxFinishedTasks = maxFinishedTasks > 0 ? maxFinishedTasks : defaults.MaxFinishedTasks,
            FinishedTaskRetentionSeconds = finishedRetentionHours > 0
                ? finishedRetentionHours * 60L * 60L
                : defaults.FinishedTaskRetentionSeconds,
            ConfigFile = configFile
        };
        //检测更新
        _ = CheckUpdateAsync();
        var server = new BBDownTApiServer(serverOptions, taskDefaults);
        server.SetUpServer();
        server.Run(actualListenUrl, apiToken);
        return 0;
    }

    private static void ApplyServeSecurityOptions(bool allowInsecureTls, string? cookieAllowedDomains, int maxGrpcMessageMb)
    {
        Config.ALLOW_INSECURE_TLS = allowInsecureTls;
        if (!string.IsNullOrWhiteSpace(cookieAllowedDomains))
        {
            Config.COOKIE_ALLOWED_DOMAINS = cookieAllowedDomains
                .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .ToArray();
        }
        if (maxGrpcMessageMb > 0)
        {
            Config.MAX_GRPC_MESSAGE_BYTES = checked(maxGrpcMessageMb * 1024 * 1024);
        }
    }

    internal static bool ServerDebug { get; set; }

    public static WorkSettings SetUpWork(MyOption myOption)
    {
        //处理废弃选项
        HandleDeprecatedOptions(myOption);

        //处理冲突选项
        HandleConflictingOptions(myOption);

        //寻找并设置所需的二进制文件路径
        FindBinaries(myOption);

        //切换工作目录
        ChangeWorkingDir(myOption);

        //解析优先级
        var encodingPriority = ParseEncodingPriority(myOption, out var firstEncoding);
        var dfnPriority = ParseDfnPriority(myOption);

        //优先使用用户设置的UA
        HTTPUtil.UserAgent = myOption.UserAgent;

        bool downloadDanmaku = myOption.DownloadDanmaku || myOption.DanmakuOnly;
        BBDownTDanmakuFormat[] downloadDanmakuFormats = ParseDownloadDanmakuFormats(myOption);

        int delay = Convert.ToInt32(myOption.DelayPerPage);
        Config.DEBUG_LOG = myOption.Debug || (myOption is ServeRequestOptions && ServerDebug);
        Config.HOST = myOption.Host;
        Config.EPHOST = myOption.EpHost;
        Config.TVHOST = myOption.TvHost;
        Config.AREA = myOption.Area;
        Config.COOKIE = myOption.Cookie;
        Config.COOKIE_IS_INTL = myOption.UseIntlApi;
        Config.TOKEN = myOption.AccessToken.Replace("access_token=", "");
        TrustConfiguredCookieHosts(myOption);

        LogDebug("AppDirectory: {0}", APP_DIR);
        LogDebug(T("运行参数：{0}", "Options: {0}"), JsonSerializer.Serialize(myOption, SourceGenerationContext.Default.MyOption));
        return new WorkSettings(encodingPriority, dfnPriority, firstEncoding, downloadDanmaku, downloadDanmakuFormats, delay);
    }

    private static void TrustConfiguredCookieHosts(MyOption myOption)
    {
        if (myOption is ServeRequestOptions) return;
        var configuredHosts = new[] { myOption.Host, myOption.EpHost }
            .Select(NormalizeCookieAllowedDomain)
            .Where(host => !string.IsNullOrWhiteSpace(host))
            .Select(host => host!);

        Config.COOKIE_ALLOWED_DOMAINS = Config.COOKIE_ALLOWED_DOMAINS
            .Concat(configuredHosts)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static string? NormalizeCookieAllowedDomain(string hostOrUrl)
    {
        if (string.IsNullOrWhiteSpace(hostOrUrl))
        {
            return null;
        }

        var value = hostOrUrl.Trim();
        var uriValue = value.Contains("://", StringComparison.Ordinal) ? value : "https://" + value;
        if (!Uri.TryCreate(uriValue, UriKind.Absolute, out var uri) || string.IsNullOrWhiteSpace(uri.Host))
        {
            return null;
        }

        return uri.Host.Trim('.');
    }

    public static async Task<(string fetchedAid, VInfo vInfo, string apiType)> GetVideoInfoAsync(MyOption myOption,
        Action<string>? onAidResolved = null)
    {
        // 加载认证信息
        string? webCookieFilePath = LoadCredentials(myOption);
        if (!myOption.UseIntlApi)
            await BBDownTCookieRefreshUtil.TryRefreshCookieAsync(webCookieFilePath);

        // 检测是否登录了账号
        if (myOption is { UseIntlApi: false, UseTvApi: false } && Config.AREA == "")
        {
            if (BBDownTCookieRefreshUtil.IsMissingBiliJct(Config.COOKIE))
                LogWarn(T("当前Cookie缺少bili_jct，部分请求可能被拒绝；请重新执行 BBDownT login 或在 -c 中补全Cookie。将继续尝试下载。", "The cookie is missing bili_jct, so some requests may be rejected; run BBDownT login again or pass the full cookie with -c. Continuing anyway."));
            Log(T("检测账号登录...", "Checking sign-in..."));
            if (!await CheckLogin())
            {
                LogWarn(T("你尚未登录B站账号, 解析可能受到限制", "Not signed in to Bilibili; some content may be unavailable"));
            }
        }

        Log(T("获取aid...", "Getting aid..."));
        string aidOri = await GetAvIdAsync(myOption.Url);
        Log(T($"获取aid结束: {aidOri}", $"Got aid: {aidOri}"));

        if (string.IsNullOrEmpty(aidOri))
        {
            throw new Exception(T("输入有误", "Invalid input"));
        }
        onAidResolved?.Invoke(aidOri);

        Log(T("获取视频信息...", "Fetching video info..."));
        IFetcher fetcher = FetcherFactory.CreateFetcher(aidOri, myOption.UseIntlApi);
        VInfo? vInfo = null;

        try
        {
            vInfo = fetcher is BBDownT.Core.Fetcher.SpaceVideoFetcher
                ? await BBDownT.Core.Fetcher.SpaceVideoFetcher.FetchAsync(aidOri, url => HTTPUtil.GetWebSourceAsync(url),
                    (path, content) => WriteSpaceExportAsync(path, content, myOption.RestrictedOutputRoot))
                : await fetcher.FetchAsync(aidOri);
        }
        catch (BilibiliApiException e) when (!myOption.UseIntlApi && aidOri.StartsWith("ep:", StringComparison.Ordinal)
            && e.Code == BBDownTUtil.NotFoundCode)
        {
            var epId = aidOri["ep:".Length..];
            throw await BBDownTUtil.DescribeMissingBangumiAsync(e, $"https://www.bilibili.com/bangumi/play/ep{epId}", epId,
                HTTPUtil.GetWebSourceAsync);
        }

        string title = vInfo.Title;
        long pubTime = vInfo.PubTime;
        LogColor(T("视频标题: ", "Title: ") + title);
        if (pubTime != 0)
        {
            Log(T("发布时间: ", "Published: ") + FormatTimeStamp(pubTime, "yyyy-MM-dd HH:mm:ss zzz"));
        }
        var bvid = vInfo.PagesInfo.FirstOrDefault()?.bvid;
        if (!string.IsNullOrEmpty(bvid) && !myOption.UseIntlApi)
        {
            Log(T($"视频URL: https://www.bilibili.com/video/{bvid}/", $"Video URL: https://www.bilibili.com/video/{bvid}/"));
        }
        var mid = vInfo.PagesInfo.FirstOrDefault(p => !string.IsNullOrEmpty(p.ownerMid))?.ownerMid;
        if (!string.IsNullOrEmpty(mid))
        {
            Log(T($"UP主页: https://space.bilibili.com/{mid}", $"Uploader: https://space.bilibili.com/{mid}"));
        }

        if (vInfo.IsSteinGate && myOption.UseTvApi)
        {
            Log(T("视频为互动视频，暂时不支持tv下载，修改为默认下载", "Interactive videos can't be downloaded via the TV API yet; using the default API"));
            myOption.UseTvApi = false;
        }
        string apiType = GetApiType(myOption);

        //打印分P信息
        List<Page> pagesInfo = vInfo.PagesInfo;
        bool more = false;
        foreach (Page p in pagesInfo)
        {
            if (!myOption.ShowAll)
            {
                if (more && p.index != pagesInfo.Count) continue;
                if (!more && p.index > 5)
                {
                    Log("......");
                    more = true;
                    continue;
                }
            }

            Log($"P{p.index}: [{(myOption.UseIntlApi ? p.epid : p.cid)}] [{p.title}] [{FormatTime(p.dur)}]");
        }
        return (aidOri, vInfo, apiType);
    }

    // Match the request dispatcher: INTL takes precedence, then APP, then TV.
    internal static string GetApiType(MyOption option)
        => option.UseIntlApi ? "INTL" : option.UseAppApi ? "APP" : option.UseTvApi ? "TV" : "WEB";

    internal static Task WriteSpaceExportAsync(string path, string content, string? restrictedRoot,
        Func<string, string, Task>? write = null, Func<string, bool>? isLink = null)
    {
        path = OutputPathPolicy.ResolveArtifact(path, restrictedRoot, isLink);
        return (write ?? ((destination, text) => File.WriteAllTextAsync(destination, text)))(path, content);
    }

    public static async Task DownloadPagesAsync(MyOption myOption, VInfo vInfo, WorkSettings settings, string fetchedAid, string apiType,
        DownloadTask? relatedTask = null, Func<string, string, string?, Task<ParsedResult>>? fetchTracks = null)
    {
        // Compose legacy side effects here; the runner only owns page scheduling.
        List<string>? selectedPages = GetSelectedPages(myOption, vInfo);
        Log(T($"共计 {vInfo.PagesInfo.Count} 个分P, 已选择：", $"Parts: {vInfo.PagesInfo.Count}, selected: ") + (selectedPages == null ? "ALL" : string.Join(",", selectedPages)));

        var plan = PageDownloadPlan.Create(
            vInfo, myOption, selectedPages, SinglePageDefaultSavePath, MultiPageDefaultSavePath);
        bool IsArchived(string archiveKey)
        {
            using var archive = relatedTask?.Claim?.Invoke(TaskClaims.Archive);
            return CheckAidFromFile(archiveKey);
        }
        void Archive(string archiveKey)
        {
            using var archive = relatedTask?.Claim?.Invoke(TaskClaims.Archive);
            SaveAidToFile(archiveKey);
        }
        var runner = new PageDownloadRunner(
            IsArchived, Archive,
            (milliseconds, token) => Task.Delay(milliseconds, token), message => Log(message));
        var subtitleSession = new SubtitleSelection.Session();

        var useAidArchive = AudioLanguageSelection.UseAidArchive(myOption);
        if (myOption.SaveArchivesToFile && !useAidArchive)
            Log(T("已选择配音版本，不读写默认配音的下载归档；常规混流模式按带语言后缀的输出文件检查是否已下载。", "A dubbing language is selected, so the download archive for the default audio is skipped; in regular mux mode, existing output files with the language suffix are checked instead."));
        try
        {
            await runner.RunAsync(plan.Pages, useAidArchive && ReadsMediaArchive(myOption), settings.DelayPerPage,
                async page =>
                {
                    relatedTask?.StartPart(new TaskPart(plan.Pages.IndexOf(page) + 1, plan.Pages.Count));
                    using var directory = relatedTask?.Claim?.Invoke(page.DownloadId);
                    return await ObservePageAsync(relatedTask, page, () => new PageDownload(page, myOption, vInfo, plan, settings,
                        fetchedAid, apiType, relatedTask, subtitleSession, fetchTracks).RunAsync());
                },
                vInfo.PagesInfo, archiveVariant: GetArchiveVariant(myOption), skipped: page =>
                {
                    relatedTask?.PageStarted?.Invoke(page);
                    relatedTask?.PageFinished?.Invoke(page, DownloadPageOutcome.AlreadyExists, null);
                });
        }
        finally
        {
            if (NeedsMuxer(myOption) && !myOption.SkipCover)
            {
                foreach (var page in plan.Pages.DistinctBy(page => page.DownloadId).Where(page => Directory.Exists(page.DownloadId)))
                {
                    using var directory = relatedTask?.Claim?.Invoke(page.DownloadId);
                    DeleteLeftoverCovers([page], myOption.RestrictedOutputRoot);
                }
            }
        }
    }

    internal static async Task<List<SkipSegment>> FindSkipSegmentsAsync(MyOption option, Page page, bool onlyPage)
    {
        if (string.IsNullOrEmpty(option.SponsorServer) || string.IsNullOrEmpty(page.aid)) return [];
        try
        {
            var byCid = await SponsorSegments.FetchAsync(option.SponsorServer, page.bvid, SponsorSegments.Split(option.SponsorCategories));
            return SponsorSegments.ForPage(byCid, page, onlyPage);
        }
        catch (Exception e) when (e is not OperationCanceledException || e is TaskCanceledException)
        {
            LogWarn(T($"空降助手查询失败，跳过片段处理：{ErrorText.Describe(e)}", $"SponsorBlock lookup failed; skipping segments: {ErrorText.Describe(e)}"));
            return [];
        }
    }

    internal static async Task<DownloadPageOutcome> ObservePageAsync(DownloadTask? task, Page page,
        Func<Task<DownloadPageOutcome>> download)
    {
        if (task is null) return await download();
        task.ReportProgress(0);
        task.PageStarted?.Invoke(page);
        var problems = CaptureProblems();
        try
        {
            var outcome = await download();
            task.PageFinished?.Invoke(page, outcome,
                outcome == DownloadPageOutcome.Failed && problems.Last is { } reason ? new InvalidOperationException(reason) : null);
            return outcome;
        }
        catch (Exception error)
        {
            task.PageFinished?.Invoke(page, DownloadPageOutcome.Failed, error);
            throw;
        }
    }

    internal static bool ReadsMediaArchive(MyOption option)
        => !(option.OnlyShowInfo || option.SubOnly || option.CoverOnly || option.DanmakuOnly);

    internal static string GetArchiveVariant(MyOption option)
    {
        if (!option.SkipMux) return option.AudioOnly ? ":audio" : option.VideoOnly ? ":video" : "";
        return option.AudioOnly == option.VideoOnly ? ":streams" : option.AudioOnly ? ":streams:audio" : ":streams:video";
    }

    internal static bool IsLastPageUsingDownloadDirectory(IEnumerable<Page> selectedPages, Page page)
        => !selectedPages.SkipWhile(other => other != page).Skip(1).Any(other => other.DownloadId == page.DownloadId);

    internal static void DeleteLeftoverCovers(IEnumerable<Page> pages, string? restrictedOutputRoot)
    {
        foreach (var id in pages.Select(page => page.DownloadId).Distinct())
        {
            try
            {
                if (!Directory.Exists(id)) continue;
                File.Delete(OutputPathPolicy.ResolveArtifact($"{id}/{id}.jpg", restrictedOutputRoot));
                DeleteEmptyDownloadDirectory(id);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                LogDebug(T("清理封面失败: {0}", "Failed to clean up cover: {0}"), ex.Message);
            }
        }
    }

    internal static string PartNotParsed
        => T("解析此分P失败(建议--debug查看详细信息)", "Failed to parse this part (use --debug for details)");

    internal static bool StopPreviewDownload(MyOption option, ParsedResult result)
    {
        if (!result.IsPreviewOnly || option.OnlyShowInfo || option.SubOnly || option.CoverOnly || option.DanmakuOnly)
            return false;
        LogError(T("当前接口仅返回试看片段，已停止下载；请检查登录状态和会员权限。", "This API only returned a preview clip, so the download was stopped; check your sign-in and premium status."));
        return true;
    }

    internal static bool ShouldPromptTrackSelection(MyOption option)
        => option.Interactive && !option.OnlyShowInfo && !option.CoverOnly && !option.DanmakuOnly;

    internal static string GetCoverExtension(string url)
        => Path.GetExtension(Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.AbsolutePath : url);

    internal static async Task<bool> SaveDanmakuAsync(string xmlPath, string assPath, BBDownTDanmakuFormat[] formats,
        Action<string> recordSavePath)
    {
        var keepXml = formats.Contains(BBDownTDanmakuFormat.Xml);
        var danmakus = DanmakuUtil.ParseXml(xmlPath);
        var saved = true;
        if (danmakus == null)
        {
            LogWarn(keepXml ? T("弹幕Xml解析失败, 已保留原始Xml", "Failed to parse danmaku XML; kept the original XML") : T("弹幕Xml解析失败, 未生成Ass", "Failed to parse danmaku XML; no ASS file generated"));
            saved = keepXml && !formats.Contains(BBDownTDanmakuFormat.Ass) && IsUsableArtifact(xmlPath);
        }
        else if (danmakus.Length == 0)
        {
            Log(T("当前视频没有弹幕, 删除Xml...", "This video has no danmaku; deleting the XML..."));
            File.Delete(xmlPath);
        }
        else if (formats.Contains(BBDownTDanmakuFormat.Ass))
        {
            Log(T("正在保存弹幕Ass文件...", "Saving danmaku ASS file..."));
            await DanmakuUtil.SaveAsAssAsync(danmakus, assPath);
            if (IsUsableArtifact(assPath)) recordSavePath(assPath);
        }

        if (!keepXml && File.Exists(xmlPath)) File.Delete(xmlPath);
        else if (keepXml && IsUsableArtifact(xmlPath)) recordSavePath(xmlPath);
        return saved;
    }

    internal static bool IsUsableArtifact(string path)
    {
        return File.Exists(path) && new FileInfo(path).Length > 0;
    }

    internal static void ApplyDashStreamSelection(MyOption myOption, ParsedResult parsedResult)
    {
        if (myOption.AudioOnly && myOption.VideoOnly)
        {
            parsedResult.BackgroundAudioTracks.Clear();
            parsedResult.RoleAudioList.Clear();
            return;
        }
        if (myOption.AudioOnly && !myOption.VideoOnly)
        {
            parsedResult.VideoTracks.Clear();
        }
        if (myOption.VideoOnly && !myOption.AudioOnly)
        {
            parsedResult.AudioTracks.Clear();
            parsedResult.BackgroundAudioTracks.Clear();
            parsedResult.RoleAudioList.Clear();
        }
    }

    internal static void RecordDownloadedStreams(DownloadTask? relatedTask, params string[] paths)
    {
        if (relatedTask is null)
        {
            return;
        }
        foreach (var path in paths.Where(path => !string.IsNullOrWhiteSpace(path) && IsUsableArtifact(path)))
        {
            relatedTask.AddSavePath(path);
        }
    }

    internal static bool ShouldUseMuxedOutputCache(MyOption myOption, string savePath,
        Func<string, bool>? isUsableArtifact = null)
    {
        return !myOption.OnlyShowInfo
            && !myOption.SkipMux
            && (isUsableArtifact ?? IsUsableArtifact)(savePath);
    }

    internal static bool CanUseProgressiveStream(MyOption myOption)
    {
        return !(myOption.AudioOnly && myOption.VideoOnly);
    }


    private static async Task DoWorkAsync(MyOption myOption)
    {
        try
        {
            await ExecuteWorkAsync(myOption);
        }
        catch (Exception e)
        {
            PrintFailure(e);
            Thread.Sleep(1);
            Environment.Exit(1);
        }
    }

    internal static string PrintFailure(Exception e, string? header = null)
    {
        var description = ErrorText.Describe(e);
        WriteOutput(() =>
        {
            Console.BackgroundColor = ConsoleColor.Red;
            Console.ForegroundColor = ConsoleColor.White;
            if (header is not null) Console.WriteLine(header);
            Console.Write($"{(Config.DEBUG_LOG ? RedactSensitiveText(e.ToString()) : description)}{Environment.NewLine}");
            if (ErrorText.SuggestsUpdate(e)) Console.Write(T("请尝试升级到最新版本后重试!", "Try updating to the latest version and try again!"));
            Console.ResetColor();
            Console.WriteLine();
        });
        return description;
    }

    internal static List<Video> SortTracks(List<Video> videoTracks, Dictionary<string, int> dfnPriority, Dictionary<string, byte> encodingPriority, bool videoAscending, bool encodingPriorityFirst)
    {
        //用户同时输入了自定义分辨率优先级和自定义编码优先级, 则根据输入顺序依次进行排序
        return dfnPriority.Any() && encodingPriority.Any() && encodingPriorityFirst
            ? videoTracks
                .OrderBy(v => encodingPriority.GetValueOrDefault(v.codecs, (byte)100))
                .ThenBy(v => dfnPriority.GetValueOrDefault(v.dfn, 100))
                .ThenByDescending(v => Convert.ToInt32(v.id))
                .ThenBy(v => videoAscending ? v.bandwith : -v.bandwith)
                .ToList()
            : videoTracks
                .OrderBy(v => dfnPriority.GetValueOrDefault(v.dfn, 100))
                .ThenBy(v => encodingPriority.GetValueOrDefault(v.codecs, (byte)100))
                .ThenByDescending(v => Convert.ToInt32(v.id))
                .ThenBy(v => videoAscending ? v.bandwith : -v.bandwith)
                .ToList();
    }

    internal static List<Audio> SortTracks(List<Audio> audioTracks, Dictionary<string, byte> encodingPriority, bool audioAscending)
    {
        return audioTracks
            .OrderBy(a => encodingPriority.GetValueOrDefault(a.shortCodecs, (byte)100))
            .ThenBy(a => audioAscending ? a.bandwith : -a.bandwith)
            .ToList();
    }

    internal static string FormatSavePath(string savePathFormat, string title, Video? videoTrack, Audio? audioTrack, Page p, int pagesCount, string apiType, long pubTime, string? restrictedRoot = null, bool logErrors = true)
    {
        var videoTitle = CleanNamePart(title);
        var pageTitle = CleanNamePart(p.title);
        var ownerName = p.ownerName == null ? "" : CleanNamePart(p.ownerName);
        var result = OutputNameLimit.Fit(cap => ExpandSavePath(savePathFormat,
                OutputNameLimit.Shorten(videoTitle, cap), OutputNameLimit.Shorten(pageTitle, cap),
                OutputNameLimit.Shorten(ownerName, cap), videoTrack, audioTrack, p, pagesCount, apiType, pubTime, logErrors),
            videoTitle, pageTitle, ownerName);
        return OutputPathPolicy.Resolve(result, restrictedRoot);
    }

    internal static string? FindLegacyOutput(MyOption myOption, string savePath, string savePathFormat, string title,
        Video? videoTrack, Audio? audioTrack, Page p, int pagesCount, string apiType, long pubTime, string? audioLanguage)
    {
        if (myOption.VideoOnly && !myOption.AudioOnly) return null;
        var paddedPage = savePathFormat == MultiPageDefaultSavePath ? "<pageNumberWithZero:2>"
            : savePathFormat.Contains("<pageNumberWithZero>", StringComparison.Ordinal) ? "<pageNumberWithZero>" : null;
        IEnumerable<string> formats = paddedPage is not null
            ? Enumerable.Range(1, Math.Max(3, pagesCount.ToString().Length)).Select(width =>
                savePathFormat.Replace(paddedPage, $"<pageNumberWithZero:{width}>", StringComparison.Ordinal))
            : [savePathFormat];
        var candidates = formats.Distinct().SelectMany(format => new Func<string>[]
        {
            () => OutputPathPolicy.Resolve(ExpandSavePath(format, LegacyNamePart(title), LegacyNamePart(p.title),
                p.ownerName == null ? "" : LegacyNamePart(p.ownerName), videoTrack, audioTrack, p, pagesCount, apiType, pubTime,
                logErrors: false), myOption.RestrictedOutputRoot),
            () => FormatSavePath(format, title, videoTrack, audioTrack, p, pagesCount, apiType, pubTime, myOption.RestrictedOutputRoot,
                logErrors: false)
        });
        var tried = new HashSet<string>(OutputPathPolicy.PathComparer);
        foreach (var candidate in candidates)
        {
            try
            {
                var legacy = candidate();
                if (!tried.Add(legacy)) continue;
                legacy = AudioLanguageSelection.OutputPath(legacy, audioLanguage, myOption.AudioOnly);
                legacy = OutputPathPolicy.ResolveArtifact(legacy, myOption.RestrictedOutputRoot);
                if (!string.Equals(Path.GetFullPath(legacy), Path.GetFullPath(savePath), OutputPathPolicy.PathComparison)
                    && ShouldUseMuxedOutputCache(myOption, legacy)
                    && !OutputOwnership.Default.IsOwnedByAnother(legacy, p))
                    return legacy;
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
            {
            }
        }
        return null;
    }

    private static string LegacyNamePart(string value) => GetValidFileName(value).Trim().TrimEnd('.').Trim();

    private static string CleanNamePart(string value) => EscapeReservedDeviceName(LegacyNamePart(value));

    private static string EscapeReservedDeviceName(string name)
    {
        var dot = name.IndexOf('.');
        var stem = (dot < 0 ? name : name[..dot]).TrimEnd(' ');
        return ReservedDeviceNameRegex().IsMatch(stem) ? stem + "_" + name[stem.Length..] : name;
    }

    private static string ExpandSavePath(string savePathFormat, string videoTitle, string pageTitle, string ownerName,
        Video? videoTrack, Audio? audioTrack, Page p, int pagesCount, string apiType, long pubTime, bool logErrors = true)
    {
        var result = savePathFormat.Replace('\\', '/');
        var rooted = Path.IsPathRooted(savePathFormat) || result.StartsWith('/');
        // File-template aliases use a stable episode key when international
        // metadata has no domestic IDs. The metadata itself remains unchanged.
        var nativeInternational = apiType == "INTL" && string.IsNullOrEmpty(p.aid);
        var regex = InfoRegex();
        foreach (Match m in regex.Matches(result).Cast<Match>())
        {
            var key = m.Groups[1].Value;

            int? pageNumberWidth = null;
            if (key.StartsWith(PagePaddingPrefix, StringComparison.Ordinal))
            {
                pageNumberWidth = PageNumberWidth(key) ?? throw new ArgumentException(InvalidPagePadding);
                key = "pageNumberWithZero";
            }

            //解析自定义日期格式
            var defaultDateFormat = "yyyy-MM-dd_HH-mm-ss";
            string[] prefixes = ["publishDate:", "videoDate:"];
            foreach (var prefix in prefixes)
            {
                if (key.StartsWith(prefix))
                {
                    defaultDateFormat = key[(key.IndexOf(':') + 1)..];
                    key = prefix.Replace(":", "");
                    break;
                }
            }

            var v = key switch
            {
                "videoTitle" => videoTitle,
                "pageNumber" => p.index.ToString(),
                "pageNumberWithZero" => p.index.ToString().PadLeft(pageNumberWidth ?? pagesCount.ToString().Length, '0'),
                "pageTitle" => pageTitle,
                "bvid" => nativeInternational ? p.DownloadId : p.bvid,
                "aid" => nativeInternational ? p.DownloadId : p.aid,
                "cid" => nativeInternational ? p.epid : p.cid,
                "epid" or "episodeId" => p.epid,
                "ownerName" => ownerName,
                "ownerMid" => p.ownerMid ?? "",
                "dfn" => videoTrack == null ? "" : videoTrack.dfn,
                "res" => videoTrack == null ? "" : videoTrack.res,
                "fps" => videoTrack == null ? "" : videoTrack.fps,
                "videoCodecs" => videoTrack == null ? "" : videoTrack.codecs,
                "videoBandwidth" => videoTrack == null ? "" : videoTrack.bandwith.ToString(),
                "audioCodecs" => audioTrack == null ? "" : audioTrack.codecs,
                "audioBandwidth" => audioTrack == null ? "" : audioTrack.bandwith.ToString(),
                "publishDate" => FormatTimeStamp(pubTime, defaultDateFormat, logErrors),
                "videoDate" => FormatTimeStamp(p.pubTime, defaultDateFormat, logErrors),
                "apiType" => apiType,
                _ => $"<{key}>"
            };
            result = result.Replace(m.Value, v);
        }
        if (!rooted)
        {
            var segments = result.Split('/');
            result = string.Join('/', segments[..^1].Where(segment => segment.Length > 0).Append(segments[^1]));
        }
        if (!result.EndsWith(".mp4")) { result += ".mp4"; }
        return result;
    }

    private const string PagePaddingPrefix = "pageNumberWithZero:";
    private static string InvalidPagePadding => T("分P序号补零宽度必须是 1 到 10 的整数", "Part number padding width must be an integer from 1 to 10");

    private static int? PageNumberWidth(string key)
        => int.TryParse(key[PagePaddingPrefix.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var width)
            && width is >= 1 and <= 10 ? width : null;

    internal static string? ValidateSavePathTemplates(MyOption option)
        => new[] { option.FilePattern ?? "", option.MultiFilePattern ?? "" }
            .SelectMany(pattern => InfoRegex().Matches(pattern.Replace('\\', '/')).Select(m => m.Groups[1].Value))
            .Any(key => key.StartsWith(PagePaddingPrefix, StringComparison.Ordinal) && PageNumberWidth(key) is null)
            ? InvalidPagePadding : null;

    [GeneratedRegex("<(pageNumberWithZero:[^>]*|[\\w:\\-.]+?)>")]
    private static partial Regex InfoRegex();

    [GeneratedRegex("^(CON|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³])$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ReservedDeviceNameRegex();
}
