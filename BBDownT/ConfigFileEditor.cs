using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace BBDownT;

internal sealed class ConfigFileEditor
{
    private readonly List<string> lines;
    private readonly bool byteOrderMark;
    private readonly string newline;

    private ConfigFileEditor(string path, List<string> lines, bool byteOrderMark, string newline)
    {
        Path = path;
        this.lines = lines;
        this.byteOrderMark = byteOrderMark;
        this.newline = newline;
    }

    internal string Path { get; }

    internal static ConfigFileEditor Load(string path)
    {
        if (!File.Exists(path)) return new ConfigFileEditor(path, [], false, Environment.NewLine);
        var bytes = File.ReadAllBytes(path);
        var bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        var text = new UTF8Encoding(false).GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0));
        var newline = text.Contains("\r\n") ? "\r\n" : "\n";
        var list = text.Replace("\r\n", "\n").Split('\n').ToList();
        if (list.Count > 0 && list[^1].Length == 0) list.RemoveAt(list.Count - 1);
        return new ConfigFileEditor(path, list, bom, newline);
    }

    internal string? Get(IReadOnlyCollection<string> aliases, bool flag = false)
    {
        string? value = null;
        foreach (var (_, _, found) in Find(aliases, flag)) value = found;
        return value;
    }

    internal void Set(IReadOnlyCollection<string> aliases, string? value, bool flag = false)
    {
        var remove = Find(aliases, flag).SelectMany(entry => new[] { entry.Line, entry.ValueLine }).ToHashSet();
        var kept = lines.Where((_, index) => !remove.Contains(index)).ToList();
        lines.Clear();
        lines.AddRange(kept);
        if (value is null) return;
        var alias = aliases.First();
        lines.Add(value.Length == 0 ? alias : $"{alias} {value}");
    }

    internal void Save()
    {
        var text = string.Join(newline, lines) + (lines.Count > 0 ? newline : "");
        var encoding = new UTF8Encoding(byteOrderMark);
        var directory = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path))!;
        Directory.CreateDirectory(directory);
        var temporary = Path + ".tmp";
        try
        {
            if (!OperatingSystem.IsWindows() && File.Exists(Path))
            {
                File.WriteAllText(temporary, "");
                File.SetUnixFileMode(temporary, File.GetUnixFileMode(Path));
            }
            File.WriteAllText(temporary, text, encoding);
            File.Move(temporary, Path, true);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }

    internal string Text() => string.Join("\n", lines);

    private List<(int Line, int ValueLine, string Value)> Find(IReadOnlyCollection<string> aliases, bool flag)
    {
        var found = new List<(int, int, string)>();
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var alias = aliases.FirstOrDefault(a => line == a || line.StartsWith(a + " ") || line.StartsWith(a + "="));
            if (alias is null) continue;
            var rest = line.Length > alias.Length ? line[(alias.Length + 1)..].Trim(' ') : "";
            if (rest.Length > 0)
            {
                found.Add((i, i, rest.Trim('"')));
                continue;
            }
            var valueLine = lines.FindIndex(i + 1, text => text.Trim() is { Length: > 0 } content && !content.StartsWith('#'));
            var value = valueLine < 0 ? "" : lines[valueLine].Trim().Trim('"');
            if (valueLine >= 0 && (flag ? bool.TryParse(value, out _) : line == alias || !value.StartsWith('-')))
            {
                found.Add((i, valueLine, value));
                i = valueLine;
            }
            else
            {
                found.Add((i, i, flag ? "true" : ""));
            }
        }
        return found;
    }
}
