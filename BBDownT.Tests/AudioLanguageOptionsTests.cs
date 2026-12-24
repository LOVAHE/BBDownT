using System.CommandLine;
using System.Text.Json;

namespace BBDownT.Tests;

public class AudioLanguageOptionsTests
{
    [Fact]
    public async Task Cli_InvalidLanguageDoesNotRunWork()
    {
        var command = CommandLineInvoker.GetRootCommand(_ => throw new Exception("Must not run"));
        Assert.NotEqual(0, await command.InvokeAsync(["BV1xx411c7mD", "--audio-language", "en,zh"]));
    }

    [Theory]
    [InlineData("tv")]
    [InlineData("app")]
    [InlineData("intl")]
    [InlineData("subtitle")]
    [InlineData("cover")]
    [InlineData("danmaku")]
    public async Task UnsupportedModes_RejectExplicitLanguageAtCliAndApiBoundaries(string mode)
    {
        var request = new ServeRequestOptions
        {
            Url = "BV1xx411c7mD", AudioLanguage = "en-US",
            UseTvApi = mode == "tv", UseAppApi = mode == "app", UseIntlApi = mode == "intl",
            SubOnly = mode == "subtitle", CoverOnly = mode == "cover", DanmakuOnly = mode == "danmaku"
        };

        Assert.NotNull(AudioLanguageSelection.ValidateOptions(request));
        await Assert.ThrowsAsync<ArgumentException>(() => Program.ExecuteWorkAsync(request,
            prepare: _ => throw new InvalidOperationException("Invalid options must not be prepared")));
        Assert.NotNull(new BBDownTApiServer().ValidateAndNormalizeServerRequest(request));

        request.AudioLanguage = null;
        Assert.Null(AudioLanguageSelection.ValidateOptions(request));
    }
}
