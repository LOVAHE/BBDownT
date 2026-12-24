using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BBDownT.Core;
using BBDownT.Core.Entity;
using BBDownT.Core.Util;
using Spectre.Console;
using static BBDownT.Core.Entity.Entity;
using static BBDownT.Core.UiText;

namespace BBDownT;

internal static partial class TuiApp
{
    private const string Accent = "#fb7299";
    private const string Dim = "#8a8a8a";
    private static string Placeholder => T("粘贴链接或 BV 号", "Paste a link or BV ID");
    private const string Frame = "#5a5a5a";
    private static TextWriter terminal = Console.Out;

    internal static bool CanRun(string[] args) =>
        args.Length == 0 && !Console.IsInputRedirected && !Console.IsOutputRedirected;

    internal static async Task<int> RunAsync()
    {
        _ = AnsiConsole.Console.Profile;
        terminal = Console.Out;
        RouteConsole();
        Active = true;
        ClearScreen();
        while (true)
        {
            var input = ReadInput();
            if (input is null) break;
            input = input.Trim();
            if (input.Length == 0) continue;
            if (input.StartsWith('/'))
            {
                if (await RunCommandAsync(input)) break;
                continue;
            }
            await DownloadAsync(input);
        }
        Show(true);
        return 0;
    }

    private static async Task LoginAsync(Func<CancellationToken, Task<int>> login)
    {
        foreach (var line in Wrap(T("用 B 站 App 扫描下面的二维码登录，按 Esc 取消", "Scan the QR code below with the Bilibili app to sign in. Esc to cancel"), Math.Max(10, WindowWidth() - 3)))
            AnsiConsole.MarkupLine($"  [{Dim}]{Esc(line)}[/]");
        using var cancel = new CancellationTokenSource();
        var canceled = false;
        var watcher = Task.Run(async () =>
        {
            while (!cancel.IsCancellationRequested)
            {
                if (Console.KeyAvailable && Console.ReadKey(true).Key == ConsoleKey.Escape)
                {
                    canceled = true;
                    cancel.Cancel();
                    break;
                }
                try { await Task.Delay(50, cancel.Token); } catch (OperationCanceledException) { }
            }
        });
        int result;
        Logger.MuteInfo = true;
        try
        {
            result = await login(cancel.Token);
        }
        finally
        {
            Logger.MuteInfo = false;
            cancel.Cancel();
            await watcher;
        }
        ClearScreen();
        if (result == 0)
        {
            AnsiConsole.MarkupLine($"  [green]✓[/] {Esc(T("登录成功", "Signed in"))}");
            terminal.WriteLine();
        }
        else if (canceled)
        {
            AnsiConsole.MarkupLine($"  [{Dim}]{Esc(T("已取消登录", "Sign-in canceled"))}[/]");
            terminal.WriteLine();
        }
        else Fail(T("登录", "Sign in"), T("没有完成登录：二维码已过期或接口出错，请重试", "Sign-in didn't finish: the QR code expired or the API failed. Try again"));
    }

    private static void ClearScreen()
    {
        terminal.Write("\u001b[?2026h\u001b[2J\u001b[H\u001b[?2026l");
        terminal.WriteLine();
        PrintHeader();
    }

    private static void PrintHeader()
    {
        var web = File.Exists(Path.Combine(Program.APP_DIR, "BBDownT.data"));
        var tv = File.Exists(Path.Combine(Program.APP_DIR, "BBDownTTV.data"));
        var login = web && tv ? T("已登录 网页 · TV", "Signed in · web · TV") : web ? T("已登录", "Signed in") : tv ? T("已登录 TV", "Signed in · TV")
            : T("未登录，输入 /login 登录", "Not signed in · /login");
        var room = WindowWidth() - 1 - Width("  BBDownT  ");
        if (Width(login) > room) login = Fit(login, room);
        var folderRoom = room - Width(login) - 3;
        var folder = folderRoom >= 8 ? " · " + FitTail(HomePath(Directory.GetCurrentDirectory()), folderRoom) : "";
        AnsiConsole.MarkupLine($"  [bold]BBDownT[/]  [{Dim}]{Esc(login)}{Esc(folder)}[/]");
        terminal.WriteLine();
    }

    private static async Task<bool> RunCommandAsync(string command)
    {
        switch (command.ToLowerInvariant())
        {
            case "/quit" or "/exit" or "/q":
                return true;
            case "/settings" or "/setting" or "/config":
                if (RunSettings()) ClearScreen();
                return false;
            case "/nodes" or "/node":
                RunNodes();
                return false;
            case "/login":
                await LoginAsync(BBDownTLoginUtil.LoginWEB);
                return false;
            case "/logintv":
                await LoginAsync(BBDownTLoginUtil.LoginTV);
                return false;
            default:
                Fail(command, T("没有这个命令，输入 / 查看可用命令", "Unknown command. Type / to see the commands"));
                return false;
        }
    }

