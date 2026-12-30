using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Prisc.Config;
using Prisc.Drawing.Graphics;
using Prisc.Interop.Testing;
using Xunit;

namespace Prisc.Drawing.Tests;

public class SelectedTextNoteStyleRenderingTests
{
    [AvaloniaFact]
    public void PlainTextSelectedStyleChangesRenderedGlyphColorWithoutAddingBackground()
    {
        SettingsRoot.Current ??= new SettingsRoot();
        var canvas = new DrawingCanvas { Tool = ToolType.Text, KeepDrawingToolSelected = true };
        canvas.GraphicsList.Add(new GraphicFilledRectangle(Colors.White, new Rect(0, 0, 300, 180)));
        var text = new GraphicText(Colors.Transparent, 0, new Point(50, 40), 0, "Color")
        { Foreground = Colors.Red, FontSize = 40 };
        canvas.GraphicsList.Add(text);
        canvas.AddCommandToHistory(false);
        canvas.SetPanelSelection(text, false);
        canvas.ResyncToolSettings();
        Assert.Equal("Selection", canvas.SubjectType);

        (int Red, int Blue) CountInk()
        {
            using var bitmap = canvas.GraphicsList.DrawGraphicsToBitmap(null);
            var stride = bitmap.PixelSize.Width * 4;
            var bytes = new byte[bitmap.PixelSize.Height * stride];
            var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            try { bitmap.CopyPixels(new PixelRect(bitmap.PixelSize), pin.AddrOfPinnedObject(), bytes.Length, stride); }
            finally { pin.Free(); }
            int red = 0, blue = 0;
            for (int i = 0; i < bytes.Length; i += 4)
            {
                if (bytes[i + 2] > 170 && bytes[i] < 100 && bytes[i + 1] < 100) red++;
                if (bytes[i] > 170 && bytes[i + 2] < 100 && bytes[i + 1] < 100) blue++;
            }
            return (red, blue);
        }

        var before = CountInk();
        Assert.True(before.Red > 10);
        Assert.Equal(0, before.Blue);
        canvas.ObjectColor = Colors.Blue;
        Assert.Equal(Colors.Blue, text.Foreground);
        Assert.Equal(Colors.Transparent, text.ObjectColor);
        var after = CountInk();
        Assert.Equal(0, after.Red);
        Assert.True(after.Blue > 10);
    }

    [AvaloniaFact]
    public void NotePaperSelectedStyleRecolorsPixelsAndMaintainsAutomaticContrast()
    {
        InteropTestGate.Require();
        SettingsRoot.Current ??= new SettingsRoot();
        var canvas = new DrawingCanvas { Tool = ToolType.Pointer };
        canvas.GraphicsList.Add(new GraphicFilledRectangle(Colors.White, new Rect(0, 0, 400, 400)));
        var note = new GraphicStickyNote(Colors.LightYellow, new Point(200, 200), 1, 0, null, "Note");
        canvas.GraphicsList.Add(note);
        canvas.AddCommandToHistory(false);
        canvas.SetPanelSelection(note, false);
        canvas.ResyncToolSettings();
        Assert.True(canvas.SubjectSkill.HasFlag(Skill.Fill));
        Assert.False(canvas.SubjectSkill.HasFlag(Skill.Color));
        Color Sample()
        {
            using var bitmap = canvas.GraphicsList.DrawGraphicsToBitmap(null);
            var pixel = new byte[4];
            var pin = GCHandle.Alloc(pixel, GCHandleType.Pinned);
            try { bitmap.CopyPixels(new PixelRect(160, 160, 1, 1), pin.AddrOfPinnedObject(), 4, 4); }
            finally { pin.Free(); }
            return Color.FromArgb(pixel[3], pixel[2], pixel[1], pixel[0]); // BGRA
        }
        var original = Sample();
        Assert.True(original.R > 200 && original.G > 200, original.ToString());
        var oldInk = note.TextColor;
        canvas.ObjectFill = Colors.DarkBlue;
        Assert.Equal(Colors.DarkBlue, note.ObjectColor);
        Assert.NotEqual(oldInk, note.TextColor);
        Assert.Equal(GraphicStickyNote.GetInk(Colors.DarkBlue), note.TextColor);
        var recolored = Sample();
        Assert.True(recolored.B > recolored.R + 50 && recolored.B > recolored.G + 50, recolored.ToString());
        Assert.Equal(255, recolored.A);
        var restored = Assert.IsType<GraphicStickyNote>(Assert.Single(
            GraphicsSerializer.DeserializeFromUtf8Bytes(GraphicsSerializer.SerializeToUtf8Bytes([note]))));
        Assert.Equal(note.ObjectColor, restored.ObjectColor);
        Assert.Equal(note.TextColor, restored.TextColor);
        Assert.Equal(note.Body, restored.Body);
    }
}
