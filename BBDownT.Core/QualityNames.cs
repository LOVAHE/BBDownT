using System;
using System.Collections.Generic;

namespace BBDownT.Core;

public static class QualityNames
{
    private static readonly Dictionary<string, string> EnglishById = new()
    {
        { "129", "HDR Vivid" }, { "127", "8K" }, { "126", "Dolby Vision" }, { "125", "HDR" }, { "120", "4K" },
        { "116", "1080P60" }, { "112", "1080P+" }, { "100", "AI Enhanced" }, { "80", "1080P" }, { "74", "720P60" },
        { "64", "720P" }, { "48", "720P" }, { "32", "480P" }, { "16", "360P" }, { "6", "240P" }, { "5", "144P" }
    };

    private static readonly Dictionary<string, string> EnglishByName = Build(byEnglish: false);
    private static readonly Dictionary<string, string> NameByEnglish = Build(byEnglish: true);

    public static string Display(string name) =>
        UiText.English && EnglishByName.TryGetValue(name, out var english) ? english : name;

    public static string Normalize(string name) =>
        NameByEnglish.TryGetValue(name.Trim(), out var original) ? original : name.Trim();

    private static Dictionary<string, string> Build(bool byEnglish)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, name) in Config.qualitys)
        {
            if (!EnglishById.TryGetValue(id, out var english)) continue;
            if (byEnglish) map.TryAdd(english, name);
            else map.TryAdd(name, english);
        }
        return map;
    }
}
