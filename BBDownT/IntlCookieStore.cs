using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using static BBDownT.Core.UiText;

namespace BBDownT;

internal static class IntlCookieStore
{
    internal const string FileName = "BBDownTIntl.data";

    internal static string Normalize(string input)
    {
        var cookie = input.Trim();
        if (cookie.StartsWith("Cookie:", StringComparison.OrdinalIgnoreCase)) cookie = cookie[7..].Trim();
        if (cookie.Length == 0 || cookie.Length > 16384 || cookie.Any(character => char.IsControl(character)))
            throw new ArgumentException(T("请输入完整的国际站 Cookie 请求头，不要包含换行", "Enter the full international Cookie header on a single line"));

        var pairs = cookie.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (pairs.Length == 0) throw new ArgumentException(T("国际站 Cookie 不能为空", "The international Cookie can't be empty"));
        foreach (var pair in pairs)
        {
            var equals = pair.IndexOf('=');
            if (equals < 1 || pair[..equals].Any(character => !char.IsAsciiLetterOrDigit(character)
                && !"!#$%&'*+-.^_`|~".Contains(character)))
                throw new ArgumentException(T("国际站 Cookie 格式无效，应为 name=value; name=value", "Invalid international Cookie; expected name=value; name=value"));
        }
        return string.Join("; ", pairs);
    }

    internal static (string Cookie, string? FilePath) Load(
        string currentCookie, string directory, bool international,
        Func<string, bool>? exists = null, Func<string, string>? read = null)
    {
        if (!string.IsNullOrEmpty(currentCookie)) return (currentCookie, null);
        var path = Path.Combine(directory, international ? FileName : "BBDownT.data");
        if (!(exists ?? File.Exists)(path)) return ("", null);
        var cookie = (read ?? File.ReadAllText)(path);
        if (!international) return (cookie.Trim(), path);
        try
        {
            return (Normalize(cookie), path);
        }
        catch (ArgumentException)
        {
            throw new ArgumentException(T($"{FileName}内容无效，请重新执行loginintl", $"{FileName} is invalid; run loginintl again"));
        }
    }

    internal static Task SaveAsync(string directory, string input, Func<string, string, Task>? write = null)
    {
        var cookie = Normalize(input);
        return BBDownTLoginUtil.SaveLoginDataAsync(Path.Combine(directory, FileName), cookie, write);
    }
}
