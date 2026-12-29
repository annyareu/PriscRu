using System;
using System.Linq;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Prisc.Config;
using Prisc.Drawing.Graphics;
using Xunit;

namespace Prisc.Drawing.Tests;

public class BrushShiftTests
{
    static BrushShiftTests() => SettingsRoot.Current ??= new SettingsRoot();

    // Routed events carry local sample coordinates, explicit times, a real captured pointer,
    // and repeatable key edges. In particular KeyUp is not accompanied by a fake mouse move.
    private sealed class Gesture : IDisposable
    {
        public readonly DrawingCanvas Canvas;
        public readonly Window Window;
        public readonly IPointer Pointer = new Pointer(42, PointerType.Mouse, true);
        private ulong _time = 100;
        private InputElement Source => Canvas.Children[0];
        private Point Root(Point p) => Canvas.TranslatePoint(p, Window) ?? p;
        public Gesture(ToolType tool, BrushInkStyle style = BrushInkStyle.Solid, bool overlay = false)
        {
            Canvas = new DrawingCanvas { IsOverlayMode = overlay, KeepDrawingToolSelected = true, Tool = tool,
                NewBrushStyle = style, LineWidth = 2, ObjectColor = Color.FromRgb(20, 40, 100) };
            Window = new Window { Width = 400, Height = 300, Content = Canvas };
            Window.Show();
        }
        public void Down(Point p, bool shift = false) => Source.RaiseEvent(new PointerPressedEventArgs(Source, Pointer,
            Window, Root(p), _time += 16, new PointerPointProperties(RawInputModifiers.LeftMouseButton,
            PointerUpdateKind.LeftButtonPressed), shift ? KeyModifiers.Shift : 0, 1));
        public void Move(Point p, bool shift = false) => Source.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent,
            Source, Pointer, Window, Root(p), _time += 16, new PointerPointProperties(RawInputModifiers.LeftMouseButton,
            PointerUpdateKind.Other), shift ? KeyModifiers.Shift : 0));
        public void Up(Point p, bool shift = false) => Source.RaiseEvent(new PointerReleasedEventArgs(Source, Pointer, Window,
            Root(p), _time += 16, new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased),
            shift ? KeyModifiers.Shift : 0, MouseButton.Left));
        public void KeyEdge(bool down, Key key = Key.LeftShift, bool otherHeld = false) =>
            Canvas.RaiseEvent(new KeyEventArgs { RoutedEvent = down ? InputElement.KeyDownEvent : InputElement.KeyUpEvent,
                Source = Canvas, Key = key, KeyModifiers = down || otherHeld ? KeyModifiers.Shift : 0 });
        public GraphicBrush Stroke => Assert.IsAssignableFrom<GraphicBrush>(Assert.Single(Canvas.GraphicsList));
        public void Dispose() => Window.Close();
    }

    private static byte[] Pixels(GraphicBrush g)
    {
        const int width = 300, height = 220;
        using var bitmap = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
        using (var ctx = bitmap.CreateDrawingContext())
        {
            ctx.FillRectangle(Brushes.White, new Rect(0, 0, width, height));
            g.DrawObject(ctx); // actual Skia ink, including chisel blending
        }
        var result = new byte[width * height * 4];
        var pinned = GCHandle.Alloc(result, GCHandleType.Pinned);
        try { bitmap.CopyPixels(new PixelRect(bitmap.PixelSize), pinned.AddrOfPinnedObject(), result.Length, width * 4); }
        finally { pinned.Free(); }
        return result;
    }

    private static void EqualPoint(Point a, Point b)
    {
        Assert.Equal(a.X, b.X, 6);
        Assert.Equal(a.Y, b.Y, 6);
    }

    [AvaloniaTheory]
    [InlineData(ToolType.Brush, BrushInkStyle.Solid, false)]
    [InlineData(ToolType.Brush, BrushInkStyle.Artistic, false)]
    [InlineData(ToolType.Highlighter, BrushInkStyle.Artistic, false)]
    [InlineData(ToolType.Brush, BrushInkStyle.Solid, true)]
    public void SteerOneStraightTipThenLift_MatchesPixelsOnReloadAndRedo(ToolType tool, BrushInkStyle style, bool overlay)
    {
        using var f = new Gesture(tool, style, overlay);
        var a = new Point(50, 50);
        f.Down(a, true);
        f.Move(new Point(55, 152), true); // near vertical
        var g = f.Stroke;
        var vertical = Pixels(g);
        Assert.True(g.Contains(new Point(50, 115)));
        f.KeyEdge(true); // repeat must not start another interval
        f.Move(new Point(146, 55), true); // near horizontal
        Assert.False(g.Contains(new Point(50, 115)));
        Assert.True(g.Contains(new Point(115, 50)));
        Assert.False(vertical.SequenceEqual(Pixels(g)));
        f.Move(a, true); // rewind all the way to a dot, without leaving the previous line
        Assert.Equal(1, g.SampleCount);
        Assert.False(g.Contains(new Point(115, 50)));
        var end = new Point(200, 89); // nearest 15 degrees
        f.Move(end, true);
        var live = Pixels(g);
        Assert.Contains(live, value => value < 220);
        EqualPoint(g.Origin, a);
        var tip = g.GetSamples()[^1];
        Assert.Equal(15, Math.Atan2(tip.P.Y, tip.P.X) * 180 / Math.PI, 6);
        Assert.Equal(2, g.SampleCount);
        f.Up(end, true);
        Assert.Equal(2, g.Samples.Length);
        Assert.True(g.Samples[^1].StraightEnd);
        Assert.Equal(live, Pixels(g));
        var payload = GraphicsSerializer.SerializeToUtf8Bytes(new GraphicBase[] { g });
        var restored = (GraphicBrush)Assert.Single(GraphicsSerializer.DeserializeFromUtf8Bytes(payload));
        Assert.Equal(g.GetType(), restored.GetType());
        Assert.Equal(g.Samples, restored.Samples);
        Assert.Equal(live, Pixels(restored));
        f.Canvas.Undo();
        Assert.Empty(f.Canvas.GraphicsList);
        Assert.False(f.Canvas.CommandUndo.CanExecute(null));
        f.Canvas.Redo();
        Assert.Equal(live, Pixels(f.Stroke));
        Assert.Equal(tool, f.Canvas.Tool);
    }

    [AvaloniaTheory]
    [InlineData(ToolType.Brush, BrushInkStyle.Solid)]
    [InlineData(ToolType.Brush, BrushInkStyle.Artistic)]
    [InlineData(ToolType.Highlighter, BrushInkStyle.Artistic)]
    public void ShiftMidStroke_PreservesPrefix_ReanchorsAfterRelease_AndNoRawPointerSpur(ToolType tool, BrushInkStyle style)
    {
        using var f = new Gesture(tool, style);
        f.Down(new Point(30, 30));
        for (int i = 1; i <= 85; i++) f.Move(new Point(30 + i, 30 + 9 * Math.Sin(i * 0.096)));
        var g = f.Stroke;
        var prefix = g.GetSamples().ToArray();
        var a = g.Origin + prefix[^1].P;
        var raw = a + new Point(130, 13);
        f.KeyEdge(true, Key.RightShift);
        f.Move(raw, true);
        var live = Pixels(g);
        var tip = g.GetSamples()[^1];
        EqualPoint(tip.P, prefix[^1].P + new Point(130, 0));
        Assert.Equal(prefix, g.GetSamples()[..^1].ToArray());
        var cached = g.GetOutline();
        var next = a + new Point(130, 34);
        f.Move(next, true);
        Assert.Same(cached, g.GetOutline()); // don't re-tessellate the settled prefix while aiming
        Assert.False(live.SequenceEqual(Pixels(g)));
        f.Move(raw, true);
        f.KeyEdge(false, Key.LeftShift, otherHeld: true); // other Shift still held
        f.KeyEdge(true, Key.RightShift);
        Assert.Equal(prefix.Length + 1, g.SampleCount);
        f.KeyEdge(false, Key.RightShift);
        f.Move(raw); // hardware can send a stationary sample on the key edge
        Assert.Equal(prefix.Length + 1, g.SampleCount);
        var last = g.GetSamples()[^1];
        EqualPoint(last.P, tip.P);
        f.Move(raw + new Point(1, 0));
        var resumed = g.GetSamples()[^1].P;
        Assert.InRange(GraphicLine.Distance(resumed, tip.P), 0.5, 1.6); // not a 13px spur
        var raw2 = raw + new Point(3, 0);
        f.Move(raw2);
        var frozen = g.GetSamples().ToArray();
        f.KeyEdge(true);
        var up = raw2 + new Point(2, 60);
        f.Move(up, true);
        var rendered = Pixels(g);
        EqualPoint(g.GetSamples()[^1].P, frozen[^1].P + new Point(0, 60));
        f.KeyEdge(false);
        f.Up(up);
        Assert.Equal(frozen, g.Samples[..^1]);
        Assert.Equal(2, g.Samples.Count(s => s.StraightEnd));
        Assert.Equal(rendered, Pixels(g));
        var restored = (GraphicBrush)Assert.Single(GraphicsSerializer.DeserializeFromUtf8Bytes(
            GraphicsSerializer.SerializeToUtf8Bytes(new GraphicBase[] { g })));
        Assert.Equal(rendered, Pixels(restored));
    }

    [AvaloniaTheory]
    [InlineData(ToolType.Brush)]
    [InlineData(ToolType.Highlighter)]
    public void ReleaseAtNewAngleBeforeTheNextPaint_FreezesTheLastEndpoint(ToolType tool)
    {
        using var f = new Gesture(tool);
        var a = new Point(140, 110);
        f.Down(a, true);
        f.Move(new Point(230, 115), true);
        Assert.True(f.Stroke.Contains(new Point(200, 110))); // warm the previous tip's outline
        f.Up(new Point(72, 44), true); // no paint between this actual final sample and EndStroke
        var g = f.Stroke;
        Assert.Equal(-135, Math.Atan2(g.Samples[^1].P.Y, g.Samples[^1].P.X) * 180 / Math.PI, 6);
        Assert.False(g.Contains(new Point(200, 110)));
        Assert.True(g.Contains(new Point(100, 70)));
        var cold = (GraphicBrush)Assert.Single(GraphicsSerializer.DeserializeFromUtf8Bytes(
            GraphicsSerializer.SerializeToUtf8Bytes(new GraphicBase[] { g })));
        Assert.Equal(Pixels(cold), Pixels(g));
    }

    [AvaloniaTheory]
    [InlineData(false, ToolType.Brush)]
    [InlineData(true, ToolType.Highlighter)]
    public void AbortAndCaptureLossAreAtomicAndNextFreehandIsUnchanged(bool captureLost, ToolType tool)
    {
        using var f = new Gesture(tool);
        var a = new Point(20, 20);
        f.Down(a, true);
        f.Move(new Point(155, 40), true);
        Assert.True(f.Canvas.IsMouseCaptured);
        if (captureLost) f.Pointer.Capture(null);
        else f.Canvas.CancelCurrentOperation();
        Assert.Empty(f.Canvas.GraphicsList);
        Assert.False(f.Canvas.CommandUndo.CanExecute(null));
        f.Up(new Point(155, 40));
        f.Canvas.Tool = tool;
        f.Down(a);
        f.Move(new Point(61, 58)); f.Move(new Point(84, 79)); f.Up(new Point(88, 85));
        var samples = f.Stroke.Samples;
        Assert.Equal(new[]{ new GraphicBrush.Sample(default,0), new(new Point(41,38),16),
            new(new Point(64,59),32), new(new Point(68,65),48) },samples);
        Assert.DoesNotContain("StraightEnd", System.Text.Encoding.UTF8.GetString(
            GraphicsSerializer.SerializeToUtf8Bytes(new GraphicBase[]{ f.Stroke })));
    }
}
