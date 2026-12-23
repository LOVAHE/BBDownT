using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BBDownT.Core.Util;
using Spectre.Console;
using static BBDownT.Core.UiText;

namespace BBDownT;

internal static partial class TuiApp
{
    private const string AutomaticNode = "";
    private const string ManualNode = "manual";

    private static readonly ConcurrentDictionary<string, NodeSpeed> nodeSpeeds = new();

    internal sealed record NodeRow(string Key, string Name, string Detail, string Speed = "", string State = "");

    private static void RunNodes()
    {
        try
        {
            var editor = ConfigFileEditor.Load(Path.Combine(Program.APP_DIR, "BBDownT.config"));
            if (EditSetting(Settings.First(s => s.Kind == "node"), editor) is not { } note) return;
            AnsiConsole.MarkupLine($"  {note}");
            terminal.WriteLine();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Fail(T("下载节点", "Download node"), T($"无法读取配置文件：{ErrorText.Describe(e)}", $"Couldn't read the config file: {ErrorText.Describe(e)}"));
        }
    }

    internal static List<NodeRow> NodeRows(string current, IReadOnlyDictionary<string, NodeSpeed> speeds, string? testing, bool sorted)
    {
        IEnumerable<DownloadNode> nodes = DownloadNodes.All;
        if (sorted) nodes = NodeSpeedTest.Rank(nodes, node => speeds.GetValueOrDefault(node.Id));
        var custom = current.Length > 0 && DownloadNodes.Find(current) is null;
        return
        [
            new(AutomaticNode, T("默认", "Default"), ""),
            .. nodes.Select(node => node.Id == testing
                ? new NodeRow(node.Id, node.Id, node.ProviderName, State: T("测速中", "testing"))
                : speeds.TryGetValue(node.Id, out var speed)
                    ? new NodeRow(node.Id, node.Id, node.ProviderName, NodeSpeedTest.DescribeSpeed(speed), NodeSpeedTest.DescribeState(speed))
                    : new NodeRow(node.Id, node.Id, node.ProviderName)),
            new(ManualNode, T("手动填写", "Enter manually"), custom ? current : "")
        ];
    }

    private static string? PickNode(string current)
    {
        var chosen = current.Length == 0 ? AutomaticNode : DownloadNodes.Find(current)?.Id ?? ManualNode;
        var cursor = chosen;
        var drawn = 0;
        string? testing = null;
        string? problem = null;
        CancellationTokenSource? cancel = null;
        var running = Task.CompletedTask;

        async Task TestAsync(CancellationToken token)
        {
            try
            {
                await Task.Run(() => Quietly(() => NodeSpeedTest.RunAsync(DownloadNodes.All, node => testing = node.Id,
                    (node, speed) => nodeSpeeds[node.Id] = speed, token)), CancellationToken.None);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception e)
            {
                problem = ErrorText.Describe(e);
            }
            finally
            {
                testing = null;
            }
        }

        Show(false);
        try
        {
            while (true)
            {
                var busy = !running.IsCompleted;
                var rows = NodeRows(current, nodeSpeeds, testing, !busy && !nodeSpeeds.IsEmpty);
                var at = Math.Max(0, rows.FindIndex(row => row.Key == cursor));
                drawn = Redraw(drawn, NodeLines(rows, at, chosen, busy, problem));
                if (busy && !Console.KeyAvailable)
                {
                    Thread.Sleep(80);
                    continue;
                }
                var key = Console.ReadKey(true);
                switch (key.Key)
                {
                    case ConsoleKey.UpArrow or ConsoleKey.K:
                        cursor = rows[(at + rows.Count - 1) % rows.Count].Key;
                        break;
                    case ConsoleKey.DownArrow or ConsoleKey.J:
                        cursor = rows[(at + 1) % rows.Count].Key;
                        break;
                    case ConsoleKey.T when !busy:
                        problem = null;
                        nodeSpeeds.Clear();
                        cancel?.Dispose();
                        cancel = new CancellationTokenSource();
                        running = TestAsync(cancel.Token);
                        break;
                    case ConsoleKey.Escape when busy:
                        cancel!.Cancel();
                        break;
                    case ConsoleKey.Escape or ConsoleKey.Q:
                        return null;
                    case ConsoleKey.Enter when cursor == ManualNode:
                        cancel?.Cancel();
                        Redraw(drawn, []);
                        drawn = 0;
                        Show(true);
                        var input = ReadInput(T("比如 upos-sz-mirror08c.bilivideo.com，留空：默认", "e.g. upos-sz-mirror08c.bilivideo.com. Leave empty: Default"),
                            chosen == ManualNode ? current : "", T("下载节点 · 回车保存  Esc 返回", "Download node · Enter save  Esc back"), command: false);
                        if (input is not null) return input.Trim();
                        Show(false);
                        break;
                    case ConsoleKey.Enter:
                        return DownloadNodes.Find(cursor)?.Host ?? "";
                }
            }
        }
        finally
        {
            cancel?.Cancel();
            running.GetAwaiter().GetResult();
            cancel?.Dispose();
            Redraw(drawn, []);
            Show(true);
        }
    }

