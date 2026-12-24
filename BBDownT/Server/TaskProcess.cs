using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BBDownT.Core;
using BBDownT.Core.Util;
using static BBDownT.Core.UiText;

namespace BBDownT.Server;

internal sealed class TaskProcess : ITaskRunner
{
    internal const string Argument = "--server-task";
    private const string ParseTag = "parse";

    private readonly bool debug;
    private readonly string[] command;
    private readonly string startDirectory = Environment.CurrentDirectory;
    private readonly TaskClaims claims;

    internal TaskProcess(bool debug, TaskClaims claims, string[]? command = null)
    {
        this.debug = debug;
        this.claims = claims;
        this.command = command ?? OwnCommand();
    }

    private static string[] OwnCommand()
    {
        var executable = Environment.ProcessPath!;
        return Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase)
            ? [executable, Environment.GetCommandLineArgs()[0], Argument]
            : [executable, Argument];
    }

    public Task<TaskResult> RunAsync(string taskId, ServeRequestOptions request, Action<TaskProgress> report,
        CancellationToken cancellationToken)
        => RunAsync(TaskEnvelope.Write(taskId, debug, request), report, cancellationToken);

    public Task<TaskResult> ParseAsync(ServeRequestOptions request, CancellationToken cancellationToken)
        => RunAsync(TaskEnvelope.Write(ParseTag, debug, request, parseOnly: true), _ => { }, cancellationToken);

    private async Task<TaskResult> RunAsync(string envelope, Action<TaskProgress> report, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var process = new Process { StartInfo = CreateStartInfo() };
        try
        {
            process.Start();
        }
        catch (Win32Exception e)
        {
            return new(false, ErrorText.Describe(e));
        }

        await using var input = process.StandardInput.BaseStream;
        using var output = process.StandardOutput;
        using var errors = process.StandardError;

        void Send(string line)
        {
            try
            {
                process.StandardInput.WriteLine(line);
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException)
            {
            }
        }

        Action<string> grant = name => Send(TaskMessage.Granted + name);
        var logs = RelayAsync(output);
        var events = ReadEventsAsync(errors, grant, report);
        Send(envelope);
        TaskResult? result;
        try
        {
            await WaitForExitAsync(process, cancellationToken);
            TaskProcessTree.KillRest(process.Id);
            await logs;
            result = await events;
        }
        finally
        {
            claims.ReleaseAll(grant);
        }
        cancellationToken.ThrowIfCancellationRequested();
        return result ?? new(false, T($"任务进程异常退出（代码 {process.ExitCode}）",
            $"Task process exited unexpectedly (code {process.ExitCode})"));
    }

    private ProcessStartInfo CreateStartInfo()
    {
        var encoding = new UTF8Encoding(false);
        var start = new ProcessStartInfo(command[0], command.Skip(1))
        {
            WorkingDirectory = startDirectory,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = encoding,
            StandardOutputEncoding = encoding,
            StandardErrorEncoding = encoding
        };
        if (!Console.IsOutputRedirected && Environment.GetEnvironmentVariable("NO_COLOR") is null)
            start.Environment["DOTNET_SYSTEM_CONSOLE_ALLOW_ANSI_COLOR_REDIRECTION"] = "1";
        return start;
    }

    private static async Task WaitForExitAsync(Process process, CancellationToken cancellationToken)
    {
        try
        {
            await process.WaitForExitAsync(cancellationToken);
            return;
        }
        catch (OperationCanceledException)
        {
        }

        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception e) when (e is Win32Exception or AggregateException)
        {
            process.StandardInput.Close();
        }
        await process.WaitForExitAsync(CancellationToken.None);
    }

    private static async Task RelayAsync(StreamReader output)
    {
        while (await output.ReadLineAsync() is { } line) Logger.Relay(line);
    }

    private async Task<TaskResult?> ReadEventsAsync(StreamReader output, Action<string> grant, Action<TaskProgress> report)
    {
        TaskResult? result = null;
        var progress = new TaskProgress(null, null, null, null, 0, 0, 0, []);
        while (await output.ReadLineAsync() is { } line)
        {
            switch (TaskMessage.Read(line))
            {
                case null:
                    Logger.Relay(line);
                    break;
                case { Claim: { } name }:
                    claims.Claim(name, grant);
                    break;
                case { Release: { } name }:
                    claims.Release(name, grant);
                    break;
                case { File: { } file }:
                    report(progress = progress with { Files = [.. progress.Files, file] });
                    break;
                case { Progress: { } next }:
                    report(progress = next with { Files = progress.Files });
                    break;
                case { Result: { } ended }:
                    result = ended;
                    break;
            }
        }
        return result;
    }
}
