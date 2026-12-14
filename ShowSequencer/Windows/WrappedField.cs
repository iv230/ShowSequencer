using System;
using System.Numerics;
using System.Text;
using Dalamud.Bindings.ImGui;

namespace ShowSequencer.Windows;

internal sealed class WrappedField
{
    private readonly SoftWrap layout = new();
    private float width;
    private object font = 0;
    private bool active;
    private string initialSource = "";
    private string initialDisplay = "";
    private string? change;
    private static float Measure(string s) => ImGui.CalcTextSize(s).X;

    internal unsafe bool Draw(Message message)
    {
        var style=ImGui.GetStyle();
        width=Math.Max(20,ImGui.GetContentRegionAvail().X-2*style.FramePadding.X-style.ScrollbarSize-5);
        font=((nint)ImGui.GetFont().Handle,ImGui.GetFontSize());
        if (!active || layout.Source!=message.Text) layout.Layout(message.Text,width,font,Measure);
        if (!active) { initialSource=layout.Source; initialDisplay=layout.Display; }
        var display=layout.Display;
        change=null;
        var changed=ImGui.InputTextMultiline("##text",ref display,Math.Max(65536,Encoding.UTF8.GetByteCount(display)+1024),
            new Vector2(-1,ImGui.GetTextLineHeightWithSpacing()*3.5f),
            ImGuiInputTextFlags.CallbackAlways,Update);
        active=ImGui.IsItemActive();
        if (changed && !active && display==initialDisplay && message.Text!=initialSource)
            message.Text=initialSource;
        else if (change!=null) message.Text=change;
        else if (changed && display!=layout.Display)
        {
            // Deactivation or Escape can return a final buffer without a callback.
            var p=0;
            while (p<display.Length && p<layout.Display.Length && display[p]==layout.Display[p]) p++;
            message.Text=layout.Edit(display,p,out _);
            active=false;
        }
        else return false;
        return true;
    }

    private unsafe int Update(scoped ref ImGuiInputTextCallbackData data)
    {
        var bytes=new ReadOnlySpan<byte>(data.Buf,data.BufTextLen);
        var edited=Encoding.UTF8.GetString(bytes);
        var caret=Encoding.UTF8.GetCharCount(bytes[..data.CursorPos]);
        var anchor=layout.Raw(Encoding.UTF8.GetCharCount(bytes[..data.SelectionStart]));
        var extent=layout.Raw(Encoding.UTF8.GetCharCount(bytes[..data.SelectionEnd]));
        var raw=layout.Raw(caret);
        var original=layout.Source;
        var source=original;
        if (edited!=layout.Display)
        {
            source=layout.Edit(edited,caret,out raw);
            anchor=extent=raw;
        }
        layout.Layout(source,width,font,Measure);
        if (Encoding.UTF8.GetByteCount(layout.Display)>=data.BufSize)
        {
            layout.Layout(source,float.MaxValue,font,Measure);
        }
        if (source!=original) change=source;
        if (edited==layout.Display) return 0;
        var buffer=new Span<byte>(data.Buf,data.BufSize);
        data.BufTextLen=Encoding.UTF8.GetBytes(layout.Display.AsSpan(),buffer);
        buffer[data.BufTextLen]=0;
        data.BufDirty=1;
        data.CursorPos=Offset(raw);
        data.SelectionStart=Offset(anchor);
        data.SelectionEnd=Offset(extent);
        return 0;
    }

    private int Offset(int raw) => Encoding.UTF8.GetByteCount(layout.Display.AsSpan(0,
        Math.Clamp(layout.Visual(raw),0,layout.Display.Length)));
}
