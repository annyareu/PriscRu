using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Prisc.Config;
using Prisc.Drawing.Graphics;
using Prisc.Drawing.Rendering;
using Prisc.Interop.Testing;
using Xunit;

namespace Prisc.Drawing.Tests;

public class NotePaperResizeTests
{
    static NotePaperResizeTests() => SettingsRoot.Current ??= new SettingsRoot();
    private static readonly DpiScale Dpi = new(1, 1);
    private static GraphicStickyNote Note(string text = "Hi", int look = 0) =>
        new GraphicStickyNote(Colors.LightYellow, new Point(200, 200), 1, look, null, text);
    private static double Width(GraphicStickyNote n) => n.Right - n.Left;
    private static double Height(GraphicStickyNote n) => n.Bottom - n.Top;
    private static Point Handle(GraphicStickyNote n, int handle) => n.ApplyRotation(n.GetHandle(handle, Dpi));
    private static int Opposite(int handle) => handle switch
    {
        2 => 3, 3 => 2, 8 => 9, 9 => 8, 4 => 6, 5 => 7, 6 => 4, 7 => 5,
        _ => throw new ArgumentOutOfRangeException(nameof(handle)),
    };
    private static void EqualPoint(Point a, Point b)
    {
        Assert.Equal(a.X, b.X, 6); Assert.Equal(a.Y, b.Y, 6);
    }
    private static void Fits(GraphicStickyNote n)
    {
        var b = n.TextRect;
        const double eps = 1e-6;
        Assert.True(b.Left >= n.Left - eps && b.Top >= n.Top - eps);
        Assert.True(b.Right <= n.Right + eps && b.Bottom <= n.Bottom + eps);
        if (n.LiftStyle == 5)
            Assert.True(b.Bottom <= n.Bottom - 0.14 * Math.Min(Width(n), Height(n)) + eps,
                $"text {b} meets paper fold {n.UnrotatedBounds}");
        // Independently check the same Avalonia glyph layout can fit in the reserved column.
        var face = new Typeface(FontUtil.CreateSafe(n.FontName), n.FontStyle, n.FontWeight, n.FontStretch);
        var text = new FormattedText(n.Body, System.Globalization.CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight, face, n.FittedFontSize, Brushes.Black)
        {
            TextAlignment = TextAlignment.Center, Trimming = TextTrimming.None, MaxTextWidth = b.Width,
        };
        Assert.True(text.Width <= b.Width + eps, $"layout width {text.Width} exceeds {b.Width}");
        Assert.True(text.Height <= b.Height + eps);
    }