    internal static bool IsVideoInput(string input) =>
        new[] { "http", "bv", "av", "cheese/", "ep", "ss", "md" }.Any(prefix => input.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    private static async Task DownloadAsync(string url)
    {
        if (!IsVideoInput(url))
        {
            Fail(url, T("输入有误", "Invalid input"));
            return;
        }
        if (SpaceBatchDownload.IsSpaceUrl(url))
        {
            Fail(url, T("UP 主空间请用命令行下载：bbdownt <链接> --download-all", "Download uploader spaces from the command line: bbdownt <link> --download-all"));
            return;
        }
        var option = await Quietly(() => BuildOptionAsync(url));
        if (option is null)
        {
            Fail(url, T("无法读取配置文件，请先用命令行检查配置", "Couldn't read the config file. Check it from the command line first."));
            return;
        }

        PreparedVideoDownload prepared;
        try
        {
            prepared = await Spin(T("解析中", "Fetching info"), () => Quietly(() => Program.PrepareInteractiveAsync(option)));
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception e)
        {
            Fail(url, ErrorText.Describe(e));
            return;
        }

        var info = prepared.Info;
        if (info is SpaceVideoInfo)
        {
            Fail(info.Title, T("UP 主空间请用命令行下载：bbdownt <链接> --download-all", "Download uploader spaces from the command line: bbdownt <link> --download-all"));
            return;
        }

        var pages = info.PagesInfo;
        var isList = info.IsBangumi || pages.Select(p => p.aid).Distinct().Count() > 1;
        var unit = info.IsBangumi ? T("集", "episodes") : isList ? T("个视频", "videos") : "P";
        var chosenPages = pages;
        var pageChoices = new Dictionary<int, TrackChoice>();
        HashSet<int>? pickedIndexes = null;
        var pickerPosition = new int[2];
        var sponsorAction = string.IsNullOrWhiteSpace(option.SponsorAction)
            ? SponsorAction.Ask
            : SponsorSegments.ParseAction(option.SponsorAction) ?? SponsorAction.None;
        Dictionary<int, List<SkipSegment>> segments;
        bool sponsorAsk;
        var summary = "";
        long videoRate = 0;
        long audioRate = 0;
        var context = new ListContext(option, prepared.Aid, info);
        while (true)
        {
            if (pages.Count > 1)
            {
                var picked = await PickItems(info.Title, pages, isList, unit, context, pageChoices, pickedIndexes, pickerPosition);
                if (picked is null) return;
                chosenPages = picked;
                pickedIndexes = picked.Select(p => p.index).ToHashSet();
                foreach (var index in pageChoices.Keys.Where(i => !pickedIndexes.Contains(i)).ToList()) pageChoices.Remove(index);
            }

            var basis = chosenPages.FirstOrDefault(p => !pageChoices.ContainsKey(p.index));
            ParsedResult? tracks = null;
            var segmentLookup = sponsorAction == SponsorAction.None
                ? Task.FromResult(new Dictionary<int, List<SkipSegment>>())
                : FindSegmentsAsync(option, chosenPages, pages.Count == 1);
            try
            {
                if (basis is not null)
                    tracks = await Spin(T("读取画质", "Loading qualities"), () => Quietly(() => Parser.ExtractTracksAsync(prepared.Aid, basis.aid, basis.cid,
                        basis.epid, option.UseTvApi, option.UseIntlApi, option.UseAppApi, "", "", null, info.IntlSeasonId)));
                segments = await segmentLookup;
            }
            catch (OperationCanceledException)
            {
                if (pages.Count > 1) continue;
                return;
            }
            catch (Exception e)
            {
                Fail(info.Title, ErrorText.Describe(e));
                return;
            }
            sponsorAsk = segments.Count > 0 && sponsorAction == SponsorAction.Ask;
            if (basis is null || tracks is null) break;

            Action? showInfo = chosenPages.Count == 1
                ? InfoAction(context, basis, isList, pages.Count > 1, tracks, segments.GetValueOrDefault(basis.index) ?? [])
                : null;
            var duration = basis.dur;
            var year = basis.pubTime > 0 ? DateTimeOffset.FromUnixTimeSeconds(basis.pubTime).ToLocalTime().Year.ToString() : null;
            var rest = chosenPages.Where(p => !pageChoices.ContainsKey(p.index)).ToList();
            var seconds = rest.Count > 1 ? rest.Sum(p => p.dur) : duration;
            var minutes = seconds > 0 ? T($"{Math.Max(1, (int)Math.Round(seconds / 60.0))} 分钟", $"{Math.Max(1, (int)Math.Round(seconds / 60.0))} min") : null;
            if (rest.Count > 1 && minutes is not null) minutes = T($"共约 {minutes}", $"about {minutes} total");
            var meta = string.Join(" · ", new[] { basis.ownerName, year, minutes }.Where(s => !string.IsNullOrEmpty(s)));
            string? audioMeta = null;
            if (pageChoices.Count > 0)
            {
                var scope = isList ? T($"用于其余 {rest.Count} {unit}", $"For the other {rest.Count} {unit}") : T($"用于其余 {rest.Count} P", $"For the other {rest.Count} P");
                meta = $"{scope} · {meta}";
                audioMeta = $"{scope} · {T("选择音轨", "choose an audio track")}";
            }
            var choice = ChooseTracks(option, info.Title, meta, tracks, duration,
                sponsorAsk ? T("回车下一步", "Enter next") : T("回车下载", "Enter download"), sponsorAsk, showInfo, audioMeta: audioMeta);
            if (choice is null)
            {
                if (pages.Count > 1) continue;
                return;
            }
            if (choice.Dfn is not null)
            {
                option.DfnPriority = choice.Dfn;
                option.EncodingPriority = choice.Codecs;
            }
            if (choice.AudioCodec is not null)
            {
                option.PreferredAudioCodec = choice.AudioCodec;
                option.PreferredAudioBandwidth = choice.AudioBandwidth;
            }
            summary = choice.Summary;
            videoRate = choice.VideoRate;
            audioRate = choice.AudioRate;
            break;
        }
        if (pages.Count > 1)
        {
            option.SelectPage = string.Join(',', chosenPages.Select(p => p.index));
            option.SelectPageSpecified = true;
        }
        if (pageChoices.Count > 0)
        {
            option.PageTracks = pageChoices.ToDictionary(pair => pair.Key, pair => pair.Value.ToPageTrack());
            var count = isList ? $"{pageChoices.Count} {unit}" : $"{pageChoices.Count} P";
            var note = pageChoices.Count == chosenPages.Count
                ? T("各自单独设置画质", "each set individually")
                : T($"{count} 单独设置", $"{count} set individually");
            summary = summary.Length > 0 ? $"{summary} · {note}" : note;
        }
        var estimate = chosenPages.Sum(p => (double)p.dur
            * (pageChoices.TryGetValue(p.index, out var own) ? own.VideoRate + own.AudioRate : videoRate + audioRate) * 1024 / 8);

        if (sponsorAsk)
        {
            var found = segments.Values.SelectMany(list => list).ToList();
            var scope = chosenPages.Count > 1
                ? T($"（{segments.Count} 个{(isList ? "" : "分P")}里）", $" in {segments.Count} {(isList ? "videos" : "parts")}")
                : "";
            List<string[]> choices =
            [
                [T("写成章节，播放时可以跳过", "Add as chapters, skippable during playback")],
                [T("直接剪掉", "Cut them out")],
                [T("不处理", "Leave as is")]
            ];
            var choice = Select(info.Title, T($"空降助手{scope}找到 {SponsorSegments.Describe(found)}", $"SponsorBlock found {SponsorSegments.Describe(found)}{scope}"),
                choices, 0, T("回车下载", "Enter download"));
            if (choice < 0) return;
            sponsorAction = choice switch { 0 => SponsorAction.Chapter, 1 => SponsorAction.Cut, _ => SponsorAction.None };
        }
        option.SponsorAction = sponsorAction switch
        {
            SponsorAction.Chapter => "chapter",
            SponsorAction.Cut => "cut",
            _ => "none"
        };
        if (segments.Count > 0 && sponsorAction is SponsorAction.Chapter or SponsorAction.Cut)
            summary += sponsorAction == SponsorAction.Chapter ? T(" · 片段写成章节", " · segments as chapters") : T(" · 剪掉片段", " · segments cut");

        await RunDownloadAsync(option, prepared.Aid, info.Title, summary, chosenPages, isList, unit, estimate);
    }

    internal enum ItemStatus { Waiting, Running, Done, Exists, Failed }

    internal sealed class ItemState(Page page)
    {
        internal Page Page { get; } = page;
        internal ItemStatus Status { get; set; }
        internal long Size { get; set; }
        internal string? Error { get; set; }
    }

    private static async Task RunDownloadAsync(MyOption option, string aid, string title, string summary,
        List<Page> pages, bool isList, string unit, double estimate)
    {
        var task = new DownloadTask(aid, option.Url, DateTimeOffset.Now.ToUnixTimeSeconds());
        var states = pages.Select(page => new ItemState(page)).ToList();
        var gate = new object();
        var savedBefore = 0;
        double pageStartBytes = 0;
        task.PageStarted = page =>
        {
            lock (gate)
            {
                if (states.FirstOrDefault(s => s.Page.index == page.index) is not { } state) return;
                state.Status = ItemStatus.Running;
                savedBefore = task.CreateSnapshot().SavePaths.Count;
                pageStartBytes = task.TotalDownloadedBytes;
            }
        };
        task.PageFinished = (page, outcome, error) =>
        {
            lock (gate)
            {
                if (states.FirstOrDefault(s => s.Page.index == page.index) is not { } state) return;
                state.Status = outcome switch
                {
                    DownloadPageOutcome.Failed => ItemStatus.Failed,
                    DownloadPageOutcome.AlreadyExists => ItemStatus.Exists,
                    _ => ItemStatus.Done
                };
                state.Error = error is null ? null : ErrorText.Describe(error);
                state.Size = task.CreateSnapshot().SavePaths.Skip(savedBefore).Where(File.Exists).Sum(path => new FileInfo(path).Length);
            }
        };
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var log = new StringWriter();
        downloading = true;
        var work = Quietly(() => Program.ExecuteWorkAsync(option, task), log);
        Show(false);
        var drawn = 0;
        while (!work.IsCompleted)
        {
            List<string> lines;
            lock (gate)
            {
                var eta = Remaining(task.Progress, task.TotalDownloadedBytes - pageStartBytes, task.DownloadSpeed);
                lines = pages.Count == 1
                    ? ProgressLines(title, summary, task.Progress, task.DownloadSpeed, eta)
                    : BatchLines(title, summary, states, isList, unit, task.Progress, task.DownloadSpeed, eta,
                        estimate, task.TotalDownloadedBytes, clock.Elapsed);
            }
            drawn = Redraw(drawn, lines);
            await Task.WhenAny(work, Task.Delay(120));
        }
        Redraw(drawn, []);
        downloading = false;
        while (Console.KeyAvailable) Console.ReadKey(true);
        Show(true);

        Exception? failure = null;
        try
        {
            await work;
        }
        catch (Exception e)
        {
            failure = e;
        }

        var saved = task.CreateSnapshot().SavePaths;
        if (pages.Count == 1)
        {
            var itemTitle = isList ? ItemTitle(pages[0], isList) : title;
            if (states[0].Status == ItemStatus.Failed && states[0].Error is { } reason)
            {
                Fail(itemTitle, reason);
                return;
            }
            if (failure is not null)
            {
                Fail(itemTitle, ErrorText.Describe(failure));
                return;
            }
            var size = saved.Where(File.Exists).Sum(path => new FileInfo(path).Length);
            if (states[0].Status == ItemStatus.Exists || log.ToString().Contains("已存在, 跳过下载") || log.ToString().Contains("already exists, skipping download"))
            {
                var exists = T("已存在，没有重新下载", "already exists, skipped");
                if (Width(title) + Width(exists) + 8 <= WindowWidth() - 2)
                    AnsiConsole.MarkupLine($"  [{Dim}]○ {Esc(title)}    {exists}[/]");
                else
                {
                    AnsiConsole.MarkupLine($"  [{Dim}]○ {Esc(Fit(title, Math.Max(10, WindowWidth() - 5)))}[/]");
                    AnsiConsole.MarkupLine($"    [{Dim}]{exists}[/]");
                }
            }
            else
            {
                var space = WindowWidth() - 4;
                if (Width(title) + Width(summary) + Width(Size(size)) + 8 <= space)
                    AnsiConsole.MarkupLine($"  [green]✓[/] {Esc(title)}  [{Accent}]{Esc(summary)}[/]  [{Dim}]{Size(size)}[/]");
                else
                {
                    AnsiConsole.MarkupLine($"  [green]✓[/] {Esc(Fit(title, space - 2))}");
                    AnsiConsole.MarkupLine($"    [{Accent}]{Esc(Fit(summary, space - Width(Size(size)) - 4))}[/]  [{Dim}]{Size(size)}[/]");
                }
            }
            if ((saved.FirstOrDefault(p => Path.GetExtension(p) is ".mp4" or ".m4a") ?? saved.FirstOrDefault()) is { } path)
                AnsiConsole.MarkupLine($"    [{Dim}]{Esc(FitTail(DisplayPath(path), Math.Max(10, WindowWidth() - 5)))}[/]");
            terminal.WriteLine();
            return;
        }

        var finished = states.Count(s => s.Status is ItemStatus.Done or ItemStatus.Exists);
        var failed = states.Where(s => s.Status == ItemStatus.Failed).ToList();
        if (finished == 0 && failed.Count == 0 && failure is not null)
        {
            Fail(title, ErrorText.Describe(failure));
            return;
        }
        var total = states.Sum(s => s.Size);
        var count = isList ? T($"{finished} {(unit == "集" ? "集" : "个")}", $"{finished} {(finished == 1 ? unit[..^1] : unit)}") : $"{finished} P";
        var mark = finished > 0 ? "[green]✓[/]" : "[red]✗[/]";
        var detail = string.Join(" · ", new[] { summary, Size(total), FormatElapsed(clock.Elapsed) }
            .Where(x => x.Length > 0));
        var room = WindowWidth() - 4;
        if (Width(title) + Width(count) + Width(detail) + 8 <= room)
            AnsiConsole.MarkupLine($"  {mark} {Esc(title)}  [{Accent}]{count}[/]  [{Dim}]{Esc(detail)}[/]");
        else
        {
            AnsiConsole.MarkupLine($"  {mark} {Esc(Fit(title, room - Width(count) - 4))}  [{Accent}]{count}[/]");
            AnsiConsole.MarkupLine($"    [{Dim}]{Esc(Fit(detail, room - 2))}[/]");
        }
        foreach (var item in failed.Take(5))
        {
            AnsiConsole.MarkupLine($"  [red]✗[/] {Esc(Fit(ItemTitle(item.Page, isList), Math.Max(10, WindowWidth() - 5)))}");
            foreach (var line in Wrap(item.Error ?? T("下载失败", "Download failed"), Math.Max(10, WindowWidth() - 5)).Take(4))
                AnsiConsole.MarkupLine($"    [{Dim}]{Esc(line)}[/]");
        }
        if (failed.Count > 5) AnsiConsole.MarkupLine($"    [{Dim}]{T($"还有 {failed.Count - 5} 个失败", $"{failed.Count - 5} more failed")}[/]");
        var waiting = states.Count(s => s.Status == ItemStatus.Waiting);
        if (waiting > 0) AnsiConsole.MarkupLine($"  [{Dim}]○ {T($"剩余 {waiting} 个分P未处理", $"{waiting} remaining part(s) skipped")}[/]");
        var folder = saved.Select(Path.GetDirectoryName).FirstOrDefault(d => !string.IsNullOrEmpty(d));
        if (folder is not null) AnsiConsole.MarkupLine($"    [{Dim}]{Esc(FitTail(DisplayPath(folder) + "/", Math.Max(10, WindowWidth() - 5)))}[/]");
        terminal.WriteLine();
    }

    internal static List<string> BatchLines(string title, string summary, List<ItemState> states, bool isList,
        string unit, double progress, double speed, string? eta = null, double estimate = 0, double downloaded = 0,
        TimeSpan elapsed = default)
    {
        var lines = Heading(title, summary);
        lines.Add("");
        var running = states.FirstOrDefault(s => s.Status == ItemStatus.Running);
        void AddRunning(ItemState state)
        {
            lines.Add($"  [{Accent}]↓[/] {Esc(Fit(ItemLabel(state.Page, isList), TitleBudget(4)))}");
            lines.Add($"     {Bar(progress, BarWidth(12))}  {progress * 100,3:0}%");
            lines.Add($"     {SpeedText(progress, speed, eta)}");
        }

        if (!isList && states.Count <= 8)
        {
            foreach (var state in states)
            {
                var label = Esc(Fit(ItemLabel(state.Page, isList), TitleBudget(16)));
                switch (state.Status)
                {
                    case ItemStatus.Running:
                        AddRunning(state);
                        break;
                    case ItemStatus.Done:
                        lines.Add($"  [green]✓[/] [{Dim}]{label}  {Size(state.Size)}[/]");
                        break;
                    case ItemStatus.Exists:
                        lines.Add($"  [{Dim}]○ {label}  {T("已存在", "exists")}[/]");
                        break;
                    case ItemStatus.Failed:
                        lines.Add($"  [red]✗[/] {label}  [{Dim}]{Esc(Fit(state.Error ?? "", 30))}[/]");
                        break;
                    default:
                        lines.Add($"  [{Dim}]○ {label}[/]");
                        break;
                }
            }
        }
        else
        {
            var done = states.Where(s => s.Status is ItemStatus.Done or ItemStatus.Exists).ToList();
            if (done.Count > 0)
                lines.Add($"  [green]✓[/] [{Dim}]{T($"已完成 {done.Count} 个", $"{done.Count} done")}  {Size(done.Sum(s => s.Size))}[/]");
            var failed = states.Where(s => s.Status == ItemStatus.Failed).ToList();
            foreach (var state in failed.TakeLast(3))
                lines.Add($"  [red]✗[/] {Esc(Fit(ItemTitle(state.Page, isList), TitleBudget(30)))}  [{Dim}]{Esc(Fit(state.Error ?? "", 24))}[/]");
            if (failed.Count > 3) lines.Add($"    [{Dim}]{T($"另有 {failed.Count - 3} 个失败", $"{failed.Count - 3} more failed")}[/]");
            if (running is not null) AddRunning(running);
            var waiting = states.Count(s => s.Status == ItemStatus.Waiting);
            if (waiting > 0) lines.Add($"  [{Dim}]○ {T($"还有 {waiting} 个", $"{waiting} remaining")}[/]");
        }

        var finished = states.Count(s => s.Status is not (ItemStatus.Waiting or ItemStatus.Running));
        lines.Add("");
        var total = estimate > 0 ? T($" · 共约 {Size(estimate)}", $" · about {Size(estimate)} total") : "";
        var rate = elapsed.TotalSeconds > 5 ? downloaded / elapsed.TotalSeconds : 0;
        var left = estimate > downloaded && rate > 0 ? T($" · 预计还要 {Duration((estimate - downloaded) / rate)}", $" · about {Duration((estimate - downloaded) / rate)} left") : "";
        if (isList)
            lines.Add($"  {Bar(states.Count == 0 ? 0 : (double)finished / states.Count, Math.Min(30, BarWidth(14)))}  [{Dim}]{Esc(Fit($"{finished} / {states.Count}{left}", Math.Max(8, WindowWidth() - 36)))}[/]");
        else
            lines.Add(T($"  [{Dim}]第[/] {Math.Min(finished + 1, states.Count)} [{Dim}]/ {states.Count} 个{total}[/]",
                $"  [{Dim}]Part[/] {Math.Min(finished + 1, states.Count)} [{Dim}]of {states.Count}{total}[/]"));
        lines.Add($"  [{Dim}]{T("Ctrl+C 停止", "Ctrl+C to stop")}[/]");
        return lines;
    }

    private static List<string> ProgressLines(string title, string summary, double progress, double speed, string? eta)
    {
        var lines = Heading(title, summary);
        lines.AddRange(["", $"  {Bar(progress, BarWidth(9))}  {progress * 100,3:0}%", $"  {SpeedText(progress, speed, eta)}",
            "", $"  [{Dim}]{T("Ctrl+C 停止", "Ctrl+C to stop")}[/]"]);
        return lines;
    }

    private static List<string> Hints(string text, string indent = "  ")
    {
        var room = Math.Max(10, WindowWidth() - 2 - indent.Length);
        var lines = new List<string>();
        var current = "";
        foreach (var part in text.Split("  ", StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = current.Length == 0 ? part : current + "  " + part;
            if (Width(candidate) <= room || current.Length == 0) current = candidate;
            else
            {
                lines.Add($"{indent}[{Dim}]{Esc(current)}[/]");
                current = part;
            }
        }
        if (current.Length > 0) lines.Add($"{indent}[{Dim}]{Esc(current)}[/]");
        return lines;
    }

    private static string ScrollHint(bool more) => $"  [{Dim}]{(more ? T("↓ 还有更多", "↓ more") : T("↑ 已到底", "↑ end"))}[/]";

    private static int BarWidth(int reserved) => Math.Clamp(WindowWidth() - reserved, 10, 50);

    private static List<string> Heading(string title, string summary)
    {
        var room = WindowWidth() - 4;
        if (summary.Length == 0) return [$"  [bold]{Esc(Fit(title, room))}[/]"];
        if (Width(title) + Width(summary) + 2 <= room)
            return [$"  [bold]{Esc(title)}[/]  [{Accent}]{Esc(summary)}[/]"];
        return [$"  [bold]{Esc(Fit(title, room))}[/]", $"  [{Accent}]{Esc(Fit(summary, room))}[/]"];
    }

    private static string Bar(double progress, int width)
    {
        var full = (int)(Math.Clamp(progress, 0, 1) * width);
        return full >= width
            ? $"[{Accent}]{new string('━', width)}[/]"
            : $"[{Accent}]{new string('━', full)}╸[/][grey19]{new string('━', width - full - 1)}[/]";
    }

    private static string SpeedText(double progress, double speed, string? eta = null) =>
        progress >= 0.999 ? $"[{Dim}]{T("正在合并", "Muxing")}[/]"
        : speed > 0 ? $"[{Accent}]{Size(speed)}/s[/]" + (eta is null ? "" : $"  [{Dim}]{T($"还剩 {eta}", $"{eta} left")}[/]")
        : $"[{Dim}]{T("连接中", "Connecting")}[/]";

    private static string? Remaining(double progress, double downloaded, double speed)
    {
        if (progress < 0.03 || progress >= 0.999 || speed <= 0 || downloaded <= 0) return null;
        return Duration(downloaded * (1 - progress) / progress / speed);
    }

    private static string Duration(double seconds) =>
        seconds < 60 ? T($"{Math.Max(1, (int)Math.Ceiling(seconds))} 秒", $"{Math.Max(1, (int)Math.Ceiling(seconds))}s")
        : seconds < 3600 ? T($"{(int)Math.Ceiling(seconds / 60)} 分钟", $"{(int)Math.Ceiling(seconds / 60)} min")
        : T($"{seconds / 3600:0.#} 小时", $"{seconds / 3600:0.#} h");

    internal static string Size(double bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        var value = Math.Max(0, bytes);
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return unit == 0 || value >= 10 ? $"{Math.Round(value):0} {units[unit]}" : $"{value:0.0} {units[unit]}";
    }

    private static bool IsQuantity(string text) =>
        System.Text.RegularExpressions.Regex.IsMatch(text, @"^[\d.,]+ (B|KB|MB|GB|TB|kbps)$");

    private static string AudioName(Audio audio) => audio.shortCodecs switch
    {
        "M4A" or "MP4A" => "AAC",
        "EAC3" or "EC3" => T("杜比音效", "Dolby Audio"),
        "FLAC" or "FLA" => T("Hi-Res 无损", "Hi-Res lossless"),
        _ => audio.codecs
    };

    private static Dictionary<string, int> Priorities(string? text)
    {
        var result = new Dictionary<string, int>();
        foreach (var item in (text ?? "").Replace("，", ",").Split(',').Select(x => x.Trim().ToUpperInvariant()).Where(x => x.Length > 0))
            result.TryAdd(item, result.Count);
        return result;
    }

    private static string FitTail(string text, int columns)
    {
        if (Width(text) <= columns) return text;
        var elements = Elements(text).ToList();
        var used = 1;
        var start = elements.Count;
        while (start > 0 && used + Cells(elements[start - 1]) <= columns)
            used += Cells(elements[--start]);
        return "…" + string.Concat(elements.Skip(start));
    }

    private static (string Name, string Description)[] Commands =>
    [
        ("/settings", T("设置", "Settings")),
        ("/nodes", T("选择下载节点并测速", "Choose a download node and test speeds")),
        ("/login", T("登录网页账号", "Sign in with a web account")),
        ("/logintv", T("登录 TV 账号", "Sign in with a TV account")),
        ("/quit", T("退出", "Quit"))
    ];

    private static (string Key, string Description)[] Shortcuts =>
    [
        (T("回车", "Enter"), T("开始下载", "Start download")),
        ("/", T("打开命令", "Open commands")),
        ("Esc", T("清空输入，再按一次退出", "Clear input; press again to quit")),
        ("Ctrl+C", T("立即退出", "Quit now"))
    ];

    private static string? ReadInput(string? placeholder = null, string initial = "", string? hint = null,
        bool command = true)
    {
        placeholder ??= Placeholder;
        hint ??= T("/ 命令   ? 快捷键", "/ commands   ? shortcuts");
        var editor = new LineEditor(initial);
        var inner = Math.Clamp(WindowWidth() - 8, 20, 72);
        var drawn = 0;
        var up = 0;
        var selected = 0;
        var showShortcuts = false;
        List<(string Name, string Description)> Matches()
        {
            var text = editor.Text;
            return command && text.StartsWith('/') && !text.Contains(' ')
                ? Commands.Where(c => c.Name.StartsWith(text, StringComparison.OrdinalIgnoreCase)).ToList()
                : [];
        }
        bool MenuOpen() => command && editor.Text.StartsWith('/') && !editor.Text.Contains(' ');
        string Ghost()
        {
            if (!MenuOpen() || editor.Cursor != editor.Length) return "";
            var matches = Matches();
            if (matches.Count == 0) return "";
            var name = matches[Math.Clamp(selected, 0, matches.Count - 1)].Name;
            return name.Length > editor.Text.Length ? name[editor.Text.Length..] : "";
        }
        void Render()
        {
            string content;
            int caret;
            if (editor.IsEmpty)
            {
                content = $"[{Accent}]›[/] [{Dim}]{Esc(Fit(placeholder, inner - 3))}[/]";
                caret = 0;
                content += new string(' ', Math.Max(0, inner - 2 - Width(Fit(placeholder, inner - 3))));
            }
            else
            {
                var (visible, offset) = editor.View(inner - 3);
                var ghost = Ghost();
                if (Width(visible) + Width(ghost) > inner - 3) ghost = "";
                content = $"[{Accent}]›[/] {Esc(visible)}[{Dim}]{Esc(ghost)}[/]{new string(' ', Math.Max(0, inner - 2 - Width(visible) - Width(ghost)))}";
                caret = offset;
            }
            var column = 2 + 2 + 2 + caret + 1;
            var lines = new List<string>
            {
                $"  [{Frame}]╭{new string('─', inner + 2)}╮[/]",
                $"  [{Frame}]│[/] {content} [{Frame}]│[/]",
                $"  [{Frame}]╰{new string('─', inner + 2)}╯[/]"
            };
            if (MenuOpen())
            {
                var matches = Matches();
                selected = Math.Clamp(selected, 0, Math.Max(0, matches.Count - 1));
                var width = Commands.Max(c => c.Name.Length);
                if (matches.Count == 0) lines.Add($"    [{Dim}]{T("没有匹配的命令", "No matching commands")}[/]");
                for (var i = 0; i < matches.Count; i++)
                {
                    var name = Esc(matches[i].Name.PadRight(width));
                    var description = Esc(Fit(matches[i].Description, Math.Max(6, WindowWidth() - width - 9)));
                    lines.Add(i == selected
                        ? $"  [{Accent}]❯[/] [{Accent}]{name}[/]   {description}"
                        : $"    [{Dim}]{name}   {description}[/]");
                }
            }
            else if (showShortcuts)
            {
                var shortcuts = Shortcuts;
                var width = shortcuts.Max(s => Width(s.Key));
                foreach (var (key, description) in shortcuts)
                    lines.Add($"    {Esc(Pad(key, width))}   [{Dim}]{Esc(Fit(description, Math.Max(6, WindowWidth() - width - 9)))}[/]");
            }
            else
            {
                lines.AddRange(Hints(hint, "    "));
            }
            var before = drawn > 0 ? $"\u001b[{up}B\r" : "";
            var rendered = RenderMarkup(lines).Count(c => c == '\n');
            up = rendered - 1;
            drawn = Redraw(drawn, lines, before, $"\u001b[{up}A\u001b[{column}G");
            cursorUp = up;
        }
        string? Finish(string? result)
        {
            Redraw(drawn, [], $"\u001b[{up}B\r");
            return result;
        }
        Render();
        while (true)
        {
            var key = Console.ReadKey(true);
            var wasShowingShortcuts = showShortcuts;
            showShortcuts = false;
            var control = (key.Modifiers & ConsoleModifiers.Control) != 0;
            switch (key.Key)
            {
                case ConsoleKey.Enter when MenuOpen():
                    var matches = Matches();
                    return Finish(matches.Count > 0 ? matches[selected].Name : editor.Text);
                case ConsoleKey.Enter:
                    return Finish(editor.Text);
                case ConsoleKey.Tab when MenuOpen() && Matches().Count > 0:
                    editor.Replace(Matches()[selected].Name);
                    break;
                case ConsoleKey.UpArrow when MenuOpen():
                    selected = Math.Max(0, selected - 1);
                    break;
                case ConsoleKey.DownArrow when MenuOpen():
                    selected = Math.Min(Math.Max(0, Matches().Count - 1), selected + 1);
                    break;
                case ConsoleKey.LeftArrow:
                    editor.Left();
                    break;
                case ConsoleKey.RightArrow when Ghost().Length > 0:
                    editor.Replace(editor.Text + Ghost());
                    break;
                case ConsoleKey.RightArrow:
                    editor.Right();
                    break;
                case ConsoleKey.Home:
                case ConsoleKey.A when control:
                    editor.Home();
                    break;
                case ConsoleKey.End:
                case ConsoleKey.E when control:
                    editor.End();
                    break;
                case ConsoleKey.U when control:
                    editor.DeleteToStart();
                    selected = 0;
                    break;
                case ConsoleKey.K when control:
                    editor.DeleteToEnd();
                    selected = 0;
                    break;
                case ConsoleKey.Delete:
                    editor.Delete();
                    selected = 0;
                    break;
                case ConsoleKey.Escape when wasShowingShortcuts:
                    break;
                case ConsoleKey.Escape when editor.IsEmpty || !command:
                    return Finish(null);
                case ConsoleKey.Escape:
                    editor.Replace("");
                    break;
                case ConsoleKey.Backspace:
                    editor.Backspace();
                    selected = 0;
                    break;
                default:
                    if (command && key.KeyChar == '?' && editor.IsEmpty)
                    {
                        showShortcuts = !wasShowingShortcuts;
                        break;
                    }
                    if (key.KeyChar != '\0' && !char.IsControl(key.KeyChar))
                    {
                        editor.Insert(key.KeyChar);
                        selected = 0;
                    }
                    break;
            }
            Render();
        }
    }

    private static int Select(string title, string meta, IReadOnlyList<string[]> rows, int recommended, string enter,
        string? tagLabel = null, Action? info = null, int start = -1)
    {
        tagLabel ??= T("推荐", "Recommended");
        var widths = Enumerable.Range(0, rows[0].Length).Select(c => rows.Max(r => Width(r[c]))).ToArray();
        var numeric = Enumerable.Range(0, rows[0].Length).Select(c => rows.All(r => IsQuantity(r[c]))).ToArray();
        var cursor = Math.Clamp(start >= 0 ? start : recommended, 0, rows.Count - 1);
        var drawn = 0;
        Show(false);
        try
        {
            while (true)
            {
                var lines = new List<string> { $"  [bold]{Esc(Fit(title, WindowWidth() - 4))}[/]" };
                if (meta.Length > 0) lines.Add($"  [{Dim}]{Esc(Fit(meta, WindowWidth() - 4))}[/]");
                lines.Add("");
                for (var i = 0; i < rows.Count; i++)
                {
                    var room = WindowWidth() - 6;
                    string Join(string gap) => string.Join(gap, rows[i].Select((cell, c) => numeric[c] ? new string(' ', widths[c] - Width(cell)) + cell : Pad(cell, widths[c]))).TrimEnd();
                    var plain = Join("   ");
                    if (Width(plain) > room) plain = Join(" ");
                    var showTag = i == recommended && Width(plain) + 2 + Width(tagLabel) <= room;
                    var cells = Esc(Fit(plain, room));
                    var tag = showTag ? $"  [{Accent}]{Esc(tagLabel)}[/]" : "";
                    lines.Add(i == cursor ? $"  [{Accent}]❯[/]  [bold]{cells}[/]{tag}" : $"     [{Dim}]{cells}[/]{tag}");
                }
                lines.Add("");
                lines.AddRange(Hints(info is null
                    ? T($"↑↓ 选择  {enter}  Esc 取消", $"↑↓ select  {enter}  Esc cancel")
                    : T($"↑↓ 选择  {enter}  I 详细信息  Esc 取消", $"↑↓ select  {enter}  I details  Esc cancel")));
                drawn = Redraw(drawn, lines);
                var key = Console.ReadKey(true);
                switch (key.Key)
                {
                    case ConsoleKey.UpArrow or ConsoleKey.K:
                        cursor = (cursor + rows.Count - 1) % rows.Count;
                        break;
                    case ConsoleKey.DownArrow or ConsoleKey.J:
                        cursor = (cursor + 1) % rows.Count;
                        break;
                    case ConsoleKey.Enter:
                        return cursor;
                    case ConsoleKey.Escape or ConsoleKey.Q:
                        return -1;
                    case ConsoleKey.I when info is not null:
                        Redraw(drawn, []);
                        drawn = 0;
                        info();
                        break;
                }
            }
        }
        finally
        {
            Redraw(drawn, []);
            Show(true);
        }
    }

    private static async Task<Dictionary<int, List<SkipSegment>>> FindSegmentsAsync(MyOption option, List<Page> pages, bool onlyPage)
    {
        var result = new Dictionary<int, List<SkipSegment>>();
        if (string.IsNullOrEmpty(option.SponsorServer)) return result;
        var categories = SponsorSegments.Split(option.SponsorCategories);
        var groups = pages.Where(p => !string.IsNullOrEmpty(p.aid)).GroupBy(p => p.bvid).ToList();
        await Parallel.ForEachAsync(groups, new ParallelOptions { MaxDegreeOfParallelism = 6 }, async (group, token) =>
        {
            try
            {
                var byCid = await SponsorSegments.FetchAsync(option.SponsorServer, group.Key, categories, token);
                foreach (var page in group)
                {
                    var list = SponsorSegments.ForPage(byCid, page, onlyPage);
                    if (list.Count > 0) lock (result) result[page.index] = list;
                }
            }
            catch (Exception)
            {
            }
        });
        return result;
    }

    private sealed record Setting(string Group, string Label, string[] Aliases, string Kind,
        (string Value, string Label)[] Choices, string Empty = "", string Default = "", Func<string?, string?>? Validate = null);

    private static (string, string)[] Toggle(string on, string off) => [("true", on), ("false", off)];

    private static readonly string[][] ApiAliases = [["--use-tv-api", "-tv"], ["--use-app-api", "-app"], ["--use-intl-api", "-intl"]];

    private static Setting[] Settings =>
    [
        new(T("界面", "Interface"), T("语言", "Language"), ["--ui-lang"], "choice",
            [("auto", T("跟随系统", "Follow system")), ("zh", "中文"), ("en", "English")], Default: "auto", Validate: UiText.Validate),

        new(T("下载", "Download"), T("画质优先", "Preferred quality"), ["--dfn-priority", "-q"], "text", [], T("最高画质", "Highest")),
        new(T("下载", "Download"), T("编码优先", "Preferred codec"), ["--encoding-priority", "-e"], "text", [], T("自动", "Auto")),
        new(T("下载", "Download"), T("下载工具", "Downloader"), ["--use-aria2c", "-aria2"], "bool", Toggle("aria2c", T("内置下载器", "Built-in")), Default: "false"),
        new(T("下载", "Download"), T("多线程下载", "Multi-threading"), ["--multi-thread", "-mt"], "bool", Toggle(T("开启", "On"), T("关闭", "Off")), Default: "true"),
        new(T("下载", "Download"), T("保存位置", "Save to"), ["--work-dir"], "text", [], T("当前目录", "Current directory")),
        new(T("下载", "Download"), T("单 P 文件名", "Single-part file name"), ["--file-pattern", "-F"], "text", [], T("默认", "Default")),
        new(T("下载", "Download"), T("多 P 文件名", "Multi-part file name"), ["--multi-file-pattern", "-M"], "text", [], T("默认", "Default")),
        new(T("下载", "Download"), T("分 P 间隔秒数", "Delay between parts"), ["--delay-per-page"], "text", [], T("不间隔", "None"),
            Validate: v => int.TryParse(v, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) && n <= SpaceBatchDownload.MaxDelaySeconds
                ? null : T("请输入整数秒数，比如 3", "Enter a whole number of seconds, e.g. 3")),
        new(T("下载", "Download"), T("记录已下载", "Download archive"), ["--save-archives-to-file"], "bool", Toggle(T("开启", "On"), T("关闭", "Off")), Default: "false"),

        new(T("内容", "Content"), T("字幕", "Subtitles"), ["--skip-subtitle"], "bool", Toggle(T("跳过", "Skip"), T("下载", "Download")), Default: "false"),
        new(T("内容", "Content"), T("AI 字幕", "AI subtitles"), ["--ai-subtitle-policy"], "choice",
            [
                ("exclude", T("不下载 AI 字幕", "Skip AI subtitles")),
                ("include", T("人工和 AI 字幕都下载", "Human and AI")),
                ("prefer-human", T("人工优先，缺的语言用 AI 补", "Human first, AI fills gaps")),
                ("only", T("只下载 AI 字幕", "AI only"))
            ],
            Default: "exclude", Validate: SubtitleSelection.ValidatePolicy),
        new(T("内容", "Content"), T("字幕语言", "Subtitle languages"), ["--subtitle-language"], "text", [], T("全部", "All"), Validate: SubtitleSelection.ValidateLanguage),
        new(T("内容", "Content"), T("弹幕", "Danmaku"), ["--download-danmaku", "-dd"], "bool", Toggle(T("下载", "Download"), T("不下载", "Don't download")), Default: "false"),
        new(T("内容", "Content"), T("弹幕格式", "Danmaku formats"), ["--download-danmaku-formats", "-ddf"], "text", [], T("默认", "Default"),
            Validate: Program.ValidateDanmakuFormats),
        new(T("内容", "Content"), T("封面", "Cover"), ["--skip-cover"], "bool", Toggle(T("跳过", "Skip"), T("下载", "Download")), Default: "false"),
        new(T("内容", "Content"), T("合并音视频", "Mux audio and video"), ["--skip-mux"], "bool", Toggle(T("不合并", "Don't mux"), T("合并", "Mux")), Default: "false"),
        new(T("内容", "Content"), T("精简元数据", "Minimal metadata"), ["--simply-mux"], "bool", Toggle(T("开启", "On"), T("关闭", "Off")), Default: "false"),
        new(T("内容", "Content"), T("配音语言", "Dubbing language"), ["--audio-language"], "text", [], T("默认", "Default"), Validate: AudioLanguageSelection.ValidateCode),
        new(T("内容", "Content"), T("音轨语言标记", "Audio language tag"), ["--language"], "text", [], T("不设置", "Not set")),

        new(T("空降助手", "SponsorBlock"), T("片段处理", "Segment action"), ["--sponsor-action"], "choice",
            [
                ("ask", T("每次询问", "Ask each time")),
                ("chapter", T("写成章节", "Add as chapters")),
                ("cut", T("直接剪掉", "Cut out")),
                ("none", T("不处理", "Leave as is"))
            ], Default: "ask",
            Validate: SponsorSegments.ValidateAction),
        new(T("空降助手", "SponsorBlock"), T("服务器", "Server"), ["--sponsor-server"], "text", [], T("未设置", "Not set"), Validate: SponsorSegments.ValidateServer),
        new(T("空降助手", "SponsorBlock"), T("片段类型", "Segment types"), ["--sponsor-categories"], "categories", [], Validate: SponsorSegments.ValidateCategories),

        new(T("解析", "Parsing"), T("解析接口", "API"), [], "api", [("web", T("网页", "Web")), ("tv", "TV"), ("app", "APP"), ("intl", T("国际版", "International"))], T("网页", "Web")),

        new(T("网络", "Network"), T("强制 HTTP", "Force HTTP"), ["--force-http"], "choice", [("", T("自动", "Auto")), ("true", T("开启", "On")), ("false", T("关闭", "Off"))], T("自动", "Auto")),
        new(T("网络", "Network"), T("替换下载服务器", "Replace download host"), ["--force-replace-host"], "bool", Toggle(T("开启", "On"), T("关闭", "Off")), Default: "true"),
        new(T("网络", "Network"), T("指定下载服务器", "Download host"), ["--upos-host"], "node", [], T("不指定", "Not set"), Validate: DownloadNodes.Validate),
        new(T("网络", "Network"), T("允许 PCDN", "Allow PCDN"), ["--allow-pcdn"], "bool", Toggle(T("允许", "Allow"), T("不允许", "Don't allow")), Default: "false"),
        new(T("网络", "Network"), "User-Agent", ["--user-agent", "-ua"], "text", [], T("自动", "Auto")),

        new(T("工具", "Tools"), T("ffmpeg 路径", "ffmpeg path"), ["--ffmpeg-path"], "text", [], T("自动查找", "Auto-detect")),
        new(T("工具", "Tools"), T("用 MP4Box 合并", "Mux with MP4Box"), ["--use-mp4box"], "bool", Toggle(T("开启", "On"), T("关闭", "Off")), Default: "false"),
        new(T("工具", "Tools"), T("MP4Box 路径", "MP4Box path"), ["--mp4box-path"], "text", [], T("自动查找", "Auto-detect")),
        new(T("工具", "Tools"), T("aria2c 路径", "aria2c path"), ["--aria2c-path"], "text", [], T("自动查找", "Auto-detect")),
        new(T("工具", "Tools"), T("aria2c 参数", "aria2c arguments"), ["--aria2c-args"], "text", [], T("默认", "Default"))
    ];

    private static bool IsFlag(Setting setting) => setting.Choices.Any(c => c.Value == "true");

    private static string SettingValue(Setting setting, ConfigFileEditor editor)
    {
        switch (setting.Kind)
        {
            case "bool":
                var flag = editor.Get(setting.Aliases, flag: true)?.Trim().ToLowerInvariant();
                return flag is null ? setting.Default : flag is "false" or "0" ? "false" : "true";
            case "api":
                for (var i = 0; i < ApiAliases.Length; i++)
                {
                    var on = editor.Get(ApiAliases[i], flag: true)?.Trim().ToLowerInvariant();
                    if (on is not null and not "false") return setting.Choices[i + 1].Value;
                }
                return "web";
            case "choice":
                var chosen = editor.Get(setting.Aliases, IsFlag(setting))?.Trim().ToLowerInvariant();
                return string.IsNullOrEmpty(chosen) ? ChoiceDefault(setting, editor) : chosen;
            default:
                return editor.Get(setting.Aliases)?.Trim() ?? "";
        }
    }

    private static string ChoiceDefault(Setting setting, ConfigFileEditor editor) =>
        setting.Aliases.Contains("--ai-subtitle-policy")
        && editor.Get(["--skip-ai"], flag: true)?.Trim().ToLowerInvariant() is "false" or "0"
            ? "include"
            : setting.Default;

    private static string SettingText(Setting setting, ConfigFileEditor editor)
    {
        var value = SettingValue(setting, editor);
        return setting.Kind switch
        {
            "bool" or "api" or "choice" => setting.Choices.FirstOrDefault(c => c.Value.Equals(value, StringComparison.OrdinalIgnoreCase)).Label
                ?? (value.Length == 0 ? setting.Empty : value),
            "categories" => string.Join(T("、", ", "), SponsorSegments.Split(value).Select(SponsorSegments.Name)),
            "node" when DownloadNodes.Find(value) is { } node => $"{node.Id} · {node.ProviderName}",
            _ => value.Length == 0 ? setting.Empty : value
        };
    }

    private static void SaveSetting(Setting setting, ConfigFileEditor editor, string? value)
    {
        switch (setting.Kind)
        {
            case "bool":
                if (value == setting.Default) editor.Set(setting.Aliases, null, flag: true);
                else if (value == "true") editor.Set(setting.Aliases, "", flag: true);
                else editor.Set(setting.Aliases, "false", flag: true);
                break;
            case "choice":
                editor.Set(setting.Aliases, string.IsNullOrEmpty(value) || value == ChoiceDefault(setting, editor) ? null : value, IsFlag(setting));
                break;
            case "api":
                foreach (var aliases in ApiAliases) editor.Set(aliases, null, flag: true);
                var index = Array.FindIndex(setting.Choices, c => c.Value == value) - 1;
                if (index >= 0) editor.Set(ApiAliases[index], "", flag: true);
                break;
            default:
                editor.Set(setting.Aliases, string.IsNullOrEmpty(value) ? null : value);
                break;
        }
        editor.Save();
    }

    private static bool RunSettings()
    {
        var path = Path.Combine(Program.APP_DIR, "BBDownT.config");
        var cursor = 0;
        var drawn = 0;
        string? note = null;
        while (true)
        {
            var settings = Settings;
            var labelWidth = settings.Max(s => Width(s.Label));
            ConfigFileEditor editor;
            try
            {
                editor = ConfigFileEditor.Load(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Redraw(drawn, []);
                Show(true);
                Fail(T("设置", "Settings"), T($"无法读取配置文件：{ErrorText.Describe(e)}", $"Couldn't read the config file: {ErrorText.Describe(e)}"));
                return false;
            }
            var rows = new List<(string Line, int Index)>();
            string? group = null;
            for (var i = 0; i < settings.Length; i++)
            {
                if (settings[i].Group != group)
                {
                    group = settings[i].Group;
                    if (rows.Count > 0) rows.Add(("", -1));
                    rows.Add(($"  [bold]{Esc(group)}[/]", -1));
                }
                var value = Esc(Fit(SettingText(settings[i], editor), Math.Max(10, WindowWidth() - labelWidth - 10)));
                var label = Esc(Pad(settings[i].Label, labelWidth));
                rows.Add((i == cursor ? $"  [{Accent}]❯[/] {label}  [{Accent}]{value}[/]" : $"    {label}  [{Dim}]{value}[/]", i));
            }
            var hints = Hints(T("↑↓ 选择  回车修改  Esc 返回", "↑↓ select  Enter edit  Esc back"));
            var window = Math.Max(3, WindowHeight() - 1 - (4 + (note is null ? 0 : 1) + hints.Count));
            var at = rows.FindIndex(r => r.Index == cursor);
            var top = Math.Clamp(at - window / 2, 0, Math.Max(0, rows.Count - window));
            var lines = new List<string>
            {
                $"  [bold]{T("设置", "Settings")}[/]  [{Dim}]{Esc(FitTail(HomePath(path), Math.Max(10, WindowWidth() - 12)))}[/]",
                ""
            };
            lines.AddRange(rows.Skip(top).Take(window).Select(r => r.Line));
            if (rows.Count > window) lines.Add($"  {ScrollHint(top + window < rows.Count)}");
            lines.Add("");
            if (note is not null) lines.Add($"  {note}");
            lines.AddRange(hints);
            Show(false);
            drawn = Redraw(drawn, lines);
            var key = Console.ReadKey(true);
            switch (key.Key)
            {
                case ConsoleKey.UpArrow:
                    cursor = (cursor + settings.Length - 1) % settings.Length;
                    note = null;
                    break;
                case ConsoleKey.DownArrow:
                    cursor = (cursor + 1) % settings.Length;
                    note = null;
                    break;
                case ConsoleKey.PageUp:
                    cursor = Math.Max(0, cursor - window);
                    note = null;
                    break;
                case ConsoleKey.PageDown:
                    cursor = Math.Min(settings.Length - 1, cursor + window);
                    note = null;
                    break;
                case ConsoleKey.Escape:
                    Redraw(drawn, []);
                    Show(true);
                    return true;
                case ConsoleKey.Enter:
                    Redraw(drawn, []);
                    drawn = 0;
                    Show(true);
                    note = EditSetting(settings[cursor], editor);
                    break;
            }
        }
    }

    private static string? EditSetting(Setting setting, ConfigFileEditor editor)
    {
        string? value;
        switch (setting.Kind)
        {
            case "choice":
            case "bool":
            case "api":
            {
                var rows = setting.Choices.Select(c => new[] { c.Label }).ToList();
                var current = SettingValue(setting, editor);
                var index = Select(setting.Label, "", rows,
                    Array.FindIndex(setting.Choices, c => c.Value.Equals(current, StringComparison.OrdinalIgnoreCase)),
                    T("回车确定", "Enter confirm"), T("当前", "Current"));
                if (index < 0) return null;
                value = setting.Choices[index].Value;
                break;
            }
            case "categories":
            {
                var picked = PickCategories(SponsorSegments.Split(SettingValue(setting, editor)));
                if (picked is null) return null;
                value = string.Join(",", picked);
                break;
            }
            case "node":
            {
                if (PickNode(SettingValue(setting, editor)) is not { } picked) return null;
                value = picked;
                break;
            }
            default:
            {
                var input = ReadInput(T($"留空：{setting.Empty}", $"Leave empty: {setting.Empty}"), SettingValue(setting, editor),
                    T($"{setting.Label} · 回车保存  Esc 取消", $"{setting.Label} · Enter save  Esc cancel"), command: false);
                if (input is null) return null;
                value = input.Trim();
                break;
            }
        }
        var problem = !string.IsNullOrEmpty(value) ? setting.Validate?.Invoke(value) : null;
        if (problem is null && setting.Aliases.Contains("--audio-language") && !string.IsNullOrEmpty(value)
            && SettingValue(Settings.First(s => s.Kind == "api"), editor) != "web")
            problem = T("配音语言只能配合网页接口使用，请先把解析接口改成网页", "Dubbing language only works with the Web API. Switch the API to Web first");
        if (problem is null && setting.Kind == "api" && value != "web"
            && !string.IsNullOrEmpty(SettingValue(Settings.First(s => s.Aliases.Contains("--audio-language")), editor)))
            problem = T("已设置配音语言，只能使用网页接口；请先清空配音语言", "A dubbing language is set, which only works with the Web API. Clear it first");
        if (problem is not null)
            return $"[red]✗[/] [{Dim}]{Esc(Fit(problem, Math.Max(10, WindowWidth() - 6)))}[/]";
        try
        {
            SaveSetting(setting, editor, value);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return $"[red]✗[/] [{Dim}]{Esc(Fit(T($"无法保存配置文件：{ErrorText.Describe(e)}", $"Couldn't save the config file: {ErrorText.Describe(e)}"), Math.Max(10, WindowWidth() - 6)))}[/]";
        }
        if (setting.Aliases.Contains("--ui-lang"))
        {
            UiText.Apply(value);
            setting = Settings.First(s => s.Aliases.Contains("--ui-lang"));
        }
        var saved = Fit(T($"{setting.Label}：{SettingText(setting, editor)}", $"{setting.Label}: {SettingText(setting, editor)}"),
            Math.Max(10, WindowWidth() - 6 - Width(T("已保存", "Saved"))));
        return $"[{Accent}]{T("已保存", "Saved")}[/] [{Dim}]{Esc(saved)}[/]";
    }

    private static List<string>? PickCategories(ISet<string> current)
    {
        var all = SponsorSegments.KnownCategories.ToList();
        var picked = new HashSet<string>(current);
        var cursor = 0;
        var drawn = 0;
        Show(false);
        try
        {
            while (true)
            {
                var lines = new List<string> { $"  [bold]{T("片段类型", "Segment types")}[/]", $"  [{Dim}]{T("已选", "Selected")}[/] [{Accent}]{picked.Count}[/]", "" };
                for (var i = 0; i < all.Count; i++)
                {
                    var mark = picked.Contains(all[i]) ? $"[{Accent}]●[/]" : $"[{Dim}]○[/]";
                    var name = Esc(SponsorSegments.Name(all[i]));
                    lines.Add(i == cursor ? $"  [{Accent}]❯[/] {mark}  [bold]{name}[/]" : $"    {mark}  {name}");
                }
                lines.Add("");
                lines.AddRange(Hints(T("空格 勾选  A 全选/全不选  回车保存  Esc 取消", "Space toggle  A all/none  Enter save  Esc cancel")));
                drawn = Redraw(drawn, lines);
                var key = Console.ReadKey(true);
                switch (key.Key)
                {
                    case ConsoleKey.UpArrow:
                        cursor = Math.Max(0, cursor - 1);
                        break;
                    case ConsoleKey.DownArrow:
                        cursor = Math.Min(all.Count - 1, cursor + 1);
                        break;
                    case ConsoleKey.Spacebar:
                        if (!picked.Remove(all[cursor])) picked.Add(all[cursor]);
                        break;
                    case ConsoleKey.A:
                        if (picked.Count == all.Count) picked.Clear(); else picked.UnionWith(all);
                        break;
                    case ConsoleKey.Enter when picked.Count > 0:
                        return all.Where(picked.Contains).ToList();
                    case ConsoleKey.Escape:
                        return null;
                }
            }
        }
        finally
        {
            Redraw(drawn, []);
            Show(true);
        }
    }

    private static async Task<List<Page>?> PickItems(string title, List<Page> pages, bool isList, string unit,
        ListContext context, Dictionary<int, TrackChoice> choices, HashSet<int>? initial = null, int[]? position = null)
    {
        var cache = new Dictionary<int, ParsedResult>();
        var infoActions = new Dictionary<int, Action>();
        string? notice = null;
        var order = isList && !context.Info.IsBangumi && pages.Any(p => p.pubTime > 0)
            ? pages.OrderByDescending(p => p.pubTime).ToList()
            : pages.ToList();
        var picked = initial ?? new HashSet<int>(order.Select(p => p.index));
        var owner = pages.Select(p => p.ownerName).Distinct().Count() == 1 ? pages[0].ownerName : null;
        var numbered = isList && order.All(p => p.title.StartsWith($"{p.index} ", StringComparison.Ordinal));
        var labelWidth = numbered ? 0 : order.Max(p => Width(Label(p, isList)));
        var datesShown = isList && !context.Info.IsBangumi;
        var maxDigits = order.Max(p => p.index).ToString().Length;
        var searchMiss = false;
        position ??= new int[2];
        var cursor = Math.Clamp(position[0], 0, order.Count - 1);
        var top = Math.Clamp(position[1], 0, order.Count - 1);
        var jump = "";
        string? search = null;
        var drawn = 0;
        Show(false);
        try
        {
            while (true)
            {
                var footer = new List<string>();
                if (search is not null)
                    footer.Add($"  [{Accent}]{T("搜索", "Search")}[/] {Esc(FitTail(search, Math.Max(6, WindowWidth() - 30)))}[{Accent}]▏[/]  [{Dim}]"
                        + (searchMiss ? T("没有匹配", "No match") : T("回车或 Esc 结束", "Enter or Esc to finish")) + "[/]");
                else if (jump.Length > 0)
                {
                    var target = int.Parse(jump);
                    var name = isList ? T($"第 {target} {(unit == "集" ? "集" : "个")}", $"#{target}") : $"P{target}";
                    footer.Add((order.Any(p => p.index == target)
                        ? $"  [{Accent}]{T($"跳转到 {name}", $"Go to {name}")}[/]"
                        : $"  [red]{T($"没有{(isList ? "" : " ")}{name}", $"No {name}")}[/]")
                        + $"  [{Dim}]{T("退格 修改  Esc 取消", "Backspace edit  Esc cancel")}[/]");
                }
                else
                {
                    if (notice is not null) footer.Add($"  [red]{Esc(Fit(notice, WindowWidth() - 4))}[/]");
                    var clear = choices.ContainsKey(order[cursor].index) ? T("  退格 清除单独设置", "  Backspace clear") : "";
                    footer.AddRange(Hints(T($"空格 勾选  A 全选/全不选  E 单独设置画质{clear}  I 详细信息  数字 跳转  S 搜索  回车 下一步  Esc 取消",
                        $"Space toggle  A all/none  E set quality{clear}  I details  0-9 jump  S search  Enter next  Esc cancel")));
                }
                notice = null;
                var window = Math.Clamp(WindowHeight() - 6 - footer.Count, 3, 15);
                if (cursor < top) top = cursor;
                if (cursor >= top + window) top = cursor - window + 1;
                var chosen = order.Where(p => picked.Contains(p.index)).ToList();
                var minutes = (int)Math.Round(chosen.Sum(p => p.dur) / 60.0);
                var count = isList ? $"{pages.Count} {unit}" : $"{pages.Count} P";
                var meta = string.Join(" · ", new[] { owner, count }.Where(x => !string.IsNullOrEmpty(x)));
                var selectedText = $"{chosen.Count}{(isList ? "" : " P")}";
                var minutesText = minutes > 0 ? T($"约 {minutes} 分钟", $"about {minutes} min") : "";
                var metaPlain = $"{meta} · {T("已选", "selected")} {selectedText}" + (minutesText.Length > 0 ? $" · {minutesText}" : "");
                var lines = new List<string>
                {
                    $"  [bold]{Esc(Fit(title, WindowWidth() - 4))}[/]",
                    Width(metaPlain) <= WindowWidth() - 4
                        ? $"  [{Dim}]{Esc(meta)} · {T("已选", "selected")}[/] [{Accent}]{selectedText}[/]" + (minutesText.Length > 0 ? $" [{Dim}]· {minutesText}[/]" : "")
                        : $"  [{Dim}]{Esc(Fit(metaPlain, WindowWidth() - 4))}[/]",
                    ""
                };
                var reserved = labelWidth + 18 + (datesShown ? 12 : 0);
                if (datesShown && TitleBudget(reserved) < 12) { datesShown = false; reserved -= 12; }
                var choiceWidth = choices.Count == 0 ? 0 : choices.Values.Max(c => Width(c.Short)) + 2;
                var showChoices = TitleBudget(reserved + choiceWidth) >= 12;
                if (!showChoices) choiceWidth = 0;
                var budget = Math.Min(TitleBudget(reserved + choiceWidth), order.Max(p => Width(p.title)));
                for (var i = top; i < Math.Min(order.Count, top + window); i++)
                {
                    var page = order[i];
                    var on = picked.Contains(page.index);
                    var mark = on ? $"[{Accent}]●[/]" : $"[{Dim}]○[/]";
                    var label = numbered ? "" : Esc(Pad(Label(page, isList), labelWidth)) + "  ";
                    var name = Esc(Pad(Fit(page.title, budget), budget));
                    var extra = Esc(FormatDuration(page.dur).PadLeft(7))
                        + (datesShown && page.pubTime > 0 ? "  " + DateTimeOffset.FromUnixTimeSeconds(page.pubTime).ToLocalTime().ToString("yyyy-MM-dd") : "");
                    var own = showChoices && choices.TryGetValue(page.index, out var choice) ? $"  [{Accent}]{Esc(choice.Short)}[/]"
                        : choices.ContainsKey(page.index) ? $" [{Accent}]*[/]" : "";
                    lines.Add(i == cursor
                        ? $"  [{Accent}]❯[/] {mark}  [bold]{label}{name}[/]  [{Dim}]{extra}[/]{own}"
                        : on ? $"    {mark}  {label}{name}  [{Dim}]{extra}[/]{own}"
                        : $"    {mark}  [{Dim}]{label}{name}  {extra}[/]{own}");
                }
                if (order.Count > window)
                {
                    var end = Math.Min(order.Count, top + window);
                    var more = order.Count - end;
                    lines.Add($"       [{Dim}]{top + 1}–{end} / {order.Count}{(more > 0 ? T($"  ↓ 还有 {more} 个", $"  ↓ {more} more") : "")}[/]");
                }
                lines.Add("");
                lines.AddRange(footer);
                drawn = Redraw(drawn, lines);

                var key = Console.ReadKey(true);
                if (key.Key is ConsoleKey.UpArrow or ConsoleKey.DownArrow or ConsoleKey.PageUp or ConsoleKey.PageDown) jump = "";
                if (key.Key == ConsoleKey.UpArrow) { cursor = Math.Max(0, cursor - 1); continue; }
                if (key.Key == ConsoleKey.DownArrow) { cursor = Math.Min(order.Count - 1, cursor + 1); continue; }
                if (key.Key == ConsoleKey.PageUp) { cursor = Math.Max(0, cursor - window); continue; }
                if (key.Key == ConsoleKey.PageDown) { cursor = Math.Min(order.Count - 1, cursor + window); continue; }

                if (search is not null)
                {
                    if (key.Key is ConsoleKey.Enter or ConsoleKey.Escape) search = null;
                    else if (key.Key == ConsoleKey.Backspace) search = search.Length > 0 ? search[..^1] : search;
                    else if (key.KeyChar != '\0' && !char.IsControl(key.KeyChar)) search += key.KeyChar;
                    searchMiss = false;
                    if (search is { Length: > 0 })
                    {
                        var hit = order.FindIndex(p => p.title.Contains(search, StringComparison.OrdinalIgnoreCase));
                        if (hit >= 0) cursor = hit;
                        else searchMiss = true;
                    }
                    continue;
                }

                if (char.IsAsciiDigit(key.KeyChar))
                {
                    jump = jump.Length >= maxDigits ? key.KeyChar.ToString() : jump + key.KeyChar;
                    var target = int.Parse(jump);
                    var hit = order.FindIndex(p => p.index == target);
                    if (hit >= 0) cursor = hit;
                    continue;
                }
                if (jump.Length > 0 && key.Key is ConsoleKey.Escape or ConsoleKey.Backspace)
                {
                    jump = key.Key == ConsoleKey.Backspace ? jump[..^1] : "";
                    if (jump.Length > 0)
                    {
                        var target = int.Parse(jump);
                        var hit = order.FindIndex(p => p.index == target);
                        if (hit >= 0) cursor = hit;
                    }
                    continue;
                }
                jump = "";

                switch (key.Key)
                {
                    case ConsoleKey.Spacebar:
                        var index = order[cursor].index;
                        if (!picked.Remove(index)) picked.Add(index);
                        break;
                    case ConsoleKey.A:
                        if (picked.Count == order.Count) picked.Clear();
                        else picked.UnionWith(order.Select(p => p.index));
                        break;
                    case ConsoleKey.S:
                        search = "";
                        break;
                    case ConsoleKey.Backspace or ConsoleKey.Delete:
                        choices.Remove(order[cursor].index);
                        break;
                    case ConsoleKey.E or ConsoleKey.I:
                        var current = order[cursor];
                        Redraw(drawn, []);
                        drawn = 0;
                        if (!cache.TryGetValue(current.index, out var pageTracks))
                        {
                            try
                            {
                                pageTracks = await LoadTracksAsync(context, current);
                                cache[current.index] = pageTracks;
                            }
                            catch (OperationCanceledException)
                            {
                                Show(false);
                                break;
                            }
                            catch (Exception e)
                            {
                                notice = ErrorText.Describe(e);
                                Show(false);
                                break;
                            }
                        }
                        Show(false);
                        if (!infoActions.TryGetValue(current.index, out var showPage))
                            infoActions[current.index] = showPage = InfoAction(context, current, isList, true, pageTracks, null);
                        if (key.Key == ConsoleKey.I)
                        {
                            showPage();
                            break;
                        }
                        var pageMeta = string.Join(" · ", new[] { numbered ? current.title : ItemLabel(current, isList), FormatDuration(current.dur) }.Where(x => x.Length > 0));
                        var chosenTracks = ChooseTracks(context.Option, title, pageMeta, pageTracks, current.dur, T("回车确定", "Enter confirm"),
                            false, showPage, choices.GetValueOrDefault(current.index), $"{pageMeta} · {T("选择音轨", "choose an audio track")}");
                        Show(false);
                        if (chosenTracks is null) break;
                        choices[current.index] = chosenTracks;
                        picked.Add(current.index);
                        break;
                    case ConsoleKey.Enter when picked.Count > 0:
                        position[0] = cursor;
                        position[1] = top;
                        return pages.Where(p => picked.Contains(p.index)).ToList();
                    case ConsoleKey.Enter:
                        notice = T("至少选择一项", "Select at least one");
                        break;
                    case ConsoleKey.Escape:
                        return null;
                }
            }
        }
        finally
        {
            Redraw(drawn, []);
            Show(true);
        }
    }

    private static string Label(Page page, bool isList) => isList ? page.index.ToString() : $"P{page.index}";

    private static string ItemLabel(Page page, bool isList) =>
        isList && page.title.StartsWith($"{page.index} ", StringComparison.Ordinal) ? page.title : $"{Label(page, isList)}  {page.title}";

    private static string ItemTitle(Page page, bool isList) => isList ? page.title : ItemLabel(page, isList);

    private static int WindowWidth()
    {
        try { return Console.WindowWidth > 0 ? Console.WindowWidth : 100; }
        catch (IOException) { return 100; }
    }

    private static int WindowHeight()
    {
        try { return Console.WindowHeight > 0 ? Console.WindowHeight : 30; }
        catch (IOException) { return 30; }
    }

    private static int TitleBudget(int reserved) => Math.Max(10, WindowWidth() - reserved - 6);

    private static string Fit(string text, int columns)
    {
        if (Width(text) <= columns) return text;
        var result = new StringBuilder();
        var used = 0;
        foreach (var element in Elements(text))
        {
            var w = Cells(element);
            if (used + w > columns - 1) break;
            result.Append(element);
            used += w;
        }
        return result.Append('…').ToString();
    }

    private static string FormatElapsed(TimeSpan elapsed) =>
        elapsed.TotalMinutes >= 1
            ? T($"{(int)Math.Round(elapsed.TotalMinutes)} 分钟", $"{(int)Math.Round(elapsed.TotalMinutes)} min")
            : T($"{Math.Max(1, (int)elapsed.TotalSeconds)} 秒", $"{Math.Max(1, (int)elapsed.TotalSeconds)}s");

    private static string Esc(string text) => Markup.Escape(text);

    private static int frameRows;
    private static int cursorUp;
    private static volatile bool downloading;

    internal static bool Active { get; private set; }

    private static int Redraw(int previous, IReadOnlyList<string> lines, string before = "", string after = "")
    {
        var rendered = RenderMarkup(lines);
        var rows = rendered.Count(c => c == '\n');
        var frame = new StringBuilder("\u001b[?2026h").Append(before);
        if (previous > 0) frame.Append($"\u001b[{previous}A\r");
        frame.Append("\u001b[J").Append(rendered).Append(after).Append("\u001b[?2026l");
        lock (terminalGate)
        {
            terminal.Write(frame.ToString());
            terminal.Flush();
            frameRows = rows;
            cursorUp = 0;
        }
        return rows;
    }

    private static readonly object terminalGate = new();

    internal static void Interrupt()
    {
        lock (terminalGate)
        {
            var frame = new StringBuilder();
            if (cursorUp > 0) frame.Append($"\u001b[{cursorUp}B\r");
            if (frameRows > 0) frame.Append($"\u001b[{frameRows}A\r");
            frame.Append("\u001b[J");
            if (BBDownTLoginUtil.QrCodeShown) frame.Clear().Append("\u001b[2J\u001b[H");
            terminal.Write(frame.ToString());
            if (downloading)
                terminal.Write(RenderMarkup([.. Wrap(T("已停止下载并保存断点，下次下载会从断点开始", "Download stopped and saved. The next download resumes from where it stopped"),
                    Math.Max(10, WindowWidth() - 3)).Select(line => $"  [{Dim}]{Esc(line)}[/]"), ""]));
            terminal.Flush();
            frameRows = 0;
            cursorUp = 0;
        }
        Show(true);
    }

    private static string RenderMarkup(IReadOnlyList<string> lines)
    {
        if (lines.Count == 0) return "";
        var buffer = new StringWriter();
        var capabilities = AnsiConsole.Profile.Capabilities;
        var console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = AnsiSupport.Yes,
            ColorSystem = (ColorSystemSupport)capabilities.ColorSystem,
            Out = new AnsiConsoleOutput(buffer)
        });
        console.Profile.Width = AnsiConsole.Profile.Width;
        console.Profile.Capabilities.Unicode = capabilities.Unicode;
        foreach (var line in lines) console.MarkupLine(line);
        return buffer.ToString().Replace("\r\n", "\n").Replace("\n", "\r\n");
    }

    private static async Task<T> Spin<T>(string label, Func<Task<T>> work)
    {
        var frames = new[] { "·  ", "·· ", "···", " ··", "  ·", "   " };
        var running = work();
        var frame = 0;
        var drawn = 0;
        Show(false);
        while (!running.IsCompleted)
        {
            drawn = Redraw(drawn, [$"  [#8a8a8a]{label}[/] [{Accent}]{frames[frame++ % frames.Length]}[/]  [#8a8a8a]{UiText.T("Esc 取消", "Esc cancel")}[/]"]);
            await Task.WhenAny(running, Task.Delay(120));
            if (!running.IsCompleted && EscapePressed())
            {
                _ = running.ContinueWith(task => _ = task.Exception, TaskScheduler.Default);
                Redraw(drawn, []);
                Show(true);
                throw new OperationCanceledException();
            }
        }
        Redraw(drawn, []);
        Show(true);
        return await running;
    }

    private static readonly AsyncLocal<TextWriter?> QuietSink = new();

    private sealed class SinkRouter(TextWriter real) : TextWriter
    {
        private TextWriter Target => QuietSink.Value ?? real;
        public override Encoding Encoding => real.Encoding;
        public override void Write(char value) => Target.Write(value);
        public override void Write(string? value) => Target.Write(value);
        public override void Write(char[] buffer, int index, int count) => Target.Write(buffer, index, count);
        public override void WriteLine(string? value) => Target.WriteLine(value);
        public override void WriteLine() => Target.WriteLine();
        public override void Flush() => Target.Flush();
    }

    private static void RouteConsole()
    {
        Console.SetOut(new SinkRouter(terminal));
        Console.SetError(new SinkRouter(Console.Error));
    }

    private static async Task<T> Quietly<T>(Func<Task<T>> work, TextWriter? sink = null)
    {
        QuietSink.Value = TextWriter.Synchronized(sink ?? new StringWriter());
        return await work();
    }

    private static async Task Quietly(Func<Task> work, TextWriter? sink = null)
    {
        QuietSink.Value = TextWriter.Synchronized(sink ?? new StringWriter());
        await work();
    }

    private static bool EscapePressed()
    {
        try
        {
            var escape = false;
            while (Console.KeyAvailable) escape |= Console.ReadKey(true).Key == ConsoleKey.Escape;
            return escape;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static async Task<MyOption?> BuildOptionAsync(string url)
    {
        MyOption? captured = null;
        var code = await Program.InvokeCommandLineAsync([url], option =>
        {
            captured = option;
            return Task.CompletedTask;
        }, () => 0);
        return code == 0 ? captured : null;
    }

    private static void Fail(string title, string reason)
    {
        AnsiConsole.MarkupLine($"  [red]✗[/] {Markup.Escape(Fit(title, Math.Max(10, WindowWidth() - 5)))}");
        foreach (var line in Wrap(reason, Math.Max(10, WindowWidth() - 5)))
            AnsiConsole.MarkupLine($"    [#8a8a8a]{Markup.Escape(line)}[/]");
        terminal.WriteLine();
    }

    private static void Show(bool visible)
    {
        try
        {
            if (visible) AnsiConsole.Cursor.Show(); else AnsiConsole.Cursor.Hide();
        }
        catch (IOException)
        {
        }
    }

    private static string FormatDuration(int seconds)
    {
        if (seconds <= 0) return "";
        var time = TimeSpan.FromSeconds(seconds);
        return time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time:mm\\:ss}" : $"{time:m\\:ss}";
    }

    private static string DisplayPath(string path)
    {
        var full = Path.GetFullPath(path);
        var relative = Path.GetRelativePath(Directory.GetCurrentDirectory(), full);
        if (relative != "." && !relative.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(relative)) return relative;
        return HomePath(full);
    }

    private static string HomePath(string path)
    {
        var full = Path.GetFullPath(path);
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return home.Length > 0 && (full == home || full.StartsWith(home + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            ? "~" + full[home.Length..]
            : full;
    }

    private static int Width(string text) => Elements(text).Sum(Cells);

    private static IEnumerable<string> Elements(string text)
    {
        var enumerator = System.Globalization.StringInfo.GetTextElementEnumerator(text);
        while (enumerator.MoveNext()) yield return (string)enumerator.Current;
    }

    internal static int Cells(string element)
    {
        if (element.Length == 0) return 0;
        if (element.Contains('\uFE0F')) return 2;
        return Math.Max(new Spectre.Console.Rendering.Segment(element).CellCount(), Logger.ProgressLine.GetDisplayWidth(element.AsSpan()));
    }

    private static string Pad(string text, int width) => text + new string(' ', Math.Max(0, width - Width(text)));
}
