using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using static BBDownT.Core.Logger;

namespace BBDownT;

internal enum AnsiMode { Plain, NoColor, Indexed, TrueColor }

internal static class Ansi
{
    private const int StandardOutput = -11;
    private const uint VirtualTerminal = 0x4;
    private const uint DisableAutoReturn = 0x8;

    internal static AnsiMode Mode { get; private set; }

    internal static void Detect()
    {
        var noColor = Environment.GetEnvironmentVariable("NO_COLOR") is not null;
        if (!OperatingSystem.IsWindows())
            Mode = ModeFor(Environment.GetEnvironmentVariable("TERM"), Environment.GetEnvironmentVariable("COLORTERM"), noColor);
        else if (!EnableWindowsTerminal()) Mode = AnsiMode.Plain;
        else if (noColor) Mode = AnsiMode.NoColor;
        else Mode = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 15063) ? AnsiMode.TrueColor : AnsiMode.Indexed;
    }

    internal static AnsiMode ModeFor(string? term, string? colorTerm, bool noColor) =>
        string.IsNullOrWhiteSpace(term) || term == "dumb" ? AnsiMode.Plain
        : noColor ? AnsiMode.NoColor
        : colorTerm?.ToLowerInvariant() is "truecolor" or "24bit" ? AnsiMode.TrueColor
        : AnsiMode.Indexed;

    internal static string Esc(string text) => text.Replace("[", "[[").Replace("]", "]]");

    internal static string Render(string markup, int width, AnsiMode mode)
    {
        var output = new StringBuilder();
        var used = 0;
        foreach (var (style, text) in Parse(markup, mode))
        {
            if (style.Length > 0) output.Append($"\u001b[{style}m");
            foreach (var part in Parts(text, width))
            {
                var cells = Width(part);
                if (used + cells > width)
                {
                    output.Append('\n');
                    used = 0;
                    if (string.IsNullOrWhiteSpace(part)) continue;
                }
                output.Append(part);
                used += cells;
            }
            if (style.Length > 0) output.Append("\u001b[0m");
        }
        return output.ToString();
    }

    private static List<(string Style, string Text)> Parse(string markup, AnsiMode mode)
    {
        var runs = new List<(string, string)>();
        var outer = new Stack<string>();
        var style = "";
        var text = new StringBuilder();
        void Flush()
        {
            if (text.Length > 0) runs.Add((style, text.ToString()));
            text.Clear();
        }
        for (var i = 0; i < markup.Length; i++)
        {
            var current = markup[i];
            if (current is '[' or ']' && i + 1 < markup.Length && markup[i + 1] == current)
            {
                text.Append(current);
                i++;
                continue;
            }
            var end = current == '[' ? markup.IndexOf(']', i) : -1;
            var tag = end < 0 ? "" : markup[(i + 1)..end];
            var code = Code(tag, mode);
            if (code is null && tag != "/")
            {
                text.Append(current);
                continue;
            }
            Flush();
            if (code is null) style = outer.TryPop(out var previous) ? previous : "";
            else
            {
                outer.Push(style);
                style = style.Length > 0 && code.Length > 0 ? $"{style};{code}" : style + code;
            }
            i = end;
        }
        Flush();
        return runs;
    }

    private static string? Code(string tag, AnsiMode mode)
    {
        if (tag == "bold") return mode == AnsiMode.Plain ? "" : "1";
        var index = tag switch { "green" => 2, "red" => 9, "grey19" => 236, _ => -1 };
        if (index >= 0) return mode < AnsiMode.Indexed ? "" : $"38;5;{index}";
        if (tag.Length != 7 || tag[0] != '#'
            || !int.TryParse(tag.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var rgb)) return null;
        var (red, green, blue) = (rgb >> 16, rgb >> 8 & 255, rgb & 255);
        return mode switch
        {
            AnsiMode.TrueColor => $"38;2;{red};{green};{blue}",
            AnsiMode.Indexed => $"38;5;{Closest(red, green, blue)}",
            _ => ""
        };
    }

    private static int Closest(int red, int green, int blue)
    {
        static int Level(int step) => step == 0 ? 0 : 55 + step * 40;
        int Distance(int index)
        {
            var gray = 8 + (index - 232) * 10;
            var (r, g, b) = index >= 232 ? (gray, gray, gray)
                : (Level((index - 16) / 36), Level((index - 16) / 6 % 6), Level((index - 16) % 6));
            return (r - red) * (r - red) + (g - green) * (g - green) + (b - blue) * (b - blue);
        }
        return Enumerable.Range(16, 240).MinBy(Distance);
    }

    private static IEnumerable<string> Parts(string text, int width)
    {
        var part = new StringBuilder();
        var used = 0;
        foreach (var element in Elements(text))
        {
            var cells = Cells(element);
            if (part.Length > 0 && (used + cells > width || char.IsWhiteSpace(element[0]) != char.IsWhiteSpace(part[0])))
            {
                yield return part.ToString();
                part.Clear();
                used = 0;
            }
            part.Append(element);
            used += cells;
        }
        if (part.Length > 0) yield return part.ToString();
    }

    internal static int Width(string text) => Elements(text).Sum(Cells);

    internal static IEnumerable<string> Elements(string text)
    {
        var enumerator = StringInfo.GetTextElementEnumerator(text);
        while (enumerator.MoveNext()) yield return (string)enumerator.Current;
    }

    internal static int Cells(string element)
    {
        if (element.Contains('\uFE0F')) return 2;
        var cells = 0;
        var joined = false;
        foreach (var rune in element.EnumerateRunes())
        {
            if (!joined) cells += SymbolWidth(rune);
            joined = !joined && rune.Value == 0x200D;
        }
        return Math.Max(cells, ProgressLine.GetDisplayWidth(element.AsSpan()));
    }

    private static int SymbolWidth(Rune rune)
    {
        if (rune.Value is >= 0x1F3FB and <= 0x1F3FF) return 0;
        if (rune.Value == 0xAD) return 1;
        var width = ProgressLine.GetDisplayWidth(rune);
        if (width != 1) return width;
        for (var i = 0; i < WideSymbols.Length && rune.Value >= WideSymbols[i]; i += 2)
            if (rune.Value <= WideSymbols[i + 1]) return 2;
        return 1;
    }

    private static ReadOnlySpan<int> WideSymbols =>
    [
        0x231A, 0x231B, 0x23E9, 0x23EC, 0x23F0, 0x23F0, 0x23F3, 0x23F3, 0x25FD, 0x25FE, 0x2614, 0x2615, 0x2630, 0x2637,
        0x2648, 0x2653, 0x267F, 0x267F, 0x268A, 0x268F, 0x2693, 0x2693, 0x26A1, 0x26A1, 0x26AA, 0x26AB, 0x26BD, 0x26BE,
        0x26C4, 0x26C5, 0x26CE, 0x26CE, 0x26D4, 0x26D4, 0x26EA, 0x26EA, 0x26F2, 0x26F3, 0x26F5, 0x26F5, 0x26FA, 0x26FA,
        0x26FD, 0x26FD, 0x2705, 0x2705, 0x270A, 0x270B, 0x2728, 0x2728, 0x274C, 0x274C, 0x274E, 0x274E, 0x2753, 0x2755,
        0x2757, 0x2757, 0x2795, 0x2797, 0x27B0, 0x27B0, 0x27BF, 0x27BF, 0x2B1B, 0x2B1C, 0x2B50, 0x2B50, 0x2B55, 0x2B55,
        0xA960, 0xA97C, 0x16FE0, 0x1B2FB, 0x1D300, 0x1D376, 0x1F004, 0x1F004, 0x1F0CF, 0x1F0CF, 0x1F18E, 0x1F18E,
        0x1F191, 0x1F19A, 0x1F200, 0x1F265, 0x1F300, 0x1F320, 0x1F32D, 0x1F335, 0x1F337, 0x1F37C, 0x1F37E, 0x1F393,
        0x1F3A0, 0x1F3CA, 0x1F3CF, 0x1F3D3, 0x1F3E0, 0x1F3F0, 0x1F3F4, 0x1F3F4, 0x1F3F8, 0x1F3FA, 0x1F400, 0x1F43E,
        0x1F440, 0x1F440, 0x1F442, 0x1F4FC, 0x1F4FF, 0x1F53D, 0x1F54B, 0x1F54E, 0x1F550, 0x1F567, 0x1F57A, 0x1F57A,
        0x1F595, 0x1F596, 0x1F5A4, 0x1F5A4, 0x1F5FB, 0x1F64F, 0x1F680, 0x1F6C5, 0x1F6CC, 0x1F6CC, 0x1F6D0, 0x1F6D2,
        0x1F6D5, 0x1F6DF, 0x1F6EB, 0x1F6EC, 0x1F6F4, 0x1F6FC, 0x1F7E0, 0x1F7F0, 0x1F90C, 0x1F93A, 0x1F93C, 0x1F945,
        0x1F947, 0x1F9FF, 0x1FA70, 0x1FAF8
    ];

    private static bool EnableWindowsTerminal()
    {
        if ("On".Equals(Environment.GetEnvironmentVariable("ConEmuANSI"), StringComparison.OrdinalIgnoreCase)) return true;
        var output = GetStdHandle(StandardOutput);
        return GetConsoleMode(output, out var mode) != 0
            && ((mode & VirtualTerminal) != 0 || SetConsoleMode(output, mode | VirtualTerminal | DisableAutoReturn) != 0);
    }

    [DllImport("kernel32.dll")]
    private static extern nint GetStdHandle(int kind);

    [DllImport("kernel32.dll")]
    private static extern int GetConsoleMode(nint handle, out uint mode);

    [DllImport("kernel32.dll")]
    private static extern int SetConsoleMode(nint handle, uint mode);
}
