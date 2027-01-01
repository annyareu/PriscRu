using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Prisc.Config;
using Prisc.Drawing.Graphics;
using Xunit;

namespace Prisc.Drawing.Tests;

public sealed class LinePolylineTests
{
    static LinePolylineTests() => SettingsRoot.Current ??= new SettingsRoot();

    private sealed class Scene : IDisposable
    {
        public readonly DrawingCanvas Canvas;
        public readonly SavedToolSettings Defaults = SavedToolSettings.CreateDefault(ToolType.Line);
        public readonly Window Window;
        private readonly Pointer pointer = new(7, PointerType.Mouse, true);
        private InputElement Source => Canvas.Children[0];
        private ulong _time;
        private Point Root(Point p) => Canvas.TranslatePoint(p, Window) ?? p;
        public Scene(bool continuous = true, bool repeat = true, bool overlay = false)
        {
            Defaults.ObjectColor = Colors.DarkBlue;
            Defaults.LineWidth = 6;
            Canvas = new DrawingCanvas { IsOverlayMode = overlay, KeepDrawingToolSelected = repeat,
                ToolSettingsResolver = _ => Defaults, Tool = ToolType.Line, UseContinuousLine = continuous };
            Canvas.GraphicsList.Add(new GraphicFilledRectangle(Colors.White, new Rect(0,0,460,340)) { Locked = true });
            Canvas.AddCommandToHistory(false);
            Window = new Window { Width = 700, Height = 500, Content = Canvas };
            Window.Show(); Dispatcher.UIThread.RunJobs(); Canvas.ContentOffset = default;
        }
        public void Down(Point p, KeyModifiers modifiers = KeyModifiers.None, int count=1) =>
            Source.RaiseEvent(new PointerPressedEventArgs(Source,pointer,Window,Root(p),++_time,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.LeftButtonPressed),modifiers,count));
        public void Move(Point p, bool held = false, KeyModifiers modifiers = KeyModifiers.None) =>
            Source.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent,Source,pointer,Window,Root(p),++_time,
                new PointerPointProperties(held ? RawInputModifiers.LeftMouseButton : RawInputModifiers.None,PointerUpdateKind.Other),modifiers));
        public void Up(Point p, KeyModifiers modifiers = KeyModifiers.None) =>
            Source.RaiseEvent(new PointerReleasedEventArgs(Source,pointer,Window,Root(p),++_time,
                new PointerPointProperties(RawInputModifiers.None,PointerUpdateKind.LeftButtonReleased),modifiers,MouseButton.Left));
        public void Click(Point p, KeyModifiers mods = KeyModifiers.None, int count=1)
        { Down(p,mods,count);Up(p,mods);Dispatcher.UIThread.RunJobs(); }
        public void Drag(Point a,Point b, KeyModifiers mods = KeyModifiers.None)
        { Down(a,mods);Move(b,true,mods);Up(b,mods);Dispatcher.UIThread.RunJobs(); }
        public GraphicBase[] Graphics => Canvas.GraphicsList.Skip(1).ToArray();
        public GraphicPolyline Polyline => Assert.IsType<GraphicPolyline>(Assert.Single(Graphics));
        public void Dispose() => Window.Close();
    }

    private static Point[] Shape = [new(30,40), new(170,40), new(170,130),new(60,130)];
    private static byte[] Export(DrawingCanvas canvas)
    {
        using var bitmap = canvas.GraphicsList.DrawGraphicsToBitmap(Brushes.Transparent);
        using var stream = new MemoryStream(); bitmap.Save(stream,PngBitmapEncoderOptions.Default); return stream.ToArray();
    }
    private static byte[] Screenshot(Scene s)
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize(460,340),new Vector(96,96));
        using (var ctx = bitmap.CreateDrawingContext())
        {
            ctx.FillRectangle(Brushes.White,new Rect(0,0,460,340));
            foreach (var graphic in s.Graphics) graphic.DrawObject(ctx);
            s.Canvas.LineTool.DrawPreview(s.Canvas, ctx, new DpiScale(1,1));
        }
        using var stream = new MemoryStream(); bitmap.Save(stream,PngBitmapEncoderOptions.Default); return stream.ToArray();
    }
    private static void SaveProof(string name, byte[] png)
    {
        var path = Environment.GetEnvironmentVariable("PRISC_LINE_PROOF_DIR");
        if (!string.IsNullOrEmpty(path)) File.WriteAllBytes(Path.Combine(path,name+".png"),png);
    }

    [AvaloniaTheory] [InlineData(true)] [InlineData(false)]
    public void EnterKeepsOnlyConfirmedSegmentsAndOneUndo(bool repeat)
    {
        using var s=new Scene(repeat:repeat);
        int history=0; s.Canvas.HistoryAppended += (_,_) => history++;
        var baseline=Export(s.Canvas);
        s.Click(Shape[0]); s.Click(Shape[1]); s.Click(Shape[2]); s.Move(new Point(230,190));
        Assert.True(s.Canvas.LineTool.HasPendingSelection);
        Assert.Empty(s.Graphics); Assert.Equal(0,history);
        Assert.Equal(baseline,Export(s.Canvas));
        var preview=Screenshot(s); SaveProof("01-preview",preview);
        Assert.True(s.Canvas.HandleToolKey(Key.Enter));
        Assert.Equal(Shape.Take(3), s.Polyline.Vertices);
        Assert.False(s.Polyline.Closed);
        Assert.False(s.Canvas.LineTool.HasPendingSelection);
        Assert.Equal(repeat ? ToolType.Line : ToolType.Pointer,s.Canvas.Tool);
        Assert.Equal(1,history);
        Assert.NotEqual(baseline,Export(s.Canvas));
        SaveProof("02-enter-committed",Screenshot(s));
        s.Canvas.Undo(); Assert.Empty(s.Graphics); Assert.Equal(baseline,Export(s.Canvas));
        s.Canvas.Redo(); Assert.Equal(Shape.Take(3),s.Polyline.Vertices);
    }

    [AvaloniaFact]
    public void FirstDragThenClicksCloseNearFirstAndSuppressDoubleClickResidue()
    {
        using var s=new Scene();
        s.Drag(Shape[0],Shape[1]); s.Click(Shape[2]); s.Click(Shape[3]);
        s.Move(Shape[0] + new Vector(2,2));
        SaveProof("03-close-hover",Screenshot(s));
        s.Click(Shape[0] + new Vector(2,2));
        s.Click(Shape[0] + new Vector(2,2), count:2);
        Assert.Equal(Shape,s.Polyline.Vertices); Assert.True(s.Polyline.Closed);
        Assert.True(s.Polyline.Contains(new Point(45,85)));
        Assert.False(s.Polyline.Contains(new Point(100,85))); // geometric outline, no filled interior
        Assert.False(s.Canvas.LineTool.HasPendingSelection);
        SaveProof("04-closed",Screenshot(s));
    }

    [AvaloniaFact]
    public void OneObjectSupportsDragVertexStyleSerializeAndMove()
    {
        using var s=new Scene();
        foreach(var point in Shape) s.Click(point);
        s.Click(Shape[0]);
        var graphic=s.Polyline;
        s.Canvas.Tool=ToolType.Pointer;
        s.Canvas.SetPanelSelection(graphic,false); Dispatcher.UIThread.RunJobs();
        var changed=new Point(190,150);
        s.Drag(Shape[2],changed);
        Assert.Equal(changed,graphic.Vertices[2]);
        s.Canvas.ObjectColor=Colors.DarkOrange;
        s.Canvas.LineWidth=8;
        s.Canvas.DashStyle=LineDashStyle.Dashed;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(Colors.DarkOrange,graphic.ObjectColor);
        Assert.Equal(8d,graphic.LineWidth); Assert.Equal(LineDashStyle.Dashed,graphic.DashStyle);
        Assert.True(s.Canvas.HasStyleSubject);
        Assert.Equal(ToolType.Line,s.Canvas.StyleSubjectTool);
        var settings = SavedToolSettings.CreateDefault(ToolType.Line);
        Assert.True(s.Canvas.CopyStyleToSettings(settings));
        Assert.Equal(graphic.ObjectColor, settings.ObjectColor);
        Assert.Equal(graphic.LineWidth, settings.LineWidth);
        Assert.Equal(graphic.DashStyle, settings.DashStyle);
        var before=graphic.Vertices.ToArray();
        s.Drag(new Point(90,40),new Point(100,60));
        Assert.Equal(before.Select(p=>p+new Vector(10,20)),graphic.Vertices);
        var bytes=GraphicsSerializer.SerializeToUtf8Bytes([graphic]);
        var reopened=Assert.IsType<GraphicPolyline>(Assert.Single(GraphicsSerializer.DeserializeFromUtf8Bytes(bytes)));
        Assert.Equal(graphic.Vertices,reopened.Vertices); Assert.True(reopened.Closed);
        Assert.Equal(graphic.ObjectColor,reopened.ObjectColor); Assert.Equal(graphic.LineWidth,reopened.LineWidth);
        Assert.Equal(graphic.DashStyle,reopened.DashStyle);
        Assert.Equal(graphic.Id,reopened.Id);
        Assert.Equal(bytes,GraphicsSerializer.SerializeToUtf8Bytes([reopened]));
        SaveProof("05-edited",Screenshot(s));
        var another = new GraphicPolyline(Colors.Cyan, 2, new[] { new Point(250,40),new Point(300,90) },false);
        var ordinary = new GraphicLine(Colors.Purple,2,new Point(250,150),new Point(350,150));
        s.Canvas.GraphicsList.Add(another);s.Canvas.GraphicsList.Add(ordinary);
        s.Canvas.SetPanelSelection(graphic,false);Dispatcher.UIThread.RunJobs();
        Assert.Equal(1,s.Canvas.CopyStyleToSimilar());
        Assert.Equal(graphic.ObjectColor, another.ObjectColor);
        Assert.Equal(Colors.Purple, ordinary.ObjectColor);
    }

    [AvaloniaFact]
    public void EscapeAndPointOnlyEnterNeverLeaveGhostsOrHistoryAndNextLineWorks()
    {
        using var s=new Scene();
        var baseline=Export(s.Canvas);
        s.Click(Shape[0]); s.Click(Shape[1]); s.Move(Shape[2]);
        Assert.True(s.Canvas.HandleToolKey(Key.Escape));
        Assert.Empty(s.Graphics); Assert.Equal(baseline,Export(s.Canvas));
        Assert.False(s.Canvas.LineTool.HasPendingSelection); Assert.Equal(ToolType.Line,s.Canvas.Tool);
        s.Click(Shape[0]); Assert.True(s.Canvas.HandleToolKey(Key.Enter)); Assert.Empty(s.Graphics);
        s.Click(Shape[0]); s.Click(Shape[1]); Assert.True(s.Canvas.HandleToolKey(Key.Enter));
        Assert.Equal(Shape.Take(2),s.Polyline.Vertices);
    }

    [AvaloniaTheory] [InlineData(false,false)] [InlineData(true,true)]
    public void OrdinarySingleLineAndOverlayRetainDragBehavior(bool continuous,bool overlay)
    {
        using var s=new Scene(continuous:continuous,overlay:overlay);
        s.Drag(Shape[0],Shape[1]);
        var line=Assert.IsType<GraphicLine>(Assert.Single(s.Graphics));
        Assert.Equal(Shape[0],line.LineStart); Assert.Equal(Shape[1],line.LineEnd);
        Assert.False(s.Canvas.LineTool.HasPendingSelection);
        s.Drag(new Point(250,40),new Point(300,90));
        Assert.Equal(2,s.Graphics.Length);
    }

    [AvaloniaFact]
    public void ShiftSnapAndToolSwitchRetainOnlyClickedPoints()
    {
        using var s=new Scene();
        s.Click(Shape[0]); s.Click(new Point(150,45),KeyModifiers.Shift);
        s.Move(new Point(280,140));
        s.Canvas.Tool=ToolType.Brush;
        Assert.False(s.Canvas.LineTool.HasPendingSelection);
        Assert.Equal(new Point(30,40),s.Polyline.Vertices[0]);
        Assert.Equal(40d,s.Polyline.Vertices[1].Y,6);
        Assert.Equal(2,s.Polyline.Vertices.Length);
    }

    [AvaloniaFact]
    public void HeldPointerShiftArrowContinuesTheActiveSegment()
    {
        using var s=new Scene();
        var settings=SettingsRoot.Current.Editor;
        var old=settings.KeyboardStrokeStep;
        try {
            settings.KeyboardStrokeStep=5;
            s.Down(Shape[0]);s.Move(new Point(80,40),true);
            Assert.True(s.Canvas.TryStepStroke(Key.Right,KeyModifiers.Shift));
            Assert.True(s.Canvas.TryStepStroke(Key.Right,KeyModifiers.Shift));
            s.Up(new Point(80,40),KeyModifiers.Shift);
            Assert.True(s.Canvas.HandleToolKey(Key.Enter));
            Assert.Equal(2,s.Polyline.Vertices.Length);
            Assert.Equal(new Point(90,40),s.Polyline.Vertices[1]);
        } finally { settings.KeyboardStrokeStep=old; }
    }

    [AvaloniaTheory]
    [InlineData(false, 0d)] [InlineData(false, 17d)] [InlineData(false, 32d)]
    [InlineData(true, 0d)] [InlineData(true, 17d)] [InlineData(true, 32d)]
    public void MergedLineToolsUseExactNumericShadow(bool continuous, double radius)
    {
        using var s = new Scene(continuous: continuous);
        s.Defaults.ShadowRadius = radius;
        s.Canvas.ResyncToolSettings();
        Assert.Equal(radius, s.Canvas.ShapeShadowRadius);
        if (continuous)
        {
            s.Click(Shape[0]); s.Click(Shape[1]); s.Click(Shape[2]);
            Assert.True(s.Canvas.HandleToolKey(Key.Enter));
        }
        else s.Drag(Shape[0], Shape[1]);
        var graphic = Assert.Single(s.Graphics);
        if (continuous) Assert.IsType<GraphicPolyline>(graphic);
        else Assert.IsType<GraphicLine>(graphic);
        Assert.Equal(radius, graphic.ShadowRadius);
        Assert.Equal(radius > 0, graphic.DropShadowEffect);
        var reopened = Assert.Single(GraphicsSerializer.DeserializeFromUtf8Bytes(
            GraphicsSerializer.SerializeToUtf8Bytes([graphic])));
        Assert.Equal(radius, reopened.ShadowRadius);
        Assert.Equal(graphic.GetType(), reopened.GetType());
        if (radius != 0)
        {
            var painted = Export(s.Canvas);
            graphic.ShadowRadius = 0;
            Assert.NotEqual(painted, Export(s.Canvas));
        }
    }

    [AvaloniaFact]
    public void SwitchModeCommitsDraftAndOldLineRemainsAvailable()
    {
        using var s=new Scene();
        s.Click(Shape[0]);s.Click(Shape[1]);s.Move(Shape[2]);
        s.Canvas.UseContinuousLine=false;
        Assert.Equal(2,s.Polyline.Vertices.Length); Assert.False(s.Canvas.LineTool.HasPendingSelection);
        s.Drag(new Point(250,50),new Point(340,120));
        Assert.IsType<GraphicLine>(s.Graphics[1]);
    }
}
