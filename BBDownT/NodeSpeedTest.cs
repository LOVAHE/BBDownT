using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using BBDownT.Core;
using BBDownT.Core.Util;
using static BBDownT.Core.UiText;

namespace BBDownT;

internal sealed record NodeSpeed(double BytesPerSecond, string? Problem = null, bool Unstable = false);

internal sealed record NodeSample(IReadOnlyList<string> Urls, long Size);

internal static class NodeSpeedTest
{
    private const int MegabytesPerNode = 32;
    internal const long BytesPerNode = MegabytesPerNode * 1024L * 1024;
    private static readonly TimeSpan TimePerNode = TimeSpan.FromSeconds(5);
    private static readonly (string Aid, string Cid)[] Samples = [("626497566", "220355130"), ("706", "3724723")];

    internal static async Task RunAsync(IReadOnlyList<DownloadNode> nodes, Action<DownloadNode> started,
        Action<DownloadNode, NodeSpeed> finished, CancellationToken cancellationToken, HttpClient? client = null,
        Func<string, Task<string>>? fetch = null)
    {
        var sample = await FetchSampleAsync(fetch, cancellationToken);
        foreach (var node in nodes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            started(node);
            var url = DownloadNodes.Route(sample.Urls[0], sample.Urls, node.Host);
            finished(node, url is null
                ? new NodeSpeed(0, T("无法使用", "Unavailable"))
                : await MeasureAsync(url.Replace("https:", "http:"), sample.Size, client ?? HTTPUtil.AppHttpClient, TimePerNode, cancellationToken));
        }
    }

    internal static async Task<NodeSample> FetchSampleAsync(Func<string, Task<string>>? fetch, CancellationToken cancellationToken)
    {
        Exception? failure = null;
        foreach (var (aid, cid) in Samples)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var json = await Parser.GetPlayJsonAsync("", "", aid, cid, "", tvApi: true, intl: false, appApi: false,
                    qn: "80", fetchWeb: fetch, tvProjection: true);
                if (ReadSample(json) is { } sample) return sample;
            }
            catch (Exception error) when (error is HttpRequestException or IOException or JsonException or OperationCanceledException
                && !cancellationToken.IsCancellationRequested)
            {
                failure = error;
            }
        }
        throw new InvalidOperationException(T("无法获取视频，请稍后重试", "Couldn't get a video. Try again later"), failure);
    }

    internal static NodeSample? ReadSample(string json)
    {
        var root = Parser.SelectResponseRoot(Parser.ParseJsonRoot(json));
        if (!root.TryGetProperty("dash", out var dash) || dash.ValueKind != JsonValueKind.Object
            || !dash.TryGetProperty("video", out var videos) || videos.ValueKind != JsonValueKind.Array) return null;
        return videos.EnumerateArray()
            .Select(video => new NodeSample(PlayResponseMapper.ReadUrls(video),
                video.TryGetProperty("size", out var size) && size.TryGetInt64(out var bytes) ? bytes : 0))
            .Where(sample => sample.Size > 0)
            .MaxBy(sample => sample.Size);
    }

    internal static async Task<NodeSpeed> MeasureAsync(string url, long size, HttpClient client, TimeSpan limit,
        CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(limit);
        const int connections = BBDownTDownloadUtil.DefaultConnections;
        var part = Math.Max(1, size / connections);
        var target = Math.Min(part * connections, BytesPerNode);
        var received = 0L;
        var reachedAt = 0L;
        var answered = 0;
        string? problem = null;
        var clock = Stopwatch.StartNew();
        await Task.WhenAll(Enumerable.Range(0, connections).Select(async index =>
        {
            try
            {
                using var request = MediaRequestPolicy.CreateRequest(url, false, index * part, (index + 1) * part - 1);
                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
                if (response.StatusCode != HttpStatusCode.PartialContent)
                {
                    problem = T($"已拒绝（{(int)response.StatusCode}）", $"Refused ({(int)response.StatusCode})");
                    return;
                }
                Interlocked.Increment(ref answered);
                await using var stream = await response.Content.ReadAsStreamAsync(deadline.Token);
                var buffer = new byte[65536];
                int read;
                while ((read = await stream.ReadAsync(buffer, deadline.Token)) > 0)
                {
                    if (Interlocked.Add(ref received, read) < target) continue;
                    Interlocked.CompareExchange(ref reachedAt, clock.ElapsedTicks, 0);
                    return;
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
            }
            catch (Exception error) when (error is HttpRequestException or IOException)
            {
                problem = T("无法连接", "Can't connect");
            }
        }));
        cancellationToken.ThrowIfCancellationRequested();
        if (received == 0) return new NodeSpeed(0, problem ?? T("超时", "Timed out"));
        var seconds = (double)(reachedAt > 0 ? reachedAt : clock.ElapsedTicks) / Stopwatch.Frequency;
        return new NodeSpeed(Math.Min(received, target) / Math.Max(seconds, 0.001), Unstable: answered < connections);
    }

    internal static IEnumerable<T> Rank<T>(IEnumerable<T> nodes, Func<T, NodeSpeed?> speedOf) => nodes
        .OrderBy(node => speedOf(node) switch
        {
            null => 2,
            { Problem: not null } => 3,
            { Unstable: true } => 1,
            _ => 0
        })
        .ThenByDescending(node => speedOf(node)?.BytesPerSecond ?? 0);

    internal static async Task<int> PrintAsync(CancellationToken cancellationToken)
    {
        Console.WriteLine(T($"正在逐个测速，每个节点最多下载 {MegabytesPerNode} MB，按 Ctrl+C 停止", $"Testing nodes one by one, up to {MegabytesPerNode} MB each. Ctrl+C to stop"));
        Console.WriteLine();
        var results = new List<NodeSpeed>();
        var providerWidth = DownloadNodes.All.Max(node => Logger.ProgressLine.GetDisplayWidth(node.ProviderName)) + 1;
        await RunAsync(DownloadNodes.All, _ => { }, (node, speed) =>
        {
            results.Add(speed);
            Console.WriteLine($"  {Pad(node.Id, 8)}{Pad(node.ProviderName, providerWidth)}{DescribeSpeed(speed),10}  {DescribeState(speed)}".TrimEnd());
        }, cancellationToken);
        Console.WriteLine();
        if (results.Any(speed => speed.Unstable)) Console.WriteLine(UnstableHint);
        if (results.Any(speed => speed.BytesPerSecond > 0)) return 0;
        Console.WriteLine(T("无法连接任意节点，请检查网络", "No node is reachable. Check your network"));
        return 1;
    }

    internal static string DescribeSpeed(NodeSpeed speed) => speed.Problem is not null ? ""
        : speed.BytesPerSecond < 100 * 1024
            ? string.Create(CultureInfo.InvariantCulture, $"{speed.BytesPerSecond / 1024:0} KB/s")
            : string.Create(CultureInfo.InvariantCulture, $"{speed.BytesPerSecond / 1048576:0.0} MB/s");

    internal static string DescribeState(NodeSpeed speed) => speed.Problem ?? (speed.Unstable ? T("不稳定", "unstable") : "");

    internal static string UnstableHint => T("不稳定：未响应", "Unstable: not responding");

    internal static string Invitation => T($"按 T 测速，每个节点最多下载 {MegabytesPerNode} MB", $"Press T to test, up to {MegabytesPerNode} MB each");

    private static string Pad(string text, int width) =>
        text + new string(' ', Math.Max(1, width - Logger.ProgressLine.GetDisplayWidth(text)));
}
