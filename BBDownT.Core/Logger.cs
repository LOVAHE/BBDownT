using System.Text.RegularExpressions;

using System.Globalization;
using System.Text;

namespace BBDownT.Core;

public static class Logger
{
    internal const int TimestampWidth = 28;
    private static readonly object OutputLock = new();
    private static ProgressLine? activeProgressLine;
    private static bool logLineOpen;

    internal static string? Tag { get; set; }

    // Progress rendering shares the log lock, without calling back into a timer
    // or retaining its owner. Only the most recently registered line is active.
    internal static ProgressLine RegisterProgressLine(TextWriter? output = null)
    {
        lock (OutputLock)
        {
            activeProgressLine?.Clear();
            return activeProgressLine = new ProgressLine(output ?? Console.Out);
        }
    }

    internal sealed class ProgressLine : IDisposable
    {
        private readonly TextWriter output;
        private string currentText = "";
        private bool disposed;

        internal ProgressLine(TextWriter output) => this.output = output;

        internal void Update(string text)
        {
            lock (OutputLock)
            {
                if (disposed || activeProgressLine != this || logLineOpen) return;

                int commonPrefixLength = 0;
                int lastVisiblePrefixStart = 0;
                var previousRunes = currentText.EnumerateRunes().GetEnumerator();
                var nextRunes = text.EnumerateRunes().GetEnumerator();
                while (true)
                {
                    bool hasPrevious = previousRunes.MoveNext();
                    bool hasNext = nextRunes.MoveNext();
                    if (!hasPrevious || !hasNext || previousRunes.Current != nextRunes.Current)
                    {
                        // A changed combining mark needs its base redrawn too.
                        if ((hasPrevious && GetDisplayWidth(previousRunes.Current) == 0)
                            || (hasNext && GetDisplayWidth(nextRunes.Current) == 0))
                            commonPrefixLength = lastVisiblePrefixStart;
                        break;
                    }
                    if (GetDisplayWidth(previousRunes.Current) > 0)
                        lastVisiblePrefixStart = commonPrefixLength;
                    commonPrefixLength += previousRunes.Current.Utf16SequenceLength;
                }

                var rendering = new StringBuilder();
                rendering.Append('\b', GetDisplayWidth(currentText.AsSpan(commonPrefixLength)));
                rendering.Append(text[commonPrefixLength..]);
                int overlapCount = GetDisplayWidth(currentText.AsSpan()) - GetDisplayWidth(text.AsSpan());
                if (overlapCount > 0)
                {
                    rendering.Append(' ', overlapCount);
                    rendering.Append('\b', overlapCount);
                }
                try
                {
                    output.Write(rendering.ToString());
                    currentText = text;
                }
                catch (IOException) { }
            }
        }

        // Called only while OutputLock is held. Clearing also resets the baseline
        // so a later update cannot backtrack into the intervening log entry.
        internal void Clear()
        {
            if (currentText.Length == 0) return;
            int columns = GetDisplayWidth(currentText.AsSpan());
            try
            {
                output.Write(new string('\b', columns) + new string(' ', columns) + new string('\b', columns));
            }
            catch (IOException) { }
            currentText = "";
        }

        internal static int GetDisplayWidth(ReadOnlySpan<char> text)
        {
            int columns = 0;
            foreach (var character in text.EnumerateRunes())
                columns += GetDisplayWidth(character);
            return columns;
        }

        // Progress text uses the usual narrow/wide terminal convention. This
        // deliberately does not model terminal wrapping or emoji cluster shaping.
        internal static int GetDisplayWidth(Rune character)
        {
            var category = Rune.GetUnicodeCategory(character);
            if (category is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark
                or UnicodeCategory.EnclosingMark or UnicodeCategory.Control or UnicodeCategory.Format)
                return 0;

            int value = character.Value;
            return value is >= 0x1100 and <= 0x115F
                or >= 0x2329 and <= 0x232A
                or >= 0x2E80 and <= 0xA4CF and not 0x303F
                or >= 0xAC00 and <= 0xD7A3
                or >= 0xF900 and <= 0xFAFF
                or >= 0xFE10 and <= 0xFE19
                or >= 0xFE30 and <= 0xFE6F
                or >= 0xFF00 and <= 0xFF60
                or >= 0xFFE0 and <= 0xFFE6
                or >= 0x20000 and <= 0x3FFFD ? 2 : 1;
        }

        public void Dispose()
        {
            lock (OutputLock)
            {
                if (disposed) return;
                disposed = true;
                if (activeProgressLine != this) return;
                Clear();
                activeProgressLine = null;
                logLineOpen = false;
            }
        }
    }

