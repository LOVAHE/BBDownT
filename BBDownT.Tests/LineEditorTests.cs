namespace BBDownT.Tests;

public class LineEditorTests
{
    private static LineEditor Type(string text)
    {
        var editor = new LineEditor();
        foreach (var character in text) editor.Insert(character);
        return editor;
    }

    [Fact]
    public void InsertsAndDeletesAtTheCursor()
    {
        var editor = Type("1080P,720P");
        for (var i = 0; i < 4; i++) editor.Left();
        editor.Insert(' ');
        Assert.Equal("1080P, 720P", editor.Text);

        editor.Backspace();
        editor.Delete();
        Assert.Equal("1080P,20P", editor.Text);

        editor.Home();
        editor.Delete();
        editor.End();
        editor.Backspace();
        Assert.Equal("080P,20", editor.Text);
    }

    [Fact]
    public void ChineseAndEmojiMoveAsWholeCharacters()
    {
        var editor = Type("高码率😀");
        editor.Left();
        editor.Left();
        editor.Insert('-');

        Assert.Equal("高码-率😀", editor.Text);
        Assert.Equal(3, editor.Cursor);
    }

    [Fact]
    public void KillsToStartAndEnd()
    {
        var editor = Type("abcdef");
        editor.Left();
        editor.Left();
        editor.DeleteToEnd();
        Assert.Equal("abcd", editor.Text);

        editor.Left();
        editor.DeleteToStart();
        Assert.Equal("d", editor.Text);
        Assert.Equal(0, editor.Cursor);
    }

    [Fact]
    public void ViewFollowsTheCursorWithEllipses()
    {
        var editor = Type("0123456789abcdefghij");

        var (end, caretAtEnd) = editor.View(10);
        Assert.Equal("…bcdefghij", end);
        Assert.Equal(10, caretAtEnd);

        editor.Home();
        var (start, caretAtStart) = editor.View(10);
        Assert.Equal("012345678…", start);
        Assert.Equal(0, caretAtStart);
    }

    [Fact]
    public void ViewCountsWideCharactersAsTwoColumns()
    {
        var editor = Type("杜比视界杜比视界");
        editor.Home();
        editor.Right();
        editor.Right();

        var (visible, caret) = editor.View(9);

        Assert.Equal("杜比视界…", visible);
        Assert.Equal(4, caret);
    }
}
