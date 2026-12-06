using System;
using System.IO;
using static BBDownT.Core.UiText;

namespace BBDownT;

internal static class OutputPathPolicy
{
    internal static readonly StringComparison PathComparison = ComparisonFor(OperatingSystem.IsWindows(), OperatingSystem.IsMacOS());

    internal static readonly StringComparer PathComparer = StringComparer.FromComparison(PathComparison);

    internal static StringComparison ComparisonFor(bool windows, bool macOS)
        => windows || macOS ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    internal static string Resolve(string path, string? restrictedRoot, Func<string, bool>? isLink = null)
    {
        // CLI and explicitly unrestricted servers retain absolute-path support.
        if (restrictedRoot is null) return path;
        if (Path.IsPathRooted(path))
            throw new ArgumentException(T("服务器输出模板展开后必须是相对路径", "The server output template must expand to a relative path"));

        return ValidateContained(Path.GetFullPath(path, Path.GetFullPath(restrictedRoot)), restrictedRoot, isLink);
    }

    internal static string ResolveArtifact(string path, string? restrictedRoot, Func<string, bool>? isLink = null)
        => restrictedRoot is null ? path : ValidateContained(Path.GetFullPath(path), restrictedRoot, isLink);

    private static string ValidateContained(string resolved, string restrictedRoot, Func<string, bool>? isLink)
    {
        var root = Path.GetFullPath(restrictedRoot);
        var relative = Path.GetRelativePath(root, resolved);
        if (relative == ".." || Path.IsPathRooted(relative)
            || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            || relative.StartsWith(".." + Path.AltDirectorySeparatorChar, StringComparison.Ordinal))
            throw new ArgumentException(T("服务器输出模板展开后的路径不能超出下载目录", "The expanded server output path can't leave the download directory"));

        // The configured root itself may be an administrator-selected link.
        // Descendant links/junctions must not redirect an accepted output path.
        var current = root;
        foreach (var part in relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == ".") continue;
            current = Path.Combine(current, part);
            if ((isLink ?? IsReparsePoint)(current))
                throw new ArgumentException(T("服务器输出路径不能经过符号链接或目录链接", "The server output path can't go through a symlink or directory junction"));
        }
        return resolved;
    }

    private static bool IsReparsePoint(string path)
    {
        try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }
}
