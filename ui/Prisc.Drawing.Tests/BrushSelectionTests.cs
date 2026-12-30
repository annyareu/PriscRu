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

public sealed class BrushSelectionTests
{
    static BrushSelectionTests() => SettingsRoot.Current ??= new SettingsRoot();

    private sealed class Scene : IDisposable
    {
        public readonly DrawingCanvas Canvas;
        public readonly Window Window;
        public readonly SavedToolSettings Defaults;
        private readonly IPointer _pointer = new Pointer(42, PointerType.Mouse, true);
        private ulong _time;
        private InputElement Source => Canvas.Children[0];
        private Point Root(Point p) => Canvas.TranslatePoint(p, Window) ?? p;
        public Scene(ToolType tool = ToolType.Brush, bool overlay = false)
        {
            Defaults = SavedToolSettings.CreateDefault(tool);
            Defaults.ObjectColor = Colors.Red;
            Defaults.LineWidth = 4;
            Canvas = new DrawingCanvas { ToolSettingsResolver = _ => Defaults, IsOverlayMode = overlay,
                KeepDrawingToolSelected = true, Tool = tool };
            Window = new Window { Width = 600, Height = 400, Content = Canvas };
            Window.Show();
        }
        public void Down(Point p, KeyModifiers modifiers = 0) => Source.RaiseEvent(new PointerPressedEventArgs(
            Source, _pointer, Window, Root(p), _time += 16,
            new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), modifiers, 1));
        public void Move(Point p, KeyModifiers modifiers = 0) => Source.RaiseEvent(new PointerEventArgs(
            InputElement.PointerMovedEvent, Source, _pointer, Window, Root(p), _time += 16,
            new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other), modifiers));
        public void Up(Point p, KeyModifiers modifiers = 0) => Source.RaiseEvent(new PointerReleasedEventArgs(
            Source, _pointer, Window, Root(p), _time += 16,
            new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), modifiers, MouseButton.Left));
        public GraphicBrush Draw(Point a, Point b, KeyModifiers modifiers = 0)
        {
            Down(a, modifiers); Move(b, modifiers); Up(b, modifiers);
            return Assert.IsAssignableFrom<GraphicBrush>(Canvas.GraphicsList.Last());
        }
        public void Click(Point p, KeyModifiers modifiers = KeyModifiers.Control)
        {
            Down(p, modifiers); Up(p, modifiers);
            Dispatcher.UIThread.RunJobs();
        }
        public void Dispose() => Window.Close();
    }

    [AvaloniaTheory]
    [InlineData(ToolType.Brush)]
    [InlineData(ToolType.Highlighter)]
    public void CtrlSelectsOneExistingStroke_StylesThatStroke_AndNewStrokeKeepsDefaults(ToolType tool)
    {
        using var s = new Scene(tool);
        var a = s.Draw(new Point(40, 50), new Point(180, 50));
        var b = s.Draw(new Point(40, 140), new Point(180, 140));
        Assert.False(a.IsSelected);
        Assert.False(b.IsSelected);
        Assert.Equal(2, s.Canvas.Count);
        s.Click(new Point(110, 50));
        Assert.Same(a, Assert.Single(s.Canvas.GraphicsList.SelectedItems));
        Assert.Equal(tool, s.Canvas.Tool);
        Assert.Equal(Skill.Color | Skill.Stroke, s.Canvas.SubjectSkill);
        s.Canvas.ObjectColor = Colors.Blue;
        s.Canvas.LineWidth = 9;
        Assert.Equal(Colors.Blue, a.ObjectColor);
        Assert.Equal(9, a.LineWidth);
        Assert.Equal(Colors.Red, b.ObjectColor);
        Assert.Equal(4, b.LineWidth);
        Assert.Equal(Colors.Red, s.Defaults.ObjectColor);
        Assert.Equal(4, s.Defaults.LineWidth);
        s.Click(new Point(110, 140));
        Assert.Same(b, Assert.Single(s.Canvas.GraphicsList.SelectedItems));
        Assert.False(a.IsSelected);
        s.Click(new Point(110, 50));
        var c = s.Draw(new Point(40, 240), new Point(180, 240), KeyModifiers.Control);
        Assert.Equal(3, s.Canvas.Count);
        Assert.Equal(Colors.Red, c.ObjectColor);
        Assert.Equal(4, c.LineWidth);
        Assert.Empty(s.Canvas.GraphicsList.SelectedItems);
        Assert.Equal(tool, s.Canvas.Tool);
    }

    [AvaloniaFact]
    public void CtrlDragLatchesThroughReleaseAndUndo_DoesNotChangeSamplesOrMovePriorSelection()
    {
        using var s = new Scene();
        var a = s.Draw(new Point(40, 50), new Point(180, 50));
        var b = s.Draw(new Point(40, 140), new Point(180, 140));
        var samples = a.Samples.ToArray();
        b.IsSelected = true;
        s.Down(new Point(110, 50), KeyModifiers.Control);
        s.Move(new Point(130, 80)); // Ctrl released during drag
        s.Up(new Point(130, 80));
        Assert.Equal(new Point(60, 80), a.Origin);
        Assert.Equal(new Point(40, 140), b.Origin);
        Assert.Equal(samples, a.Samples);
        Assert.Equal(2, s.Canvas.Count);
        Assert.Equal(ToolType.Brush, s.Canvas.Tool);
        s.Canvas.Undo();
        Assert.Equal(new Point(40, 50), ((GraphicBrush)s.Canvas.GraphicsList[0]).Origin);
        s.Canvas.Redo();
        Assert.Equal(new Point(60, 80), ((GraphicBrush)s.Canvas.GraphicsList[0]).Origin);
        Assert.Equal(samples, ((GraphicBrush)s.Canvas.GraphicsList[0]).Samples);
    }

    [AvaloniaFact]
    public void EscapeAndMidGestureUndoConsumeOldRelease_KeepBrushAndHistoryIntact()
    {
        using var s = new Scene();
        s.Draw(new Point(40, 50), new Point(180, 50));
        s.Down(new Point(110, 50), KeyModifiers.Control);
        s.Move(new Point(130, 80));
        s.Canvas.CancelCurrentOperation();
        Assert.Equal(ToolType.Brush, s.Canvas.Tool);
        Assert.False(s.Canvas.IsMouseCaptured);
        s.Up(new Point(200, 150));
        Assert.Single(s.Canvas.GraphicsList);
        s.Canvas.Undo();
        Assert.Equal(new Point(40, 50), ((GraphicBrush)s.Canvas.GraphicsList[0]).Origin);
        s.Down(new Point(110, 50), KeyModifiers.Control);
        s.Move(new Point(130, 80));
        s.Canvas.Undo();
        s.Move(new Point(220, 100));
        s.Up(new Point(220, 100));
        Assert.Single(s.Canvas.GraphicsList);
        Assert.False(s.Canvas.IsMouseCaptured);
        Assert.Equal(new Point(40, 50), ((GraphicBrush)s.Canvas.GraphicsList[0]).Origin);
        s.Canvas.Redo();
        Assert.Equal(new Point(60, 80), ((GraphicBrush)s.Canvas.GraphicsList[0]).Origin);
        s.Draw(new Point(40, 140), new Point(180, 140));
        Assert.Equal(2, s.Canvas.Count);
    }

    [AvaloniaFact]
    public void FreshPlainPressAfterCommittedGestureWithoutReleaseStartsInk()
    {
        using var s = new Scene();
        s.Draw(new Point(40, 50), new Point(180, 50));
        s.Down(new Point(110, 50), KeyModifiers.Control);
        s.Move(new Point(130, 80));
        s.Canvas.Undo(); // ends delegated move, but the physical release is lost
        var next = s.Draw(new Point(60, 200), new Point(160, 200));
        Assert.Equal(2, s.Canvas.Count);
        Assert.Equal(new Point(60, 200), next.Origin);
        Assert.Equal(2, next.Samples.Length);
        Assert.False(s.Canvas.IsMouseCaptured);
    }

    [AvaloniaTheory]
    [InlineData(false, KeyModifiers.None)]
    [InlineData(false, KeyModifiers.Control | KeyModifiers.Alt)]
    [InlineData(true, KeyModifiers.Control)]
    public void UnmodifiedOrAltGrOrOverlayStillDrawsEvenOverInk(bool overlay, KeyModifiers modifiers)
    {
        using var s = new Scene(overlay: overlay);
        var a = s.Draw(new Point(40, 50), new Point(180, 50));
        var b = s.Draw(new Point(110, 50), new Point(110, 100), modifiers);
        Assert.Equal(2, s.Canvas.Count);
        Assert.NotSame(a, b);
        Assert.Equal(new Point(40, 50), a.Origin);
    }

    [AvaloniaFact]
    public void CtrlMidStrokeDoesNotSwitchGesture_AndDoesNotPickLockedOrHiddenStrokes()
    {
        using var s = new Scene();
        var a = s.Draw(new Point(40, 50), new Point(180, 50));
        s.Down(new Point(110, 100));
        s.Move(new Point(110, 50), KeyModifiers.Control);
        s.Up(new Point(110, 50), KeyModifiers.Control);
        Assert.Equal(2, s.Canvas.Count);
        Assert.Equal(new Point(40, 50), a.Origin);
        a.Locked = true;
        s.Click(new Point(60, 50));
        Assert.Equal(3, s.Canvas.Count);
        Assert.False(a.IsSelected);
        a.Locked = false;
        a.Hidden = true;
        s.Click(new Point(160, 50));
        Assert.Equal(4, s.Canvas.Count);
        Assert.False(a.IsSelected);
    }
}
