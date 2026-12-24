using BBDownT.Core;
using BBDownT.Core.Util;

namespace BBDownT.Tests;

public class SensitiveLoggingTests
{
    [Fact]
    public void CommandLineLogSanitizer_RedactsSeparatedAndInlineSecrets()
    {
        var log = CommandLineLogSanitizer.Format(
        [
            "video", "--cookie", "SESSDATA=cookie-secret", "-token", "token-secret",
            "--api-token=api-secret", "--access-token:colon-secret", "--work-dir", "/downloads", "https://b23.tv/x"
        ]);

        Assert.DoesNotContain("cookie-secret", log);
        Assert.DoesNotContain("token-secret", log);
        Assert.DoesNotContain("api-secret", log);
        Assert.DoesNotContain("colon-secret", log);
        Assert.Contains("https://b23.tv/x", log);
        Assert.Contains("--work-dir /downloads", log);
    }

    [Theory]
    [InlineData("{\"Cookie\":\"cookie-secret\",\"AccessToken\":\"token-secret\"}")]
    [InlineData("Authorization: Bearer authorization-secret")]
    [InlineData("access_key=query-secret&qn=127")]
    [InlineData("{\"refresh_token\":\"json-secret\",\"access_token\":\"json-secret\"}")]
    [InlineData("{\"Aria2cArgs\":\"--all-proxy=http://user:proxy-secret@proxy.test:8080\"}")]
    public void LoggerRedaction_RemovesKnownSecretShapes(string input)
    {
        var log = Logger.RedactSensitiveText(input);

        Assert.DoesNotContain("secret", log);
        Assert.Contains("<redacted>", log);
    }

    [Fact]
    public void LoggerRedaction_KeepsTheTextBetweenSeveralSecretsOnOneLine()
    {
        var log = Logger.RedactSensitiveText("SESSDATA=a; bili_jct=b; dedeuserid=c; ac_time_value=d"
            + " refresh_token=e&qn=127&access_token=f&access_key=g=access_token=h, next");

        Assert.Equal("SESSDATA=<redacted>; bili_jct=<redacted>; dedeuserid=<redacted>; ac_time_value=<redacted>"
            + " refresh_token=<redacted>&qn=127&access_token=<redacted>&access_key=<redacted> next", log);
    }

    [Theory]
    [InlineData("https://cdn.test/1.m4s?os=akam&oi=123454321&mid=987654&upsig=signed&hdnts=exp=1~hmac=signed&buvid=device&og=hw",
        "https://cdn.test/1.m4s?os=akam&oi=<redacted>&mid=<redacted>&upsig=<redacted>&hdnts=<redacted>&buvid=<redacted>&og=hw")]
    [InlineData("{\"url\":\"https://cdn.test/1.m4s?oi=123454321\\u0026mid=987654\\u0026os=akam\\u0026upsig=signed\"}",
        "{\"url\":\"https://cdn.test/1.m4s?oi=<redacted>\\u0026mid=<redacted>\\u0026os=akam\\u0026upsig=<redacted>\"}")]
    [InlineData("{\"cid\":1,\"ip_info\":{\"ip\":\"203.0.113.9\",\"zone_id\":5,\"city\":\"town\"},\"login_mid\":987654,\"login_mid_hash\":\"abc\",\"name\":\"a\\\"b\",\"page_no\":1}",
        "{\"cid\":1,\"ip_info\":{<redacted>},\"login_mid\":\"<redacted>\",\"login_mid_hash\":\"<redacted>\",\"name\":\"<redacted>\",\"page_no\":1}")]
    [InlineData("{\"isLogin\":true,\"face\":\"https://i0.test/a.jpg\",\"mid\":987654,\"uname\":\"me\",\"wallet\":{\"mid\":987654,\"coupon\":0},\"ip_region\":\"town\"}",
        "{\"isLogin\":true,\"face\":\"<redacted>\",\"mid\":\"<redacted>\",\"uname\":\"<redacted>\",\"wallet\":{\"mid\":\"<redacted>\",\"coupon\":0},\"ip_region\":\"<redacted>\"}")]
    public void LoggerRedaction_HidesTheUsersAddressAccountAndSignatures(string input, string expected)
        => Assert.Equal(expected, Logger.RedactSensitiveText(input));

    [Theory]
    [InlineData("{\"owner\":{\"mid\":987654,\"name\":\"uploader\",\"face\":\"https://i0.test/a.jpg\"},\"cid\":1}")]
    [InlineData("{\"isLogin\":false,\"mid\":0}")]
    [InlineData("https://api.test/x?up_mid=987654&cid=1&platform=pc")]
    public void LoggerRedaction_KeepsPublicVideoInformation(string text)
        => Assert.Equal(text, Logger.RedactSensitiveText(text));

    [Fact]
    public void SanitizeText_RedactsSecretsEmbeddedInDiagnostics()
    {
        var diagnostic = "option --cookie SESSDATA=secret-value --api-token:secret-value is invalid";

        var sanitized = CommandLineLogSanitizer.SanitizeText(diagnostic);

        Assert.Equal("option --cookie <redacted> --api-token:<redacted> is invalid", sanitized);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FailureBanner_PrintsTheHeaderDetailAndUpgradeHint(bool debug)
    {
        var error = new NullReferenceException("{\"Cookie\":\"cookie-secret\"}");
        var originalOutput = Console.Out;
        var originalDebug = Config.DEBUG_LOG;
        using var output = new StringWriter();
        try
        {
            Console.SetOut(output);
            Config.DEBUG_LOG = debug;

            var description = Program.PrintFailure(error, "BV1下载失败");

            var detail = debug ? Logger.RedactSensitiveText(error.ToString()) : ErrorText.Describe(error);
            var newLine = Environment.NewLine;
            Assert.Equal(ErrorText.Describe(error), description);
            Assert.Equal($"BV1下载失败{newLine}{detail}{newLine}请尝试升级到最新版本后重试!{newLine}", output.ToString());
            Assert.DoesNotContain("cookie-secret", output.ToString());
        }
        finally
        {
            Console.SetOut(originalOutput);
            Config.DEBUG_LOG = originalDebug;
        }
    }

    [Fact]
    public void EveryCredentialOptionAlias_IsRedactedByBothSanitizers()
    {
        var aliases = CommandLineInvoker.GetRootCommand(_ => Task.CompletedTask).Options
            .Where(option => option.Name is "--cookie" or "--access-token")
            .SelectMany(CommandLineOptionOrder.AllAliases)
            .Append("--api-token")
            .ToArray();

        Assert.Equal(5, aliases.Length);
        foreach (var alias in aliases)
        {
            Assert.Equal($"{alias} <redacted>", CommandLineLogSanitizer.Format([alias, "secret-value"]));
            Assert.Equal($"{alias}=<redacted>", CommandLineLogSanitizer.Format([$"{alias}=secret-value"]));
            Assert.Equal($"{alias} <redacted>", CommandLineLogSanitizer.SanitizeText($"{alias} secret-value"));
            Assert.Equal($"{alias}:<redacted>", CommandLineLogSanitizer.SanitizeText($"{alias}:\"secret value\""));
        }
    }
}
