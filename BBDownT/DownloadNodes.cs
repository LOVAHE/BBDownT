using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using static BBDownT.Core.UiText;

namespace BBDownT;

internal sealed record DownloadNode(string Id, string Host, string Provider, string EnglishProvider)
{
    internal string ProviderName => T(Provider, EnglishProvider);
}

internal static partial class DownloadNodes
{
    internal const string DefaultHost = "upos-sz-mirrorcoso1.bilivideo.com";

    internal static IReadOnlyList<DownloadNode> All { get; } =
    [
        new("ali", "upos-sz-mirrorali.bilivideo.com", "阿里云", "Alibaba Cloud"),
        new("alib", "upos-sz-mirroralib.bilivideo.com", "阿里云", "Alibaba Cloud"),
        new("alio1", "upos-sz-mirroralio1.bilivideo.com", "阿里云", "Alibaba Cloud"),
        new("cos", "upos-sz-mirrorcos.bilivideo.com", "腾讯云", "Tencent Cloud"),
        new("cosb", "upos-sz-mirrorcosb.bilivideo.com", "腾讯云", "Tencent Cloud"),
        new("coso1", DefaultHost, "腾讯云", "Tencent Cloud"),
        new("tf_tx", "upos-tf-all-tx.bilivideo.com", "腾讯云", "Tencent Cloud"),
        new("hw", "upos-sz-mirrorhw.bilivideo.com", "华为云", "Huawei Cloud"),
        new("hwb", "upos-sz-mirrorhwb.bilivideo.com", "华为云", "Huawei Cloud"),
        new("hwo1", "upos-sz-mirrorhwo1.bilivideo.com", "华为云", "Huawei Cloud"),
        new("08c", "upos-sz-mirror08c.bilivideo.com", "华为云", "Huawei Cloud"),
        new("08h", "upos-sz-mirror08h.bilivideo.com", "华为云", "Huawei Cloud"),
        new("08ct", "upos-sz-mirror08ct.bilivideo.com", "华为云", "Huawei Cloud"),
        new("tf_hw", "upos-tf-all-hw.bilivideo.com", "华为云", "Huawei Cloud"),
        new("aliov", "upos-sz-mirroraliov.bilivideo.com", "阿里云海外", "Alibaba Cloud, overseas"),
        new("cosov", "upos-sz-mirrorcosov.bilivideo.com", "腾讯云海外", "Tencent Cloud, overseas"),
        new("akamai", "upos-hz-mirrorakam.akamaized.net", "Akamai 海外", "Akamai, overseas")
    ];

    internal static DownloadNode? Find(string? value)
    {
        var name = value?.Trim();
        return All.FirstOrDefault(node => node.Id.Equals(name, StringComparison.OrdinalIgnoreCase)
            || node.Host.Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    internal static string ResolveHost(string value) => Find(value)?.Host ?? value.Trim();

    internal static string? Validate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || Find(value) is not null) return null;
        var host = value.Trim();
        return Uri.TryCreate($"http://{host}/", UriKind.Absolute, out var uri) && uri.PathAndQuery == "/"
            ? null
            : T($"节点地址无效：{host}", $"Invalid node address: {host}");
    }

    internal static string? Route(string url, IReadOnlyList<string> offered, string host)
    {
        if (offered.FirstOrDefault(item => IsOn(item, host)) is { } signed) return signed;
        if (IsOn(url, host)) return url;
        return IsSignedPerHost(host) ? null : HostPattern().Replace(url, $"://{host}/", 1);
    }

    private static bool IsSignedPerHost(string host) => host.EndsWith(".akamaized.net", StringComparison.OrdinalIgnoreCase);

    private static bool IsOn(string url, string host) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Authority.Equals(host, StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex("://[^/]+/")]
    private static partial Regex HostPattern();
}