    private static readonly Regex[] SensitivePatterns =
    [
        new("(?i)(Cookie:\\s*)[^\\r\\n]+", RegexOptions.Compiled),
        new("(?i)(Authorization:\\s*)[^\\r\\n]+", RegexOptions.Compiled),
        new("(?i)((?:SESSDATA|bili_jct|DedeUserID|ac_time_value|refresh_token|access_token|access_key)=)[^;\\s&]+", RegexOptions.Compiled),
        new("(?i)(\"(?:Cookie|AccessToken|authorization|refresh_token|access_token|access_key|ac_time_value|SESSDATA|bili_jct)\"\\s*:\\s*\")[^\"]+", RegexOptions.Compiled),
        new("(?i)(://[^/\\s:@\"]+:)[^@\\s/\"]+(?=@)", RegexOptions.Compiled),
        new("(?i)((?:AccessToken|Authorization)\\s*=\\s*)[^;\\s&]+", RegexOptions.Compiled),
        new("(?i)(identify_v1\\s+)[^\\s,\";]+", RegexOptions.Compiled),
        new("(?i)((?:[?&]|\\\\u0026)(?:oi|mid|buvid|upsig|hdnts)=)[^&\\\\\\s\"'<>]+", RegexOptions.Compiled),
        new("(\"ip_info\"\\s*:\\s*\\{)[^}]+", RegexOptions.Compiled),
        new("(\"ip_region\"\\s*:\\s*\")[^\"]+", RegexOptions.Compiled)
    ];

    private static readonly Regex AccountResponse = new("\"isLogin\"\\s*:\\s*true|\"login_mid\"", RegexOptions.Compiled);
    private static readonly Regex AccountFields = new(
        "(\"(?:mid|login_mid|login_mid_hash|name|uname|face)\"\\s*:\\s*)(?:\"(?:[^\"\\\\]|\\\\.)+\"|[1-9][0-9]*)", RegexOptions.Compiled);

    public static string RedactSensitiveText(object? text)
    {
        var value = text?.ToString() ?? "";
        foreach (var pattern in SensitivePatterns)
        {
            value = pattern.Replace(value, "$1<redacted>");
        }
        return AccountResponse.IsMatch(value) ? AccountFields.Replace(value, "$1\"<redacted>\"") : value;
    }

    public static bool MuteInfo { get; set; }

    public static void Log(object text, bool enter = true)
    {
        if (!MuteInfo) Write(text, null, enter: enter);
    }

    public sealed class Problems
    {
        public string? Error { get; internal set; }
        public string? Warning { get; internal set; }
        public string? Last => Error ?? Warning;
    }

    private static readonly AsyncLocal<Problems?> CurrentProblems = new();

    public static Problems CaptureProblems() => CurrentProblems.Value = new Problems();

    public static void LogError(object text)
    {
        if (CurrentProblems.Value is { } problems) problems.Error = RedactSensitiveText(text);
        Write(text, ConsoleColor.Red);
    }

    public static void LogColor(object text, bool time = true) => Write(text, ConsoleColor.Cyan, time);

    public static void LogWarn(object text, bool time = true)
    {
        if (CurrentProblems.Value is { } problems) problems.Warning = RedactSensitiveText(text);
        Write(text, ConsoleColor.DarkYellow, time);
    }

    public static void LogDebug(string toFormat, params object[] args)
    {
        if (!Config.DEBUG_LOG) return;
        var message = args.Length > 0 ? string.Format(toFormat, args).Trim() : toFormat;
        Write(message, ConsoleColor.DarkGray, colorTimestamp: true);
    }

    internal static void Relay(string line) => WriteOutput(() =>
    {
        Console.Write(RedactSensitiveText(line));
        if (line.Contains('\e')) Console.ResetColor();
        Console.WriteLine();
    });

    internal static void WriteOutput(Action write, bool enter = true)
    {
        lock (OutputLock)
        {
            activeProgressLine?.Clear();
            try
            {
                write();
            }
            catch (IOException) { }
            logLineOpen = activeProgressLine is not null && !enter;
        }
    }

    private static void Write(object text, ConsoleColor? color, bool time = true, bool enter = true, bool colorTimestamp = false)
    {
        WriteOutput(() =>
        {
            var prefix = time ? DateTime.Now.ToString("[yyyy-MM-dd HH:mm:ss.fff]") + " - " : new string(' ', TimestampWidth);
            if (Tag is not null) prefix += $"[{Tag}] ";
            if (color is { } foreground)
            {
                if ((time || Tag is not null) && !colorTimestamp)
                {
                    Console.Write(prefix);
                    prefix = "";
                }
                Console.ForegroundColor = foreground;
            }
            Console.Write(prefix + RedactSensitiveText(text));
            if (color is not null) Console.ResetColor();
            if (enter) Console.WriteLine();
        }, enter);
    }
}