    private sealed class Gesture : IDisposable
    {
        public readonly DrawingCanvas Canvas;
        public readonly Window Window;
        private IPointer _pointer;
        public Gesture(GraphicStickyNote n, bool sticky = false)
        {
            Canvas = new DrawingCanvas { KeepDrawingToolSelected = true, Tool = ToolType.None };
            Canvas.GraphicsList.Add(n);
            Canvas.AddCommandToHistory(false);
            Canvas.Tool = sticky ? ToolType.StickyNote : ToolType.Pointer;
            n.IsSelected = true;
            Window = new Window { Width = 900, Height = 750, Content = Canvas };
            Window.Show();
            Dispatcher.UIThread.RunJobs();
        }
        private InputElement Source => Canvas.Children[0];
        private Point Root(Point p) => Canvas.TranslatePoint(p, Window) ?? p;
        public void Down(Point p)
        {
            _pointer = new Pointer(42, PointerType.Mouse, true);
            Source.RaiseEvent(new PointerPressedEventArgs(Source, _pointer, Window, Root(p), 0,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed),
                KeyModifiers.None, 1));
        }
        public void Move(Point p) => Source.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent,
            Source, _pointer, Window, Root(p), 16,
            new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other), KeyModifiers.None));
        public void Up(Point p) => Source.RaiseEvent(new PointerReleasedEventArgs(Source, _pointer, Window, Root(p), 32,
            new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased),
            KeyModifiers.None, MouseButton.Left));
        public void LoseCapture() => _pointer.Capture(null);
        public void Dispose() => Window.Close();
    }

    [AvaloniaTheory]
    [InlineData(2, 90, 37, 0, false)]
    [InlineData(3, -64, -21, 5, true)]
    [InlineData(8, 145, 75, 6, false)]
    [InlineData(9, -80, 29, 5, true)]
    public void RoutedFourEdges_ResizeOneAxisOnly_WithRotationAndUndo(int handle, int by, int tilt, int look, bool sticky)
    {
        var n = Note(look: look);
        n.Angle = tilt;
        using var g = new Gesture(n, sticky);
        var anchor = Handle(n, Opposite(handle));
        var grab = Handle(n, handle);
        var d = new Vector(grab.X - anchor.X, grab.Y - anchor.Y);
        var axis = d / d.Length;
        var press = grab + new Vector(1, -1); // click in the tracker, not exactly its centre
        var target = press + axis * by + new Vector(-axis.Y, axis.X) * 8;
        var startFont = n.FittedFontSize;
        var startSize = n.PaperSize;
        int commits = 0;
        g.Canvas.HistoryAppended += (_, _) => commits++;
        Assert.Equal(handle, n.MakeHitTest(press, Dpi));
        g.Down(press);
        g.Move(press + axis * (by * 0.5));
        g.Up(target); // actual release point differs from the last move


        Assert.Equal(startSize.Width + (handle is 2 or 3 ? by : 0), Width(n), 6);
        Assert.Equal(startSize.Height + (handle is 8 or 9 ? by : 0), Height(n), 6);
        Assert.Equal(startFont, n.FittedFontSize, 6);
        Assert.Equal(tilt, n.Angle);
        Assert.Equal(1, n.Scale);
        EqualPoint(anchor, Handle(n, Opposite(handle)));
        Fits(n);
        Assert.Equal(1, commits);
        Assert.Equal(sticky ? ToolType.StickyNote : ToolType.Pointer, g.Canvas.Tool);
        var finalSize = n.PaperSize;
        g.Canvas.Undo();
        var undone = Assert.IsType<GraphicStickyNote>(Assert.Single(g.Canvas.GraphicsList));
        Assert.Equal(startSize.Width, Width(undone), 6);
        Assert.Equal(startSize.Height, Height(undone), 6);
        Assert.Equal(startFont, undone.FittedFontSize);
        g.Canvas.Redo();
        var redone = Assert.IsType<GraphicStickyNote>(Assert.Single(g.Canvas.GraphicsList));
        Assert.Equal(finalSize.Width, Width(redone), 6);
        Assert.Equal(finalSize.Height, Height(redone), 6);
        EqualPoint(anchor, Handle(redone, Opposite(handle)));
        Assert.Equal(startFont, redone.FittedFontSize);
        Fits(redone);
    }

    [AvaloniaFact]
    public void ReturnToStartingSize_RetainsAutomaticSquareAndOriginalFontFit()
    {
        var n = Note("Remember to check the logs on the staging server before lunch");
        var font = n.FittedFontSize;
        using var g = new Gesture(n);
        var before = GraphicsSerializer.SerializeToUtf8Bytes(new GraphicBase[] { n });
        var grab = Handle(n, 2);
        g.Down(grab);
        g.Move(grab + new Vector(220, 0));
        Assert.Equal(font, n.FittedFontSize, 6);
        g.Move(grab);
        g.Up(grab); // no phantom manual-mode conversion
        Assert.Equal(before, GraphicsSerializer.SerializeToUtf8Bytes(new GraphicBase[] { n }));
        n.Body = "Short";
        Assert.Equal(27, n.FittedFontSize, 6); // still auto fit
        Assert.Equal(162, Width(n), 6);
        Assert.Equal(162, Height(n), 6);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void CaptureLossRetainsOnlyOneUndoableSideEdit(bool sticky)
    {
        var n = Note();
        using var g = new Gesture(n, sticky);
        int commits = 0;
        g.Canvas.HistoryAppended += (_, _) => commits++;
        var grab = Handle(n, 2);
        g.Down(grab);
        g.Move(grab + new Vector(50, 0));
        Assert.Equal(212, Width(n), 6);
        g.LoseCapture();
        g.Up(grab + new Vector(100, 0)); // stale physical release may not apply a second resize
        Assert.Equal(212, Width(n), 6);
        Assert.Equal(1, commits);
        g.Canvas.Undo();
        var undone = Assert.IsType<GraphicStickyNote>(Assert.Single(g.Canvas.GraphicsList));
        Assert.Equal(162, Width(undone), 6);
        Assert.Equal(162, Height(undone), 6);
        // The baseline itself was the note-creation command. Only that one remains.
        g.Canvas.Undo();
        Assert.Empty(g.Canvas.GraphicsList);
        Assert.False(g.Canvas.CommandUndo.CanExecute(null));
    }

    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(5)]
    [InlineData(6)]
    public void NarrowAndShortLimitsNeverClipTextOrChangeFont(int look)
    {
        var n = Note("WWWWWWWWWWWWWWWWWWWWWW\nСтрока текста", look);
        var font = n.FittedFontSize;
        // First make the note tall; then squeeze it to the narrowest permitted column.
        n.MoveHandleTo(Handle(n, 9) + new Vector(0, 330), 9);
        var tall = Height(n);
        n.MoveHandleTo(Handle(n, 2) + new Vector(-500, 0), 2);
        Assert.True(Width(n) < 162);
        Assert.Equal(tall, Height(n), 6);
        Assert.Equal(font, n.FittedFontSize, 6);
        Fits(n);
        var narrow = Width(n);
        n.MoveHandleTo(Handle(n, 9) - new Vector(0, 600), 9);
        Assert.Equal(narrow, Width(n), 6);
        Assert.True(Height(n) < tall);
        Assert.Equal(font, n.FittedFontSize, 6);
        Fits(n);
        // Typing after a manual resize is allowed to grow the paper, but not shrink its font.
        var small = Height(n);
        n.Body += "\n" + String.Join(" ", Enumerable.Repeat("новая строка", 18));
        Assert.True(Height(n) > small);
        Assert.Equal(font, n.FittedFontSize, 6);
        Fits(n);
    }

    [AvaloniaFact]
    public void ManualNoteCanReturnToSquareAndTheActualEditorKeepsItsFittedFont()
    {
        var n = Note("Hi", 5);
        n.MoveHandleTo(Handle(n, 2) + new Vector(50, 0), 2);
        n.MoveHandleTo(Handle(n, 9) + new Vector(0, 50), 9);
        Assert.Equal(212, Width(n), 6);
        Assert.Equal(212, Height(n), 6);
        var font = n.FittedFontSize;
        using var g = new Gesture(n);
        g.Canvas.ToolText.CreateTextBox(n, g.Canvas, false);
        var editor = Assert.Single(g.Canvas.Children.OfType<TextBox>());
        editor.Text = String.Join(" ", Enumerable.Repeat("Добавление текста", 20));
        Dispatcher.UIThread.RunJobs();
        g.Window.UpdateLayout();
        Assert.Equal(font, editor.FontSize, 6);
        Assert.Equal(font, n.FittedFontSize, 6);
        Assert.Equal(212, Width(n), 6);
        Assert.True(Height(n) > 212);
        Assert.Equal(n.TextRect.Width, editor.Width, 6);
        Fits(n);
        g.Canvas.CommitTextEdit();
        Assert.Contains("Добавление", n.Body);
    }

    private static byte[] Draw(GraphicStickyNote n)
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize(550, 550), new Vector(96, 96));
        using (var ctx = bitmap.CreateDrawingContext()) n.DrawObject(ctx); // real paper, ink, folds and shadows
        var pixels = new byte[550 * 550 * 4];
        var pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try { bitmap.CopyPixels(new PixelRect(bitmap.PixelSize), pin.AddrOfPinnedObject(), pixels.Length, 550 * 4); }
        finally { pin.Free(); }
        return pixels;
    }

    [AvaloniaTheory]
    [InlineData(5, true)]
    [InlineData(6, false)]
    public void RectangleRendersAndReloadsThenCornerScalesPaperAndFont(int look, bool wide)
    {
        InteropTestGate.Require();
        var n = Note("Текст", look);
        if (wide)
        {
            n.MoveHandleTo(Handle(n, 2) + new Vector(190, 0), 2);
            n.MoveHandleTo(Handle(n, 9) - new Vector(0, 70), 9);
        }
        else
        {
            n.MoveHandleTo(Handle(n, 9) + new Vector(0, 180), 9);
            n.MoveHandleTo(Handle(n, 2) - new Vector(65, 0), 2);
        }
        n.Move(30 - n.Left, 30 - n.Top);
        Assert.True(wide ? Width(n) > 3 * Height(n) : Height(n) > 3 * Width(n));
        Fits(n);
        var pixels = Draw(n);
        byte Alpha(double x, double y) => pixels[((int)y * 550 + (int)x) * 4 + 3];
        Assert.Equal(255, Alpha(n.Right - 8, n.Top + 8)); // opaque paper at the far horizontal edge
        Assert.Equal(255, Alpha(n.Left + 8, n.Bottom - 20)); // and the actual bottom of the tall paper
        Assert.NotEqual(255, Alpha(n.Right + 10, n.Top + 8)); // not a square body
        Assert.NotEqual(255, Alpha(n.Left + 8, n.Bottom + 10));
        var r = Assert.IsType<GraphicStickyNote>(Assert.Single(GraphicsSerializer.DeserializeFromUtf8Bytes(
            GraphicsSerializer.SerializeToUtf8Bytes(new GraphicBase[] { n }))));
        Assert.Equal(pixels, Draw(r));
        r.Angle = 18;
        var w = Width(r); var h = Height(r); var font = r.FittedFontSize;
        var anchor = Handle(r, 4); var corner = Handle(r, 6);
        r.MoveHandleTo(anchor + (corner - anchor) * 1.5, 6);
        Assert.Equal(w * 1.5, Width(r), 6);
        Assert.Equal(h * 1.5, Height(r), 6);
        Assert.Equal(font * 1.5, r.FittedFontSize, 6);
        EqualPoint(anchor, Handle(r, 4));
        Fits(r);
    }

    [AvaloniaFact]
    public void LegacyJsonWithNoManualFieldsKeepsTheOldSquareFitAndRenderer()
    {
        InteropTestGate.Require();
        var n = Note("Legacy note", 5);
        var pixels = Draw(n);
        var json = JsonNode.Parse(GraphicsSerializer.SerializeToUtf8Bytes(new GraphicBase[] { n }))!.AsArray();
        foreach (var name in new[] { "manualWidth", "manualHeight", "manualFont" })
            Assert.True(json[0]!.AsObject().Remove(name));
        var r = Assert.IsType<GraphicStickyNote>(Assert.Single(GraphicsSerializer.DeserializeFromUtf8Bytes(
            Encoding.UTF8.GetBytes(json.ToJsonString()))));
        r.Normalize();
        Assert.Equal(162, Width(r), 6); Assert.Equal(162, Height(r), 6);
        Assert.Equal(n.FittedFontSize, r.FittedFontSize);
        Assert.Equal(pixels, Draw(r));
        r.Scale = 2;
        Assert.Equal(324, Width(r), 6); Assert.Equal(324, Height(r), 6);
    }
}