    private static List<string> NodeLines(List<NodeRow> rows, int cursor, string chosen, bool busy, string? problem)
    {
        var room = WindowWidth() - 6;
        var hints = Hints(busy
            ? T("↑↓ 选择  回车确定  Esc 停止测速", "↑↓ select  Enter confirm  Esc stop testing")
            : T("↑↓ 选择  回车确定  T 测速  Esc 返回", "↑↓ select  Enter confirm  T test speed  Esc back"));
        var status = busy ? T($"正在测速，已测 {nodeSpeeds.Count} / {DownloadNodes.All.Count}", $"Testing, {nodeSpeeds.Count} of {DownloadNodes.All.Count} done")
            : nodeSpeeds.Values.Any(speed => speed.Unstable) ? NodeSpeedTest.UnstableHint : NodeSpeedTest.Invitation;
        var lines = new List<string>
        {
            $"  [bold]{T("下载节点", "Download node")}[/]",
            problem is null ? $"  [{Dim}]{Esc(Fit(status, room))}[/]" : $"  [red]✗[/] [{Dim}]{Esc(Fit(problem, room - 2))}[/]",
            ""
        };
        var texts = NodeTexts(rows, room);
        var current = T("当前", "Current");
        var window = Math.Max(3, WindowHeight() - 2 - lines.Count - hints.Count);
        var scrolls = rows.Count > window && window > 3;
        if (scrolls) window--;
        var top = Math.Clamp(cursor - window / 2, 0, Math.Max(0, rows.Count - window));
        for (var i = top; i < Math.Min(rows.Count, top + window); i++)
        {
            var tagged = rows[i].Key == chosen && Width(texts[i]) + 2 + Width(current) <= room;
            var cells = Esc(Fit(texts[i], room));
            var tag = tagged ? $"  [{Accent}]{Esc(current)}[/]" : "";
            lines.Add(i == cursor ? $"  [{Accent}]❯[/]  [bold]{cells}[/]{tag}" : $"     [{Dim}]{cells}[/]{tag}");
        }
        if (scrolls) lines.Add($"   {ScrollHint(top + window < rows.Count)}");
        lines.Add("");
        lines.AddRange(hints);
        return lines;
    }

    internal static List<string> NodeTexts(List<NodeRow> rows, int room)
    {
        var nodes = rows.Where(row => row.Key is not (AutomaticNode or ManualNode)).ToList();
        var names = nodes.Max(row => Width(row.Name));
        var details = nodes.Max(row => Width(row.Detail));
        var speeds = nodes.Max(row => Width(row.Speed));
        var states = nodes.Max(row => Width(row.State));
        var showDetails = names + 3 + details + (speeds > 0 ? 3 + speeds : 0) + (states > 0 ? 2 + states : 0) <= room;
        return rows.Select(row =>
        {
            var text = Pad(row.Name, names);
            if (row.Key is AutomaticNode or ManualNode) return $"{text}   {row.Detail}".TrimEnd();
            if (showDetails) text += $"   {Pad(row.Detail, details)}";
            if (speeds > 0) text += "   " + new string(' ', speeds - Width(row.Speed)) + row.Speed;
            return $"{text}  {row.State}".TrimEnd();
        }).ToList();
    }
}
