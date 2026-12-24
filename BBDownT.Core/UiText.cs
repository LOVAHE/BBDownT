using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace BBDownT.Core;

public static class UiText
{
    public static readonly string[] Values = ["auto", "zh", "en"];

    public static bool English { get; set; }

    public static string T(string zh, string en) => English ? en : zh;

    public static string? Validate(string? value) =>
        value is null || Array.IndexOf(Values, value.Trim().ToLowerInvariant()) >= 0
            ? null
            : "--ui-lang: auto / zh / en";

    public static void Apply(string? setting)
    {
        English = setting?.Trim().ToLowerInvariant() switch
        {
            "zh" => false,
            "en" => true,
            _ => !SystemPrefersChinese()
        };
    }

    public static string? FindSetting(IReadOnlyList<string> args, string defaultConfigPath, string? serverConfigPath = null)
    {
        string? fromArgs = null;
        string? configPath = null;
        for (var i = 0; i < args.Count; i++)
        {
            fromArgs = OptionValue(args, i, "--ui-lang") ?? fromArgs;
            configPath = OptionValue(args, i, "--config-file") ?? configPath;
        }
        if (fromArgs is not null) return fromArgs;
        if (configPath is null && serverConfigPath is not null && IsServe(args) && ReadConfig(serverConfigPath) is { } fromServer)
            return fromServer;
        return ReadConfig(configPath ?? defaultConfigPath);
    }

    public static void ApplyForCommandLine(IReadOnlyList<string> args, string defaultConfigPath, string? serverConfigPath = null)
    {
        var setting = FindSetting(args, defaultConfigPath, serverConfigPath);
        var auto = setting is null || setting.Trim().Equals("auto", StringComparison.OrdinalIgnoreCase);
        Apply(auto && IsServe(args) ? "zh" : setting);
    }

    private static bool IsServe(IReadOnlyList<string> args)
    {
        foreach (var arg in args)
            if (arg == "serve") return true;
        return false;
    }

    private static string? OptionValue(IReadOnlyList<string> args, int index, string name)
    {
        var arg = args[index];
        if (arg == name) return index + 1 < args.Count ? args[index + 1] : null;
        if (arg.Length > name.Length && arg.StartsWith(name, StringComparison.Ordinal) && arg[name.Length] is '=' or ':')
            return arg[(name.Length + 1)..];
        return null;
    }

    private static string? ReadConfig(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            string? value = null;
            var lines = File.ReadAllLines(path);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i].Trim();
                if (line.Length == 0 || line.StartsWith('#')) continue;
                if (line.StartsWith("--ui-lang=", StringComparison.Ordinal)) value = line["--ui-lang=".Length..];
                else if (line.StartsWith("--ui-lang ", StringComparison.Ordinal)) value = line["--ui-lang ".Length..];
                else if (line == "--ui-lang") value = NextValue(lines, ref i);
                else continue;
                value = value.Trim().Trim('"');
            }
            return value;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string NextValue(string[] lines, ref int index)
    {
        while (index + 1 < lines.Length)
        {
            var next = lines[++index].Trim();
            if (next.Length == 0 || next.StartsWith('#')) continue;
            return next;
        }
        return "";
    }

    internal static bool SystemPrefersChinese()
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                return (GetUserDefaultUILanguage() & 0x3FF) == 0x04;
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
            {
                return false;
            }
        }
        foreach (var name in new[] { "LANGUAGE", "LC_ALL", "LC_MESSAGES", "LANG" })
        {
            var value = Environment.GetEnvironmentVariable(name);
            if (string.IsNullOrEmpty(value)) continue;
            if (name == "LANGUAGE") value = value.Split(':')[0];
            if (name == "LANGUAGE" && value.Length == 0) continue;
            return IsChineseLocale(value);
        }
        return false;
    }

    internal static bool IsChineseLocale(string value) =>
        value.StartsWith("zh", StringComparison.OrdinalIgnoreCase);

    [DllImport("kernel32.dll")]
    private static extern ushort GetUserDefaultUILanguage();
}
