using BBDownT.Core;

namespace BBDownT.Tests;

public class UiTextTests
{
    [Theory]
    [InlineData("zh_CN.UTF-8", true)]
    [InlineData("zh_TW", true)]
    [InlineData("en_US.UTF-8", false)]
    [InlineData("C", false)]
    public void IsChineseLocale_MatchesChineseLocalesOnly(string locale, bool expected)
    {
        Assert.Equal(expected, UiText.IsChineseLocale(locale));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("auto")]
    [InlineData("zh")]
    [InlineData("en")]
    [InlineData(" EN ")]
    public void Validate_AcceptsKnownValues(string? value)
    {
        Assert.Null(UiText.Validate(value));
    }

    [Theory]
    [InlineData("fr")]
    [InlineData("")]
    public void Validate_RejectsUnknownValues(string value)
    {
        Assert.NotNull(UiText.Validate(value));
    }

    [Fact]
    public void Apply_SwitchesLanguageForT()
    {
        var english = UiText.English;
        try
        {
            UiText.Apply("en");
            Assert.True(UiText.English);
            Assert.Equal("Show help", UiText.T("显示帮助", "Show help"));
            UiText.Apply("zh");
            Assert.False(UiText.English);
            Assert.Equal("显示帮助", UiText.T("显示帮助", "Show help"));
        }
        finally
        {
            UiText.English = english;
        }
    }

    [Theory]
    [InlineData(new[] { "BV1xx", "--ui-lang", "en" }, "en")]
    [InlineData(new[] { "--ui-lang=zh", "BV1xx" }, "zh")]
    [InlineData(new[] { "--ui-lang:zh", "BV1xx" }, "zh")]
    public void FindSetting_ReadsArguments(string[] args, string expected)
    {
        var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "BBDownT.config");
        Assert.Equal(expected, UiText.FindSetting(args, missing));
    }

    [Fact]
    public void FindSetting_ReturnsNullWithoutArgumentOrConfig()
    {
        var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "BBDownT.config");
        Assert.Null(UiText.FindSetting(["BV1xx"], missing));
    }

    [Fact]
    public void FindSetting_ReadsDefaultConfigFile()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var config = Path.Combine(dir.FullName, "BBDownT.config");
            File.WriteAllLines(config, ["# comment", "--debug", "--ui-lang en"]);
            Assert.Equal("en", UiText.FindSetting(["BV1xx"], config));
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public void FindSetting_ReadsExplicitConfigFile()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var defaultConfig = Path.Combine(dir.FullName, "BBDownT.config");
            var custom = Path.Combine(dir.FullName, "custom.config");
            File.WriteAllLines(defaultConfig, ["--ui-lang zh"]);
            File.WriteAllLines(custom, ["--ui-lang en"]);
            Assert.Equal("en", UiText.FindSetting(["BV1xx", "--config-file", custom], defaultConfig));
            Assert.Equal("en", UiText.FindSetting(["BV1xx", $"--config-file={custom}"], defaultConfig));
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public void FindSetting_ArgumentsOverrideConfig()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var config = Path.Combine(dir.FullName, "BBDownT.config");
            File.WriteAllLines(config, ["--ui-lang en"]);
            Assert.Equal("zh", UiText.FindSetting(["BV1xx", "--ui-lang", "zh"], config));
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public void FindSetting_SkipsBlankAndCommentLinesBeforeConfigValue()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "--ui-lang\n\n# note\nen\n");
            Assert.Equal("en", UiText.FindSetting(["BV1xx", "--config-file", path], path + ".missing"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void FindSetting_PrefersTheServerConfigOnlyWhenServing()
    {
        using var files = new MediaTestDirectory();
        var shared = files.Write("BBDownT.config", "--ui-lang zh\n");
        var server = files.Write("BBDownT.Server.config", "--ui-lang en\n");

        Assert.Equal("en", UiText.FindSetting(["serve"], shared, server));
        Assert.Equal("zh", UiText.FindSetting(["BV1xx"], shared, server));
        Assert.Equal("zh", UiText.FindSetting(["serve"], shared, server + ".missing"));
    }

    [Theory]
    [InlineData(new[] { "serve", "-l", "http://127.0.0.1:1" }, false)]
    [InlineData(new[] { "serve", "--ui-lang", "auto" }, false)]
    [InlineData(new[] { "serve", "--ui-lang", "en" }, true)]
    [InlineData(new[] { "BV1xx", "--ui-lang", "en" }, true)]
    public void ApplyForCommandLine_KeepsServerChineseUnlessEnglishIsChosen(string[] args, bool english)
    {
        var previous = UiText.English;
        try
        {
            var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "BBDownT.config");
            UiText.ApplyForCommandLine(args, missing);
            Assert.Equal(english, UiText.English);
        }
        finally
        {
            UiText.English = previous;
        }
    }
}
