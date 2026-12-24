using System.Text;

namespace BBDownT.Tests;

public class ConfigFileEditorTests
{
    private static string Temp(string text, bool bom = false)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, text, new UTF8Encoding(bom));
        return path;
    }

    [Fact]
    public void Get_ReadsSpaceEqualsAndNextLineForms()
    {
        var path = Temp("#注释\n--dfn-priority 1080P 高码率, 1080P 高清\n--work-dir=/data/bili\n--sponsor-server\nhttps://segments.example\n-aria2\n");
        try
        {
            var editor = ConfigFileEditor.Load(path);

            Assert.Equal("1080P 高码率, 1080P 高清", editor.Get(["--dfn-priority", "-q"]));
            Assert.Equal("/data/bili", editor.Get(["--work-dir"]));
            Assert.Equal("https://segments.example", editor.Get(["--sponsor-server"]));
            Assert.Equal("true", editor.Get(["--use-aria2c", "-aria2"], flag: true));
            Assert.Null(editor.Get(["--sponsor-action"]));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Set_ReplacesOnlyTheTargetOptionAndKeepsEverythingElse()
    {
        var path = Temp("--cookie SESSDATA=secret\r\n# keep me\r\n--sponsor-server\r\nhttps://old.example\r\n-e hevc\r\n", bom: true);
        try
        {
            var editor = ConfigFileEditor.Load(path);
            editor.Set(["--sponsor-server"], "https://new.example");
            editor.Set(["--encoding-priority", "-e"], null);
            editor.Set(["--use-aria2c", "-aria2"], "", flag: true);
            editor.Save();

            var bytes = File.ReadAllBytes(path);
            Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
            var text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            Assert.Equal("--cookie SESSDATA=secret\r\n# keep me\r\n--sponsor-server https://new.example\r\n--use-aria2c\r\n", text);
            Assert.False(File.Exists(path + ".tmp"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("--delay-per-page\n\n# seconds\n2\n", "--delay-per-page", false, "2", "\n# seconds\n")]
    [InlineData("--aria2c-args\n-x 16\n", "--aria2c-args", false, "-x 16", "")]
    [InlineData("--multi-thread\n# off\nfalse\n--skip-cover\n", "--multi-thread", true, "false", "# off\n--skip-cover\n")]
    [InlineData("--multi-thread\n--skip-cover\n", "--multi-thread", true, "true", "--skip-cover\n")]
    public void ValueOnALaterLine_IsReadLikeTheConfigParserAndRemovedWithItsOption(string text, string option, bool flag,
        string expected, string remaining)
    {
        var path = Temp(text);
        try
        {
            var command = CommandLineInvoker.GetRootCommand(_ => Task.CompletedTask);
            var args = new List<string> { "BV1xx411c7mD", "--config-file", path };
            var editor = ConfigFileEditor.Load(path);

            Assert.True(BBDownTConfigParser.HandleConfig(args, command));
            Assert.Contains(expected == "true" ? option : $"{option}={expected}", args);
            Assert.Equal(expected, editor.Get([option], flag));
            editor.Set([option], null, flag);
            editor.Save();
            Assert.Equal(remaining, File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Set_CreatesTheFileWhenMissing()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".config");
        try
        {
            var editor = ConfigFileEditor.Load(path);
            editor.Set(["--sponsor-action"], "cut");
            editor.Save();

            Assert.Equal("cut", ConfigFileEditor.Load(path).Get(["--sponsor-action"]));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void SavedConfig_IsAcceptedByTheConfigParser()
    {
        var path = Temp("--skip-ai\n");
        try
        {
            var editor = ConfigFileEditor.Load(path);
            editor.Set(["--sponsor-action"], "chapter");
            editor.Set(["--sponsor-categories"], "sponsor,outro");
            editor.Set(["--dfn-priority", "-q"], "1080P 高码率, 1080P 高清");
            editor.Save();
            var command = CommandLineInvoker.GetRootCommand(_ => Task.CompletedTask);
            var args = new List<string> { "BV1xx411c7mD", "--config-file", path };

            Assert.True(BBDownTConfigParser.HandleConfig(args, command));
            Assert.Contains("--sponsor-action=chapter", args);
            Assert.Contains("--dfn-priority=1080P 高码率, 1080P 高清", args);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
