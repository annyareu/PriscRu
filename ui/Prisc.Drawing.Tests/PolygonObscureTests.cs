using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Prisc.Config;
using Prisc.Drawing.Graphics;
using Prisc.Drawing.Rendering;
using Prisc.Drawing.Tools;
using SkiaSharp;
using Xunit;

namespace Prisc.Drawing.Tests;

public sealed class PolygonObscureTests
{
    static PolygonObscureTests() => SettingsRoot.Current ??= new SettingsRoot();

    private static Point[] L => [new(20,20), new(100,20), new(100,45), new(55,45), new(55,80), new(20,80)];

    private sealed class Scene : IDisposable
    {
        public readonly DirectoryInfo Directory = System.IO.Directory.CreateTempSubdirectory();
        public readonly DrawingCanvas Canvas;
        public readonly GraphicImage Image;
        public readonly Window Window;
        private ulong _time = 10;
        private readonly IPointer _pointer = new Pointer(42, PointerType.Mouse, true);
        private InputElement Source => Canvas.Children[0];
        private Point Root(Point p) => Canvas.TranslatePoint(p, Window) ?? p;
        public Scene(ObscureMode mode, bool repeat = true, bool alpha = false)
        {
            var path = Path.Combine(Directory.FullName, "source.png");
            using (var bitmap = new SKBitmap(140, 100))
            {
                for (int y = 0; y < 100; y++)
                for (int x = 0; x < 140; x++)
                    bitmap.SetPixel(x, y, (x / 4) % 2 == 0 ? new SKColor(20,70,200,(byte)(alpha ? 150 : 255))
                        : new SKColor(240,190,20,(byte)(alpha ? 220 : 255)));
                using var raster = SKImage.FromBitmap(bitmap);
                using var encoded = raster.Encode(SKEncodedImageFormat.Png, 100);
                using var stream = File.Create(path);
                encoded.SaveTo(stream);
            }
            var defaults = SavedToolSettings.CreateDefault(ToolType.Pixelate);
            defaults.ObscureMode = mode;
            defaults.BlurRadius = 9;
            defaults.BlurFeatherPercent = 0;
            Canvas = new DrawingCanvas { ToolSettingsResolver = _ => defaults, KeepDrawingToolSelected = repeat,
                Tool = ToolType.Pixelate, UsePolygonRegions = true };
            Image = new GraphicImage(path, new Size(140, 100));
            Canvas.GraphicsList.Add(Image);
            Canvas.ApplyOriginalImageLock(Image, true);
            Canvas.AddCommandToHistory(false);
            Window = new Window { Width = 600, Height = 400, Content = Canvas };
            Window.Show(); Dispatcher.UIThread.RunJobs();
        }
        public void Down(Point p, int clicks = 1) => Source.RaiseEvent(new PointerPressedEventArgs(Source, _pointer, Window,
            Root(p), _time += 16, new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed),
            KeyModifiers.None, clicks));
        public void Move(Point p, bool down = true) => Source.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, Source,
            _pointer, Window, Root(p), _time += 16,
            new PointerPointProperties(down ? RawInputModifiers.LeftMouseButton : RawInputModifiers.None, PointerUpdateKind.Other),
            KeyModifiers.None));
        public void Up(Point p) => Source.RaiseEvent(new PointerReleasedEventArgs(Source, _pointer, Window, Root(p), _time += 16,
            new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left));
        public void Click(Point p, int count = 1) { Down(p, count); Up(p); Dispatcher.UIThread.RunJobs(); }
        public void DrawL(bool enter = true)
        {
            foreach (var p in L) Click(p);
            if (enter) Assert.True(Canvas.HandleToolKey(Key.Enter));
            else Click(L[0]);
            Dispatcher.UIThread.RunJobs();
        }
        public SKColor[] Pixels()
        {
            using var bitmap = Canvas.GraphicsList.DrawGraphicsToBitmap(null);
            using var data = new MemoryStream();
            bitmap.Save(data, PngBitmapEncoderOptions.Default); data.Position = 0;
            using var decoded = SKBitmap.Decode(data);
            return decoded.Pixels;
        }
        public void Dispose() { Window.Close(); Directory.Delete(true); }
    }

    private static SKColor At(SKColor[] p, int x, int y) => p[y * 140 + x];

    [AvaloniaTheory]
    [InlineData(ObscureMode.Solid, true)]
    [InlineData(ObscureMode.Blur, false)]
    [InlineData(ObscureMode.Mosaic, true)]
    public void ActualConcavePolygonGesture_HidesOnlyContour_UndoAndSessionReopen(ObscureMode mode, bool enter)
    {
        using var s = new Scene(mode, alpha: true);
        var before = s.Pixels();
        s.Click(L[0]); s.Click(L[1]);
        Assert.Empty(s.Image.ObscuredShapes);
        Assert.NotNull(s.Canvas.RegionPolygonPreview);
        Assert.False(s.Canvas.IsMouseCaptured);
        Assert.True(s.Canvas.HandleToolKey(Key.Enter)); // two points cannot commit
        Assert.Empty(s.Image.ObscuredShapes);
        Assert.True(s.Canvas.HandleToolKey(Key.Back));
        foreach (var p in L.Skip(1)) s.Click(p);
        if (enter) Assert.True(s.Canvas.HandleToolKey(Key.Enter));
        else s.Click(L[0]);
        Assert.Null(s.Canvas.RegionPolygonPreview);
        Assert.False(s.Canvas.IsMouseCaptured);
        var shape = Assert.Single(s.Image.ObscuredShapes);
        Assert.True(GraphicImage.HasPolygon(shape));
        Assert.Equal(L, shape.Vertices);
        Assert.Equal(L, GraphicImage.ShapePoints(shape));
        Assert.Equal(new Point(20,20), shape.P0);
        Assert.Equal(new Point(100,80), shape.P2); // conservative legacy fallback
        Assert.Equal(ToolType.Pixelate, s.Canvas.Tool);
        var after = s.Pixels();
        Assert.Equal(At(before, 80, 65), At(after, 80, 65)); // concavity/hole is NOT hidden
        Assert.Equal(At(before, 5, 5), At(after, 5, 5));
        Assert.NotEqual(At(before, 30, 60), At(after, 30, 60));
        if (mode == ObscureMode.Solid) Assert.Equal(SKColors.Black, At(after, 30, 60));
        Assert.Empty(s.Image.ObscuresAt(new Point(80,65)));
        Assert.Single(s.Image.ObscuresAt(new Point(30,60)));
        s.Canvas.Undo();
        Assert.Empty(s.Image.ObscuredShapes);
        Assert.Equal(before, s.Pixels());
        s.Canvas.Redo();
        Assert.Equal(after, s.Pixels());

        var doc = UndoManager.SerializeDocument(s.Canvas);
        var history = (JsonObject)JsonNode.Parse(s.Canvas.SerializeHistory().ToJsonString());
        var reopened = new DrawingCanvas();
        reopened.RestoreState(doc);
        Assert.True(reopened.TryRestoreHistory(history, doc));
        var image = Assert.IsType<GraphicImage>(Assert.Single(reopened.GraphicsList.GetGraphicList(false)));
        Assert.Equal(L, Assert.Single(image.ObscuredShapes).Vertices);
        reopened.Undo();
        Assert.Empty(image.ObscuredShapes);
        reopened.Redo();
        Assert.Equal(L, Assert.Single(image.ObscuredShapes).Vertices);
    }

    [AvaloniaFact]
    public void EscapeBackspaceInvalidCrossingAndModeSwitchNeverApplyAnUnclosedDraft()
    {
        using var s = new Scene(ObscureMode.Solid, repeat: false);
        s.Click(new Point(20,20)); s.Click(new Point(100,80)); s.Click(new Point(20,80));
        s.Click(new Point(100,20)); // crossing rejected
        Assert.Equal(3, s.Canvas.RegionPolygonPreview.Points.Count);
        Assert.Empty(s.Image.ObscuredShapes);
        s.Canvas.CancelCurrentOperation();
        Assert.Null(s.Canvas.RegionPolygonPreview);
        Assert.Equal(ToolType.Pixelate, s.Canvas.Tool); // draft Escape even one-shot
        Assert.Empty(s.Image.ObscuredShapes);
        s.Click(L[0]); s.Click(L[1]);
        s.Canvas.UsePolygonRegions = false;
        Assert.Null(s.Canvas.RegionPolygonPreview);
        Assert.Empty(s.Image.ObscuredShapes);
        s.Down(new Point(30,30)); s.Move(new Point(60,55)); s.Up(new Point(60,55));
        Assert.Single(s.Image.ObscuredShapes);
        Assert.Null(s.Image.ObscuredShapes[0].Vertices);
        Assert.Equal(ToolType.Pointer, s.Canvas.Tool);
    }

    [AvaloniaFact]
    public void PreviousPolygonBlackoutSurvivesOverlappingMosaicAndBlurAndUnrelatedNotch()
    {
        using var s = new Scene(ObscureMode.Solid);
        s.DrawL();
        s.Canvas.ObscureMode = ObscureMode.Mosaic;
        foreach (var p in new Point[] { new(15,35), new(115,35), new(100,90), new(35,90) }) s.Click(p);
        Assert.True(s.Canvas.HandleToolKey(Key.Enter));
        s.Canvas.ObscureMode = ObscureMode.Blur;
        foreach (var p in new Point[] { new(10,25), new(110,25), new(110,85), new(10,85) }) s.Click(p);
        Assert.True(s.Canvas.HandleToolKey(Key.Enter));
        var pixels = s.Pixels();
        Assert.Equal(SKColors.Black, At(pixels, 30,60));
        Assert.Equal(SKColors.Black, At(pixels, 85,35));
        Assert.Equal(3, s.Image.ObscuredShapes.Length);
    }

    [AvaloniaFact]
    public void MovePolygonEffectTransformsEveryVertexAndUndoDoesNotAliasArrays()
    {
        using var s = new Scene(ObscureMode.Solid);
        s.DrawL();
        var original = s.Image.ObscuredShapes[0].Vertices.ToArray();
        s.Canvas.Tool = ToolType.Pointer;
        s.Click(new Point(30,60));
        Assert.IsType<GraphicObscureHandle>(Assert.Single(s.Canvas.GraphicsList.SelectedItems));
        s.Down(new Point(30,60)); s.Move(new Point(40,65)); s.Up(new Point(40,65));
        var expected = original.Select(p => p + new Vector(10,5)).ToArray();
        Assert.Equal(expected, s.Image.ObscuredShapes[0].Vertices);
        s.Canvas.Undo();
        Assert.Equal(original, s.Image.ObscuredShapes[0].Vertices);
        s.Canvas.Redo();
        Assert.Equal(expected, s.Image.ObscuredShapes[0].Vertices);
    }

    [AvaloniaFact]
    public void DoubleClickRotateConcaveBlurAndUndoRestoreAllVerticesAndRenderedPixels()
    {
        using var s = new Scene(ObscureMode.Blur);
        s.Canvas.BlurFeatherPercent = 25;
        s.DrawL();
        var original = s.Image.ObscuredShapes[0].Vertices.ToArray();
        var before = s.Pixels();
        s.Canvas.Tool = ToolType.Pointer;
        s.Click(new Point(30,60)); s.Click(new Point(30,60), 2);
        var h = Assert.IsType<GraphicObscureHandle>(Assert.Single(s.Canvas.GraphicsList.SelectedItems));
        Assert.Equal(9, h.HandleCount);
        var c = h.CenterOfRotation;
        var g = h.ApplyRotation(h.GetHandle(9, s.Canvas.CanvasUiElementScale));
        var end = c + new Vector(0, RegionShape.Distance(g,c));
        s.Down(g); s.Move(end); s.Up(end); Dispatcher.UIThread.RunJobs();
        var expected = original.Select(p => new Point(c.X-(p.Y-c.Y), c.Y+(p.X-c.X))).ToArray();
        var actual = s.Image.ObscuredShapes[0].Vertices.ToArray();
        Assert.Equal(6, actual.Length);
        for (int i=0; i<actual.Length; i++)
        {
            Assert.Equal(expected[i].X, actual[i].X, 6);
            Assert.Equal(expected[i].Y, actual[i].Y, 6);
        }
        Assert.Equal(25, s.Image.ObscuredShapes[0].FeatherPercent);
        var after = s.Pixels();
        Assert.False(before.SequenceEqual(after));
        s.Canvas.Undo();
        Assert.Equal(original, s.Image.ObscuredShapes[0].Vertices);
        Assert.Equal(before, s.Pixels());
        s.Canvas.Redo();
        Assert.Equal(actual, s.Image.ObscuredShapes[0].Vertices);
        Assert.Equal(after, s.Pixels());
    }

    [AvaloniaFact]
    public void UndoDuringPolygonBlurTransformReleasesCaptureAndIgnoresStaleRelease()
    {
        using var s = new Scene(ObscureMode.Blur);
        s.DrawL();
        var original = s.Image.ObscuredShapes[0].Vertices.ToArray();
        s.Canvas.Tool = ToolType.Pointer;
        s.Click(new Point(30,60)); s.Click(new Point(30,60), 2);
        var h = Assert.IsType<GraphicObscureHandle>(Assert.Single(s.Canvas.GraphicsList.SelectedItems));
        var c = h.CenterOfRotation;
        var g = h.ApplyRotation(h.GetHandle(9, s.Canvas.CanvasUiElementScale));
        var end = c + new Vector(0, RegionShape.Distance(g,c));
        s.Down(g); s.Move(end);
        Assert.True(s.Canvas.IsToolDragActive);
        Assert.False(original.SequenceEqual(s.Image.ObscuredShapes[0].Vertices));
        s.Canvas.Undo();
        Assert.False(s.Canvas.IsMouseCaptured);
        Assert.False(s.Canvas.IsToolDragActive);
        s.Canvas.Tool = ToolType.Pixelate;
        s.Up(end);
        Assert.Single(s.Image.ObscuredShapes);
        Assert.Equal(original, s.Image.ObscuredShapes[0].Vertices);
        Assert.False(s.Canvas.IsToolDragActive);
    }

    [AvaloniaFact]
    public void GroupedPolygonAcrossScaledRotatedImagesUsesSameCanvasContourAndIndependentLock()
    {
        using var s = new Scene(ObscureMode.Solid);
        var inserted = new GraphicImage(s.Image.BitmapFilePath, new Rect(55, 25, 70, 50), default, angle: 18);
        s.Canvas.GraphicsList.Add(inserted);
        s.Canvas.AddCommandToHistory(false);
        s.DrawL();
        var primary = Assert.Single(s.Image.ObscuredShapes);
        var secondary = Assert.Single(inserted.ObscuredShapes);
        Assert.Equal(primary.OperationId, secondary.OperationId);
        void SameCanvas(GraphicImage image, Point[] expected)
        {
            var points = GraphicImage.ShapePoints(Assert.Single(image.ObscuredShapes)).Select(image.ObscureToCanvas).ToArray();
            Assert.Equal(expected.Length, points.Length);
            for (int i = 0; i < points.Length; i++)
            {
                Assert.Equal(expected[i].X, points[i].X, 6);
                Assert.Equal(expected[i].Y, points[i].Y, 6);
            }
        }
        SameCanvas(s.Image, L);
        SameCanvas(inserted, L);
        s.Canvas.Tool = ToolType.Pointer;
        s.Click(new Point(30,60));
        Assert.IsType<GraphicObscureHandle>(Assert.Single(s.Canvas.GraphicsList.SelectedItems));
        s.Down(new Point(30,60)); s.Move(new Point(40,65)); s.Up(new Point(40,65));
        var moved = L.Select(p => p + new Vector(10,5)).ToArray();
        SameCanvas(s.Image, moved); SameCanvas(inserted, moved);
        s.Canvas.Undo();
        SameCanvas(s.Image, L); SameCanvas(inserted, L);
        s.Canvas.Redo();
        SameCanvas(s.Image, moved); SameCanvas(inserted, moved);
    }

    [AvaloniaFact]
    public void InvalidPersistedVerticesUseConservativeFallbackAndLegacyDoesNotGainVertexField()
    {
        using var s = new Scene(ObscureMode.Solid);
        s.DrawL();
        var current = s.Image.ObscuredShapes[0];
        s.Image.ObscuredShapes = [current with { Vertices = [new(20,20), new(55,55)] }];
        Assert.False(GraphicImage.HasPolygon(s.Image.ObscuredShapes[0]));
        Assert.Equal(SKColors.Black, At(s.Pixels(), 80,65)); // bounding fallback protects pixels
        s.Image.ObscuredShapes = [current with { Vertices = null }];
        var json = System.Text.Encoding.UTF8.GetString(GraphicsSerializer.SerializeToUtf8Bytes([s.Image]));
        Assert.DoesNotContain("\"Vertices\"", json);
    }

    [AvaloniaFact]
    public void NestedPolygonHistoryCodecMatchesSerializedDiffAndDeepCopiesVertices()
    {
        using var s = new Scene(ObscureMode.Solid);
        s.DrawL();
        var codec = Prisc.Drawing.History.FieldCodec.ForType(typeof(GraphicImage.ObscuredShape[]));
        var old = (GraphicImage.ObscuredShape[])codec.Capture(s.Image.ObscuredShapes);
        Assert.NotSame(old[0].Vertices, s.Image.ObscuredShapes[0].Vertices);
        var beforeDoc = UndoManager.SerializeDocument(s.Canvas);
        var points = L.Select(p => p + new Vector(2, 3)).ToArray();
        s.Image.ObscuredShapes = [GraphicImage.WithShapePoints(s.Image.ObscuredShapes[0], points)];
        points[0] = new Point(-200, -200); // caller's array must not alias persisted record
        Assert.Equal(L[0] + new Vector(2,3), s.Image.ObscuredShapes[0].Vertices[0]);
        Assert.Equal(L[0], old[0].Vertices[0]);
        var paths = new System.Collections.Generic.SortedSet<string>(StringComparer.Ordinal);
        codec.EmitPaths("root/Graphics/" + s.Image.Id + "/obscuredShapes", old, s.Image.ObscuredShapes, paths);
        Assert.Equal(UndoManager.GetChangedNodes(beforeDoc, UndoManager.SerializeDocument(s.Canvas)), paths);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void PolygonClickCloseConsumesDoubleClickResidueAndDoesNotStartPhantomDraft(bool repeat)
    {
        using var s = new Scene(ObscureMode.Solid, repeat: repeat);
        foreach (var p in L) s.Click(p);
        s.Click(L[0], count: 1);
        Assert.Single(s.Image.ObscuredShapes);
        s.Click(L[0], count: 2);
        Assert.Single(s.Image.ObscuredShapes);
        Assert.Null(s.Canvas.RegionPolygonPreview);
        Assert.False(s.Image.Editing);
        s.Canvas.Tool = ToolType.Pixelate;
        s.Click(new Point(120,50));
        Assert.Single(s.Canvas.RegionPolygonPreview.Points);
    }

    [AvaloniaFact]
    public void ConcaveFeatherUsesActualFiniteEdgesAndHasFullStrengthCore()
    {
        using var s = new Scene(ObscureMode.Blur);
        s.DrawL();
        var current = s.Image.ObscuredShapes[0] with { FeatherPercent = 25 };
        Assert.True(BlurFeather.TryCreate(current, 1, out var feather));
        Assert.Equal(0, feather.Weight(80,65)); // outside concave contour
        Assert.Equal(0, feather.Weight(55,60)); // actual inner edge
        Assert.InRange(feather.Weight(53,60), 0.001, 0.4);
        Assert.Equal(1, feather.Weight(37.5,60));
        // At the maximum feather width, the narrow upper arm may have no completely
        // opaque core while the wider lower arm still does. Zero feather/solid are exact.
        Assert.InRange(feather.Weight(70,32.5), 0.9, 0.99);
    }
}
