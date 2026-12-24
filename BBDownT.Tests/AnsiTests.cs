namespace BBDownT.Tests;

public class AnsiTests
{
    [Theory]
    [InlineData("a[bold]b[red]c[/]d[/]e", "a\u001b[1mb\u001b[0m\u001b[1;38;5;9mc\u001b[0m\u001b[1md\u001b[0me")]
    [InlineData("[green]✓[/] [grey19]━[/]", "\u001b[38;5;2m✓\u001b[0m \u001b[38;5;236m━\u001b[0m")]
    [InlineData("[red][[1]][/]", "\u001b[38;5;9m[1]\u001b[0m")]
    public void TagsNestAndRestoreTheOuterStyle(string markup, string expected) =>
        Assert.Equal(expected, Ansi.Render(markup, 80, AnsiMode.TrueColor));

    [Theory]
    [InlineData("#fb7299", AnsiMode.TrueColor, "\u001b[38;2;251;114;153mx\u001b[0m")]
    [InlineData("#fb7299", AnsiMode.Indexed, "\u001b[38;5;204mx\u001b[0m")]
    [InlineData("#8a8a8a", AnsiMode.Indexed, "\u001b[38;5;245mx\u001b[0m")]
    [InlineData("#5a5a5a", AnsiMode.Indexed, "\u001b[38;5;240mx\u001b[0m")]
    [InlineData("#fb7299", AnsiMode.NoColor, "x")]
    [InlineData("red", AnsiMode.NoColor, "x")]
    [InlineData("bold", AnsiMode.NoColor, "\u001b[1mx\u001b[0m")]
    [InlineData("bold", AnsiMode.Plain, "x")]
    public void ColorsFollowTheTerminal(string tag, object mode, string expected) =>
        Assert.Equal(expected, Ansi.Render($"[{tag}]x[/]", 80, (AnsiMode)mode));

    [Theory]
    [InlineData("xterm-256color", "truecolor", false, AnsiMode.TrueColor)]
    [InlineData("xterm-256color", "24bit", false, AnsiMode.TrueColor)]
    [InlineData("xterm-256color", null, false, AnsiMode.Indexed)]
    [InlineData("linux", "", false, AnsiMode.Indexed)]
    [InlineData("xterm-256color", "truecolor", true, AnsiMode.NoColor)]
    [InlineData("dumb", "truecolor", false, AnsiMode.Plain)]
    [InlineData(null, null, false, AnsiMode.Plain)]
    public void ModeComesFromTheEnvironment(string? term, string? colorTerm, bool noColor, object expected) =>
        Assert.Equal((AnsiMode)expected, Ansi.ModeFor(term, colorTerm, noColor));

    [Theory]
    [InlineData("[unknown]x[/]", "[unknown]x")]
    [InlineData("a[", "a[")]
    [InlineData("a]b", "a]b")]
    [InlineData("[bold]x", "x")]
    [InlineData("x[/][/]", "x")]
    [InlineData("[]", "[]")]
    public void MalformedMarkupIsShownInsteadOfThrowing(string markup, string expected) =>
        Assert.Equal(expected, Ansi.Render(markup, 80, AnsiMode.Plain));

    [Theory]
    [InlineData("plain [x] ]] [[/] text")]
    [InlineData("[bold]")]
    public void EscapedTextIsShownAsWritten(string text) =>
        Assert.Equal(text, Ansi.Render(Ansi.Esc(text), 80, AnsiMode.TrueColor));

    [Theory]
    [InlineData("one two three", 8, "one two \nthree")]
    [InlineData("one two three", 7, "one two\nthree")]
    [InlineData("ab abcdefgh", 4, "ab \nabcd\nefgh")]
    [InlineData("视频标题", 5, "视频\n标题")]
    [InlineData("exact", 5, "exact")]
    public void LongLinesWrapAtTheTerminalWidth(string text, int width, string expected) =>
        Assert.Equal(expected, Ansi.Render(text, width, AnsiMode.Plain));

    [Theory]
    [InlineData("✓✗○●↓↑›❯·…–×", 12)]
    [InlineData("╭╮╰╯│─━╸▏", 9)]
    [InlineData("①★♪→", 4)]
    [InlineData("视频，（）", 10)]
    [InlineData("한글かな", 8)]
    [InlineData("🎉", 2)]
    [InlineData("⌚⭐✅", 6)]
    [InlineData("❤️", 2)]
    [InlineData("👍🏽", 2)]
    [InlineData("🇯🇵", 2)]
    [InlineData("👨‍💻", 2)]
    [InlineData("👨‍👩‍👧", 3)]
    [InlineData("e\u0301", 1)]
    [InlineData("\u200b", 0)]
    [InlineData("", 0)]
    public void WidthsMatchTheTerminal(string text, int expected) => Assert.Equal(expected, Ansi.Width(text));
}
