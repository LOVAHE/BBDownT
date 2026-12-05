using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using BBDownT.Core;

namespace BBDownT;

internal sealed class LineEditor
{
    private readonly List<string> elements = [];
    private char? pendingHighSurrogate;
    private int viewStart;

    internal LineEditor(string text = "")
    {
        Replace(text);
    }

    internal int Cursor { get; private set; }

    internal string Text => string.Concat(elements);

    internal bool IsEmpty => elements.Count == 0;

    internal int Length => elements.Count;

    internal void Replace(string text)
    {
        elements.Clear();
        var enumerator = StringInfo.GetTextElementEnumerator(text);
        while (enumerator.MoveNext()) elements.Add(enumerator.GetTextElement());
        Cursor = elements.Count;
        viewStart = 0;
        pendingHighSurrogate = null;
    }

    internal void Insert(char character)
    {
        if (char.IsHighSurrogate(character))
        {
            pendingHighSurrogate = character;
            return;
        }
        var text = char.IsLowSurrogate(character) && pendingHighSurrogate is { } high
            ? new string([high, character])
            : character.ToString();
        pendingHighSurrogate = null;
        if (IsCombining(text) && Cursor > 0)
        {
            elements[Cursor - 1] += text;
            return;
        }
        elements.Insert(Cursor, text);
        Cursor++;
    }

    internal void Left() => Cursor = Math.Max(0, Cursor - 1);

    internal void Right() => Cursor = Math.Min(elements.Count, Cursor + 1);

    internal void Home() => Cursor = 0;

    internal void End() => Cursor = elements.Count;

    internal void Backspace()
    {
        if (Cursor == 0) return;
        elements.RemoveAt(--Cursor);
    }

    internal void Delete()
    {
        if (Cursor < elements.Count) elements.RemoveAt(Cursor);
    }

    internal void DeleteToStart()
    {
        elements.RemoveRange(0, Cursor);
        Cursor = 0;
    }

    internal void DeleteToEnd() => elements.RemoveRange(Cursor, elements.Count - Cursor);

    internal (string Visible, int Caret) View(int width)
    {
        width = Math.Max(4, width);
        if (Cursor < viewStart) viewStart = Cursor;
        viewStart = Math.Min(viewStart, elements.Count);
        while (viewStart < Cursor && (viewStart > 0 ? 1 : 0) + Columns(viewStart, Cursor) > width - 1) viewStart++;
        if (viewStart > 0 && 1 + Columns(viewStart - 1, elements.Count) <= width)
            while (viewStart > 0 && (viewStart - 1 > 0 ? 1 : 0) + Columns(viewStart - 1, elements.Count) <= width) viewStart--;

        var prefix = viewStart > 0 ? "…" : "";
        var used = prefix.Length;
        var visible = new StringBuilder(prefix);
        var end = viewStart;
        while (end < elements.Count && used + Columns(end, end + 1) <= width)
        {
            used += Columns(end, end + 1);
            visible.Append(elements[end]);
            end++;
        }
        if (end < elements.Count)
        {
            while (end > Cursor && used + 1 > width)
            {
                end--;
                used -= Columns(end, end + 1);
            }
            visible.Clear().Append(prefix).Append(string.Concat(elements.Skip(viewStart).Take(end - viewStart))).Append('…');
        }
        return (visible.ToString(), prefix.Length + Columns(viewStart, Cursor));
    }

    private int Columns(int from, int to)
    {
        var total = 0;
        for (var i = from; i < to; i++) total += Logger.ProgressLine.GetDisplayWidth(elements[i].AsSpan());
        return total;
    }

    private static bool IsCombining(string text)
    {
        var category = CharUnicodeInfo.GetUnicodeCategory(text, 0);
        return category is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;
    }
}
