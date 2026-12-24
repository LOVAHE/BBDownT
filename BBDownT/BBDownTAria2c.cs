using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using BBDownT.Server;
using static BBDownT.Core.UiText;

namespace BBDownT;

static partial class BBDownTAria2c
{
    public static string ARIA2C = "aria2c";
    internal const int UnexpectedResponse = 22;

    public static async Task<int> RunCommandCodeAsync(string command, IEnumerable<string> args, string? input = null)
    {
        using Process p = new();
        p.StartInfo.UseShellExecute = false;
        p.StartInfo.RedirectStandardOutput = false;
        p.StartInfo.FileName = command;
        foreach (var arg in args) p.StartInfo.ArgumentList.Add(arg);
        using var running = Start(p, input is not null);
        await WriteInputAsync(p, input);
        await p.WaitForExitAsync();
        return p.ExitCode;
    }

    private static IDisposable Start(Process process, bool hasInput)
    {
        process.StartInfo.RedirectStandardInput = hasInput;
        if (hasInput) process.StartInfo.StandardInputEncoding = new UTF8Encoding(false);
        return ChildProcesses.Start(process);
    }

    private static async Task WriteInputAsync(Process process, string? input)
    {
        if (input is null) return;
        await process.StandardInput.WriteAsync(input);
        process.StandardInput.Close();
    }

    public static async Task<int> DownloadFileByAria2cAsync(string url, string path, string extraArgs, long? size = null)
        => await RunCommandCodeAsync(ARIA2C, BuildDownloadArguments(url, path, extraArgs, size: size), BuildMetalink(url, path, size));

    internal static string? BuildMetalink(string url, string path, long? size) => size is null ? null
        : $"""<metalink xmlns="urn:ietf:params:xml:ns:metalink"><file name="{SecurityElement.Escape(Path.GetFileName(path))}"><size>{size}</size><url>{SecurityElement.Escape(url)}</url></file></metalink>""";

    internal sealed record CapturedResult(int ExitCode, string? Reason);

    internal static async Task<CapturedResult> DownloadFileByAria2cAsync(string url, string path, string extraArgs,
        Action<double, long, long> report, long? size = null)
    {
        using Process p = new();
        p.StartInfo.UseShellExecute = false;
        p.StartInfo.RedirectStandardOutput = true;
        p.StartInfo.RedirectStandardError = true;
        p.StartInfo.FileName = ARIA2C;
        foreach (var arg in BuildDownloadArguments(url, path, "--summary-interval=1 " + extraArgs, size: size)) p.StartInfo.ArgumentList.Add(arg);
        using var running = Start(p, size is not null);
        await WriteInputAsync(p, BuildMetalink(url, path, size));
        var errors = p.StandardError.ReadToEndAsync();
        string? reason = null;
        while (await p.StandardOutput.ReadLineAsync() is { } line)
        {
            if (ParseProgress(line) is { } progress) report(progress.Value, progress.Completed, progress.Total);
            else if (FailureReason(line) is { } found) reason = found;
        }
        reason ??= FailureReason(await errors);
        await p.WaitForExitAsync();
        return new CapturedResult(p.ExitCode, reason);
    }

    internal static string? FailureReason(string text)
    {
        var status = StatusPattern().Match(text);
        return status.Success ? T($"服务器返回 HTTP {status.Groups[1].Value}", $"Server returned HTTP {status.Groups[1].Value}") : null;
    }

    internal static (double Value, long Completed, long Total)? ParseProgress(string line)
    {
        var match = ProgressPattern().Match(line);
        if (!match.Success) return null;
        var completed = ParseSize(match.Groups[1].Value, match.Groups[2].Value);
        var total = ParseSize(match.Groups[3].Value, match.Groups[4].Value);
        var value = total > 0 ? (double)completed / total : int.Parse(match.Groups[5].Value) / 100.0;
        return (Math.Clamp(value, 0, 1), completed, total);
    }

    private static long ParseSize(string number, string unit)
    {
        var value = double.Parse(number, CultureInfo.InvariantCulture);
        var scale = unit switch
        {
            "KiB" => 1024d,
            "MiB" => 1024d * 1024,
            "GiB" => 1024d * 1024 * 1024,
            "TiB" => 1024d * 1024 * 1024 * 1024,
            _ => 1d
        };
        return (long)(value * scale);
    }

    [GeneratedRegex(@"\[#\w+\s+([\d.]+)(B|KiB|MiB|GiB|TiB)/([\d.]+)(B|KiB|MiB|GiB|TiB)\((\d+)%\)")]
    private static partial Regex ProgressPattern();

    [GeneratedRegex(@"status=(\d{3})")]
    private static partial Regex StatusPattern();

    internal static List<string> BuildDownloadArguments(string url, string path, string extraArgs,
        bool? international = null, long? size = null)
    {
        var intl = international ?? BBDownT.Core.Config.COOKIE_IS_INTL;
        List<string> args = ["--auto-file-renaming=false", "--download-result=hide", "--allow-overwrite=true",
            "--console-log-level=warn", "--follow-metalink=false", "--follow-torrent=false",
            $"--stop-with-process={Environment.ProcessId}", "-x16", "-s16", "-j16", "-k5M"];
        var referer = MediaRequestPolicy.GetReferer(url, intl);
        if (referer is not null) args.Add($"--header=Referer: {referer}");
        args.Add("--header=User-Agent: Mozilla/5.0");
        args.AddRange(SplitArguments(extraArgs ?? ""));
        var directory = Path.GetDirectoryName(path) ?? "";
        args.AddRange(size is null ? [url, "-d", directory, "-o", Path.GetFileName(path)] : ["-M", "-", "-d", directory]);
        return args;
    }

    internal static List<string> SplitArguments(string arguments)
    {
        var results = new List<string>();
        for (var i = 0; i < arguments.Length; i++)
        {
            while (i < arguments.Length && arguments[i] is ' ' or '\t') i++;
            if (i == arguments.Length) break;
            results.Add(ReadArgument(arguments, ref i));
        }
        return results;
    }

    private static string ReadArgument(string arguments, ref int i)
    {
        var current = new StringBuilder();
        var inQuotes = false;
        while (i < arguments.Length)
        {
            var backslashes = 0;
            while (i < arguments.Length && arguments[i] == '\\')
            {
                i++;
                backslashes++;
            }
            if (backslashes > 0)
            {
                if (i >= arguments.Length || arguments[i] != '"')
                {
                    current.Append('\\', backslashes);
                }
                else
                {
                    current.Append('\\', backslashes / 2);
                    if (backslashes % 2 != 0)
                    {
                        current.Append('"');
                        i++;
                    }
                }
                continue;
            }

            var c = arguments[i];
            if (c == '"')
            {
                if (inQuotes && i < arguments.Length - 1 && arguments[i + 1] == '"')
                {
                    current.Append('"');
                    i++;
                }
                else
                {
                    inQuotes = !inQuotes;
                }
                i++;
                continue;
            }
            if (c is ' ' or '\t' && !inQuotes) break;
            current.Append(c);
            i++;
        }
        return current.ToString();
    }
}
