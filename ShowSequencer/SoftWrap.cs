using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ShowSequencer;

internal sealed class SoftWrap
{
    internal string Source = "";
    internal string Display = "";
    private readonly List<int> breaks = new();
    private readonly Dictionary<string,float> widths = new();
    private float width;
    private object? fontKey;

    internal void Layout(string source, float available, object font, Func<string,float> measure)
    {
        if (!Equals(fontKey,font)) { widths.Clear(); fontKey=font; }
        else if (Source == source && width == available) return;
        width = available;
        Source = source;
        breaks.Clear();
        var result = new StringBuilder();
        var start = 0;
        var word = -1;
        float used = 0, afterSpace = 0;
        var elements = StringInfo.GetTextElementEnumerator(source);
        while (elements.MoveNext())
        {
            var i = elements.ElementIndex;
            var glyph = elements.GetTextElement();
            if (glyph.Contains('\n') || glyph == "\r")
            {
                result.Append(source,start,i + glyph.Length - start);
                start = i + glyph.Length;
                used = afterSpace = 0;
                word = -1;
                continue;
            }
            if (!widths.TryGetValue(glyph,out var size)) widths[glyph] = size = measure(glyph);
            if (used + size > width && i > start)
            {
                var cut = word > start ? word : i;
                result.Append(source,start,cut-start);
                breaks.Add(result.Length);
                result.Append('\n');
                start = cut;
                used = cut == i ? 0 : afterSpace;
                word = -1;
                if (used + size > width && i > start)
                {
                    result.Append(source,start,i-start);
                    breaks.Add(result.Length);
                    result.Append('\n');
                    start=i;
                    used=0;
                }
            }
            used += size;
            afterSpace += size;
            if (glyph is " " or "\t" or "-") { word=i+glyph.Length; afterSpace=0; }
        }
        Display=result.Append(source,start,source.Length-start).ToString();
    }

    // ImGui reports cursor offsets in UTF-8 bytes. Keep synthetic breaks out
    // of the model, including when a selection crosses several visual lines.
    internal int Raw(int pos)
    {
        var n=0;
        foreach (var b in breaks) { if (b>=pos) break; n++; }
        return pos-n;
    }

    internal int Visual(int pos)
    {
        foreach (var b in breaks) { if (b>pos) break; pos++; }
        return pos;
    }

    internal string Edit(string edited, int caret, out int newCaret)
    {
        var left=0;
        while (left<caret && left<Display.Length && left<edited.Length && Display[left]==edited[left]) left++;
        var end=Display.Length;
        var tail=edited.Length;
        while (end>left && tail>caret && tail>left && Display[end-1]==edited[tail-1]) { end--; tail--; }
        var a=Raw(left);
        var b=Raw(end);
        if (a==b && end>left && tail==left)
        {
            // Backspace at a soft line boundary removes the preceding grapheme.
            if (a>0) a=StringInfo.ParseCombiningCharacters(Source[..a])[^1];
        }
        newCaret=a+Math.Clamp(caret-left,0,tail-left);
        return Source[..a]+edited[left..tail]+Source[b..];
    }
}
