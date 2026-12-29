using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Prisc.Config;
using Prisc.Drawing.Graphics;
using Xunit;

namespace Prisc.Drawing.Tests;

public class OverlayHybridGeometryTests
{
    static OverlayHybridGeometryTests() => SettingsRoot.Current ??= new SettingsRoot();

    private sealed class Fixture : IDisposable
    {
        public readonly DrawingCanvas Canvas;
        public readonly Window Window;
        public Fixture(bool locked, ToolType tool)
        {
            Canvas = new DrawingCanvas { IsOverlayMode = true, OverlaySelectionLockActive = locked,
                OverlayHybridGeometrySelection = locked, Tool = tool };
            Window = new Window { Width = 500, Height = 400, Content = Canvas };
            Window.Show();
            Dispatcher.UIThread.RunJobs();
        }
        private InputElement Source => Canvas.Children[0];
        private Point Root(Point p) => Canvas.TranslatePoint(p, Window) ?? p;
        public IPointer Down(Point p, KeyModifiers modifiers = KeyModifiers.None)
        {
            var pointer = new Pointer(42, PointerType.Mouse, true);
            Source.RaiseEvent(new PointerPressedEventArgs(Source, pointer, Window, Root(p), 0,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed),
                modifiers, 1));
            return pointer;
        }
        public void Move(IPointer pointer, Point p, bool down = true, KeyModifiers modifiers = KeyModifiers.None) =>
            Source.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, Source, pointer, Window, Root(p), 16,
                new PointerPointProperties(down ? RawInputModifiers.LeftMouseButton : RawInputModifiers.None,
                    PointerUpdateKind.Other), modifiers));
        public void Up(IPointer pointer, Point p, KeyModifiers modifiers = KeyModifiers.None) =>
            Source.RaiseEvent(new PointerReleasedEventArgs(Source, pointer, Window, Root(p), 32,
                new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased),
                modifiers, MouseButton.Left));
        public void Dispose() => Window.Close();
    }

    [AvaloniaFact]
    public void SkiaHybridHoverClickAndMoveExistingArrowWithoutCreatingAnother()
    {
        using var f = new Fixture(true, ToolType.Rectangle);
        var arrow = new GraphicArrow(Colors.Red, 3, new Point(45, 50), new Point(220, 90));
        f.Canvas.GraphicsList.Add(arrow);
        f.Canvas.AddCommandToHistory(false);
        var p = new Point(95, 50 + 40 * 50 / 175.0);
        f.Move(new Pointer(11, PointerType.Mouse, true), p, down: false);
        Assert.Same(arrow, f.Canvas.HoveredGraphic);
        var click = f.Down(p);
        f.Up(click, p);
        Assert.Same(arrow, Assert.Single(f.Canvas.GraphicsList.SelectedItems));
        int appended = 0;
        f.Canvas.HistoryAppended += (_, _) => appended++;
        var start = arrow.LineStart;
        var move = f.Down(p);
        f.Move(move, p + new Vector(30, 40));
        f.Up(move, p + new Vector(30, 40));
        Assert.Same(arrow, Assert.Single(f.Canvas.GraphicsList));
        Assert.Equal(start + new Vector(30, 40), arrow.LineStart);
        Assert.Equal(ToolType.Rectangle, f.Canvas.Tool);
        Assert.Equal(1, appended);
        f.Canvas.Undo();
        Assert.Equal(start, arrow.LineStart);
    }

    [AvaloniaFact]
    public void NormalSelectedHandleStillResizesInHybridWithoutCreatingArrow()
    {
        using var f = new Fixture(true, ToolType.Arrow);
        var rect = new GraphicRectangle(Colors.Red, 3, new Rect(30, 40, 100, 80));
        f.Canvas.GraphicsList.Add(rect);
        f.Canvas.AddCommandToHistory(false);
        var click = f.Down(new Point(80, 80));
        f.Up(click, new Point(80, 80));
        Assert.Same(rect, Assert.Single(f.Canvas.GraphicsList.SelectedItems));
        int appended = 0;
        f.Canvas.HistoryAppended += (_, _) => appended++;
        var p = f.Down(rect.UnrotatedBounds.BottomRight);
        f.Move(p, new Point(170, 150));
        f.Up(p, new Point(170, 150));
        Assert.Same(rect, Assert.Single(f.Canvas.GraphicsList));
        Assert.Equal(new Rect(30, 40, 140, 110), rect.UnrotatedBounds);
        Assert.Equal(ToolType.Arrow, f.Canvas.Tool);
        Assert.Equal(1, appended);
        f.Canvas.Undo();
        Assert.Equal(new Rect(30, 40, 100, 80), rect.UnrotatedBounds);
    }

    [AvaloniaFact]
    public void HybridWillNotSelectThroughAnIneligibleTopmostStrokeOrLockedBody()
    {
        using var f = new Fixture(true, ToolType.Rectangle);
        var lower = new GraphicRectangle(Colors.Red, 3, new Rect(30, 40, 200, 150));
        var stroke = new GraphicBrush(Colors.Blue, 6, new Point(60, 110), BrushInkStyle.Solid);
        stroke.AddSample(new Point(200, 110), 16, 0.1);
        stroke.EndStroke();
        var locked = new GraphicRectangle(Colors.Green, 3, new Rect(260, 80, 120, 80)) { Locked = true };
        f.Canvas.GraphicsList.Add(lower);
        f.Canvas.GraphicsList.Add(stroke);
        f.Canvas.GraphicsList.Add(locked);
        f.Canvas.AddCommandToHistory(false);
        Assert.True(stroke.Contains(new Point(125, 110)));
        f.Move(new Pointer(11, PointerType.Mouse, true), new Point(125, 110), down: false);
        Assert.Null(f.Canvas.HoveredGraphic); // not the covered lower rectangle
        var draw = f.Down(new Point(125, 110));
        f.Up(draw, new Point(180, 145)); // last endpoint is the actual release (no move event)
        Assert.Equal(4, f.Canvas.GraphicsList.Count);
        Assert.Equal(new Rect(125, 110, 55, 35),
            Assert.IsType<GraphicRectangle>(f.Canvas.GraphicsList.Last()).UnrotatedBounds);
        Assert.False(lower.IsSelected);
        Assert.False(stroke.IsSelected);
        Assert.Empty(f.Canvas.GraphicsList.SelectedItems);
        var fromLocked = f.Down(new Point(300, 120));
        f.Up(fromLocked, new Point(355, 180));
        Assert.Equal(5, f.Canvas.GraphicsList.Count);
        Assert.Equal(new Rect(260, 80, 120, 80), locked.UnrotatedBounds);
        Assert.False(locked.IsSelected);
    }

    [AvaloniaFact]
    public void UnlockedOverlayRetainsOriginalDrawOverExistingGeometry()
    {
        using var f = new Fixture(false, ToolType.Rectangle);
        var previous = new GraphicRectangle(Colors.Red, 3, new Rect(30, 40, 200, 150));
        f.Canvas.GraphicsList.Add(previous);
        f.Canvas.AddCommandToHistory(false);
        var draw = f.Down(new Point(100, 100));
        f.Up(draw, new Point(165, 135));
        Assert.Equal(2, f.Canvas.GraphicsList.Count);
        Assert.Equal(new Rect(100, 100, 65, 35), Assert.IsType<GraphicRectangle>(f.Canvas.GraphicsList.Last()).UnrotatedBounds);
        Assert.Empty(f.Canvas.GraphicsList.SelectedItems);
    }

    [AvaloniaFact]
    public void LossOfCapturedHybridMoveCommitsItOnceAndIgnoresTheStaleRelease()
    {
        using var f = new Fixture(true, ToolType.Rectangle);
        var rect = new GraphicRectangle(Colors.Red, 3, new Rect(30, 40, 100, 80));
        f.Canvas.GraphicsList.Add(rect);
        f.Canvas.AddCommandToHistory(false);
        int appended = 0;
        f.Canvas.HistoryAppended += (_, _) => appended++;
        var p = f.Down(new Point(80, 70));
        f.Move(p, new Point(100, 80));
        p.Capture(null);
        f.Up(p, new Point(220, 220));
        Assert.Equal(new Rect(50, 50, 100, 80), rect.UnrotatedBounds);
        Assert.Same(rect, Assert.Single(f.Canvas.GraphicsList));
        Assert.Equal(1, appended);
        f.Canvas.Undo();
        Assert.Equal(new Rect(30, 40, 100, 80), rect.UnrotatedBounds);
        var next = f.Down(new Point(240, 190));
        f.Up(next, new Point(360, 300));
        Assert.Equal(2, f.Canvas.GraphicsList.Count);
        Assert.Equal(2, appended);
    }
}
