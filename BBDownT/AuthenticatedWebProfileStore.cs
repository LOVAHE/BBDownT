using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using BBDownT.Core.Util;
using static BBDownT.Core.Logger;
using static BBDownT.Core.UiText;

namespace BBDownT;

internal static partial class AuthenticatedWebProfileStore
{
    internal const string FileName = "BBDownT.web.json";

    internal static void Configure()
    {
        if (!HTTPUtil.IsAutomaticUserAgent) return;

        var profile = LoadOrCreate(LoginFiles.Default);
        HTTPUtil.ConfigureAuthenticatedBrowserProfile(
            profile,
            updated => Save(LoginFiles.Default, updated));
    }

    internal static BrowserRequestProfile LoadOrCreate(LoginFiles files)
    {
        if (files.Find(FileName) is { } path)
        {
            try
            {
                var profile = JsonSerializer.Deserialize(
                    File.ReadAllText(path),
                    BrowserRequestProfileJsonContext.Default.BrowserRequestProfile);
                if (profile is not null && profile.IsValid()) return profile;
                LogWarn(T($"{FileName}内容无效，已生成新的浏览器请求配置。", $"{FileName} is invalid; created a new browser request profile."));
            }
            catch (JsonException)
            {
                LogWarn(T($"{FileName}内容无效，已生成新的浏览器请求配置。", $"{FileName} is invalid; created a new browser request profile."));
            }
            catch (Exception ex)
            {
                LogWarn(T($"读取{FileName}失败，已生成新的浏览器请求配置。原因：{ErrorText.Describe(ex)}",
                    $"Couldn't read {FileName}; created a new browser request profile. Reason: {ErrorText.Describe(ex)}"));
            }
        }

        var generated = BrowserRequestProfile.Create(Random.Shared);
        try
        {
            Save(files, generated);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogWarn(T($"保存{FileName}失败，将仅在本次运行中使用新的浏览器请求配置。原因：{ErrorText.Describe(ex)}",
                $"Couldn't save {FileName}; the new browser request profile will only be used for this run. Reason: {ErrorText.Describe(ex)}"));
        }
        return generated;
    }

    internal static void Save(LoginFiles files, BrowserRequestProfile profile)
    {
        if (!profile.IsValid()) throw new InvalidOperationException(T("拒绝保存无效的浏览器请求配置", "Refusing to save an invalid browser request profile"));
        files.Save(
            FileName,
            JsonSerializer.Serialize(
                profile,
                BrowserRequestProfileJsonContext.Default.BrowserRequestProfile),
            notify: false);
    }

    [JsonSerializable(typeof(BrowserRequestProfile))]
    private partial class BrowserRequestProfileJsonContext : JsonSerializerContext { }
}
