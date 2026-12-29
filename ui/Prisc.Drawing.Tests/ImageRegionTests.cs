using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using System.Threading.Tasks;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Prisc.Drawing.Graphics;
using Prisc.Drawing.Tools;
using Prisc.Drawing.Rendering;
using SkiaSharp;
using Xunit;

namespace Prisc.Drawing.Tests
{
    public sealed class ImageRegionTests
    {
        private static readonly Color DesktopColor = Color.FromRgb(32, 32, 32);
        private static readonly Rect Region = new(20, 15, 20, 20);

        static ImageRegionTests() => Prisc.Config.SettingsRoot.Current ??= new Prisc.Config.SettingsRoot();

        private static DrawingCanvas MakeCanvas()
        {
            var c = new DrawingCanvas();
            c.GraphicsList.Add(new GraphicFilledRectangle(DesktopColor, new Rect(0, 0, 80, 60)));
            c.GraphicsList.Add(new GraphicFilledRectangle(Colors.Red, Region));
            // Noise next to the selection, but not the most common neighboring color.
            c.GraphicsList.Add(new GraphicFilledRectangle(Colors.White, new Rect(19, 15, 1, 5)));
            c.AddCommandToHistory(false);
            c.Tool = ToolType.ImageRegion;
            return c;
        }

        private static string NewPath() => Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".png");

        private static void Pick(DrawingCanvas c)
        {
            // Exercise the same drag tool as the editor; reverse drag and noninteger pointer
            // positions still become an integral canvas-pixel rectangle.
            var pointer = new Pointer(1, PointerType.Mouse, true);
            var tool = new ToolImageRegion();
            static PointerState State(Point p, IPointer m, bool down) =>
                new(p, KeyModifiers.None, down, false, false, m, 0, null);
            var from = new Point(39.8, 34.8);
            var to = new Point(20.1, 15.1);
            tool.OnMouseDown(c, State(from, pointer, true), 1);
            tool.OnMouseMove(c, State(to, pointer, true));
            tool.OnMouseUp(c, State(to, pointer, false));
            Assert.True(c.ImageRegionReady);
            Assert.Equal(Region, c.ImageRegion.Value);
        }

        private static void EqualDocs(JsonObject expected, JsonObject actual) =>
            Assert.Empty(UndoManager.GetChangedNodes(expected, actual));

        [AvaloniaFact]
        public void CopyIsIndependentAtOriginalPosition_WithoutCoverOrPersistentMarquee()
        {
            var c = MakeCanvas();
            var before = UndoManager.SerializeDocument(c);
            var path = NewPath();
            try
            {
                Pick(c);
                EqualDocs(before, UndoManager.SerializeDocument(c));
                Assert.Equal(3, c.Count);
                Assert.True(c.ApplyImageRegion(path, false));
                Assert.False(c.ImageRegionReady);
                Assert.Equal(ToolType.Pointer, c.Tool);
                var img = Assert.IsType<GraphicImage>(Assert.Single(c.GraphicsList.SelectedItems));
                Assert.Equal(Region, img.UnrotatedBounds);
                Assert.Equal(path, img.BitmapFilePath);
                Assert.Equal(4, c.Count);
                using (var png = SKBitmap.Decode(path))
                {
                    Assert.Equal(20, png.Width);
                    Assert.Equal(20, png.Height);
                    Assert.Equal(SKColors.Red, png.GetPixel(10, 10));
                    // A misleading white/black marquee would taint a border pixel.
                    Assert.Equal(SKColors.Red, png.GetPixel(0, 0));
                }
                img.Move(30, 0);
                c.AddCommandToHistory(false);
                Assert.Equal(new Rect(50, 15, 20, 20), img.UnrotatedBounds);
                c.Undo(); // movement only
                c.Undo(); // remove duplicate in a single step
                EqualDocs(before, UndoManager.SerializeDocument(c));
                c.Redo();
                Assert.IsType<GraphicImage>(c.GraphicsList.Last());
            }
            finally { File.Delete(path); }
        }

        [AvaloniaFact]
        public void CutSamplesExteriorAndKeepsCoverAndFragmentTogetherAcrossReopenUndoRedo()
        {
            var c = MakeCanvas();
            var before = UndoManager.SerializeDocument(c);
            var path = NewPath();
            try
            {
                Pick(c);
                Assert.Equal(DesktopColor, c.SuggestImageRegionFill());
                Assert.True(c.ApplyImageRegion(path, true));
                Assert.Equal(5, c.Count);
                var cover = Assert.IsType<GraphicFilledRectangle>(c.GraphicsList[3]);
                Assert.Equal(DesktopColor, cover.ObjectColor);
                Assert.Equal(Region, cover.UnrotatedBounds);
                var image = Assert.IsType<GraphicImage>(c.GraphicsList[4]);
                Assert.Equal(Region, image.UnrotatedBounds);
                var cut = UndoManager.SerializeDocument(c);
                var history = (JsonObject)JsonNode.Parse(c.SerializeHistory().ToJsonString());

                var reopened = new DrawingCanvas();
                reopened.RestoreState(cut);
                Assert.True(reopened.TryRestoreHistory(history, cut));
                reopened.Undo();
                EqualDocs(before, UndoManager.SerializeDocument(reopened));
                reopened.Redo();
                EqualDocs(cut, UndoManager.SerializeDocument(reopened));

                // Delete only the fragment: the original remains covered. Undo restores it.
                var restoredImage = Assert.IsType<GraphicImage>(reopened.GraphicsList[4]);
                restoredImage.IsSelected = true;
                reopened.Delete();
                Assert.Equal(4, reopened.Count);
                Assert.Equal(DesktopColor, Assert.IsType<GraphicFilledRectangle>(reopened.GraphicsList.Last()).ObjectColor);
                reopened.Undo();
                EqualDocs(cut, UndoManager.SerializeDocument(reopened));
            }
            finally { File.Delete(path); }
        }

        [AvaloniaFact]
        public void CutPaintIsNotInteractiveAndRenderedPixelsSurviveMoveUndoRedoAndReopen()
        {
            var c = MakeCanvas();
            var path = NewPath();
            try
            {
                Pick(c);
                Assert.True(c.ApplyImageRegion(path, true));
                var cover = Assert.IsType<GraphicFilledRectangle>(c.GraphicsList[3]);
                var image = Assert.IsType<GraphicImage>(c.GraphicsList[4]);
                Assert.True(cover.IsRegionCover);
                Assert.NotEqual(cover.Id, image.Id);
                var pointer = new Pointer(1, PointerType.Mouse, true);
                static PointerState State(Point p, IPointer m, bool down) =>
                    new(p, KeyModifiers.None, down, false, false, m, 0, null);
                var origin = new Point(30, 25);
                var destination = new Point(60, 25);
                c.ToolPointer.OnMouseDown(c, State(origin, pointer, true), 1);
                c.ToolPointer.OnMouseMove(c, State(destination, pointer, true));
                c.ToolPointer.OnMouseUp(c, State(destination, pointer, false));
                Assert.Equal(new Rect(50, 15, 20, 20), image.UnrotatedBounds);
                Assert.Equal(Region, cover.UnrotatedBounds);
                Assert.Null(c.ToolPointer.MakeHitTest(c, origin, out _, includeLocked: true));
                Assert.Same(image, c.ToolPointer.MakeHitTest(c, destination, out _));
                c.SelectAll();
                Assert.DoesNotContain(cover, c.GraphicsList.SelectedItems);
                Assert.DoesNotContain(cover, ToolPointer.GraphicsInMarquee(c.GraphicsList, new Rect(0, 0, 80, 60)));
                c.UnselectAll();

                using var rendered = c.GraphicsList.DrawGraphicsToBitmap(null);
                using var encoded = new MemoryStream();
                rendered.Save(encoded, PngBitmapEncoderOptions.Default);
                using var pixels = SKBitmap.Decode(encoded.ToArray());
                Assert.Equal(new SKColor(32, 32, 32), pixels.GetPixel(30, 25));
                Assert.Equal(SKColors.Red, pixels.GetPixel(60, 25));
                var moved = UndoManager.SerializeDocument(c);
                var history = (JsonObject)JsonNode.Parse(c.SerializeHistory().ToJsonString());
                var reopened = new DrawingCanvas();
                reopened.RestoreState(moved);
                Assert.True(reopened.TryRestoreHistory(history, moved));
                Assert.True(Assert.IsType<GraphicFilledRectangle>(reopened.GraphicsList[3]).IsRegionCover);
                Assert.Null(reopened.ToolPointer.MakeHitTest(reopened, origin, out _, includeLocked: true));
                reopened.Undo(); // undo the move, keeping cut fragment and cover in place
                Assert.Equal(Region, Assert.IsType<GraphicImage>(reopened.GraphicsList[4]).UnrotatedBounds);
                reopened.Undo(); // undo the cut as a single operation
                Assert.Equal(3, reopened.Count);
                Assert.DoesNotContain(reopened.GraphicsList.OfType<GraphicFilledRectangle>(), x => x.IsRegionCover);
                reopened.Redo();
                reopened.Redo();
                EqualDocs(moved, UndoManager.SerializeDocument(reopened));
                Assert.Null(reopened.ToolPointer.MakeHitTest(reopened, origin, out _, includeLocked: true));
            }
            finally { File.Delete(path); }
        }

        [AvaloniaFact]
        public void ManualFillIsOpaqueAndExistingDestinationIsNeverOverwrittenOrDeleted()
        {
            var c = MakeCanvas();
            var path = NewPath();
            var before = UndoManager.SerializeDocument(c);
            try
            {
                Pick(c);
                File.WriteAllText(path, "existing file");
                Assert.Throws<IOException>(() => c.ApplyImageRegion(path, true, Colors.Blue));
                Assert.Equal("existing file", File.ReadAllText(path));
                EqualDocs(before, UndoManager.SerializeDocument(c));
                Assert.True(c.ImageRegionReady);
                File.Delete(path);

                var custom = Color.FromArgb(32, 10, 20, 30);
                Assert.True(c.ApplyImageRegion(path, true, custom));
                Assert.Equal(Color.FromRgb(10, 20, 30), Assert.IsType<GraphicFilledRectangle>(c.GraphicsList[3]).ObjectColor);
            }
            finally { File.Delete(path); }
        }

        [AvaloniaFact]
        public void EscapeOrToolChangeDiscardsTransientRegionWithoutHistoryMutation()
        {
            var c = MakeCanvas();
            var before = UndoManager.SerializeDocument(c);
            Pick(c);
            c.CancelCurrentOperation();
            Assert.False(c.ImageRegionReady);
            Assert.Null(c.ImageRegion);
            EqualDocs(before, UndoManager.SerializeDocument(c));
            c.Tool = ToolType.ImageRegion;
            Pick(c);
            c.Tool = ToolType.Rectangle;
            Assert.False(c.ImageRegionReady);
            Assert.Null(c.ImageRegion);
            EqualDocs(before, UndoManager.SerializeDocument(c));
        }

        // Route from the real clickable child through DrawingCanvas, including its capture,
        // drag guard, and Escape command. Each coordinate is expressed in artwork pixels.
        private sealed class EditorDrag : IDisposable
        {
            public readonly DrawingCanvas Canvas = MakeCanvas();
            public readonly Window Window;
            public readonly IPointer Pointer = new Pointer(42, PointerType.Mouse, true);
            private Control Surface => Canvas.Children[0];
            private Point Root(Point p) => Canvas.TranslatePoint(p, Window).Value;
            public EditorDrag()
            {
                Window = new Window { Width = 400, Height = 300, Content = Canvas };
                Window.Show();
                Canvas.ContentScale = 1;
            }
            public void Down(Point p) => Surface.RaiseEvent(new PointerPressedEventArgs(Surface, Pointer, Window, Root(p), 0,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None, 1));
            public void Move(Point p, bool down = true) => Surface.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent,
                Surface, Pointer, Window, Root(p), 0, new PointerPointProperties(down ? RawInputModifiers.LeftMouseButton
                    : RawInputModifiers.None, PointerUpdateKind.Other), KeyModifiers.None));
            public void Up(Point p) => Surface.RaiseEvent(new PointerReleasedEventArgs(Surface, Pointer, Window, Root(p), 0,
                new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left));
            public void Drag(Point from, Point to) { Down(from); Move(to); Up(to); }
            public void Pick() { Drag(Region.TopLeft, Region.BottomRight); Assert.Equal(Region, Canvas.ImageRegion); }
            public void Dispose() => Window.Close();
        }

        [AvaloniaTheory]
        [InlineData(1, 20, 15, 23, 18, 17, 17)]
        [InlineData(2, 30, 15, 20, 18, 20, 17)]
        [InlineData(3, 40, 15, 20, 18, 23, 17)]
        [InlineData(4, 40, 25, 20, 15, 23, 20)]
        [InlineData(5, 40, 35, 20, 15, 23, 23)]
        [InlineData(6, 30, 35, 20, 15, 20, 23)]
        [InlineData(7, 20, 35, 23, 15, 17, 23)]
        [InlineData(8, 20, 25, 23, 15, 17, 20)]
        public void AllEightRoutedGripsUseDirectionalCursorAndPinOppositeEdges(
            int grip, int x, int y, int left, int top, int width, int height)
        {
            using var editor = new EditorDrag();
            editor.Pick();
            var c = editor.Canvas;
            var before = UndoManager.SerializeDocument(c);
            var gripPoint = new Point(x, y);
            editor.Move(gripPoint, false);
            Assert.Same(c.ImageRegionOutline.GetHandleCursor(grip), c.Cursor);
            editor.Drag(gripPoint, gripPoint + new Vector(3, 3));
            Assert.Equal(new Rect(left, top, width, height), c.ImageRegion);
            Assert.True(c.ImageRegionReady);
            Assert.Equal(8, c.ImageRegionOutline.HandleCount);
            EqualDocs(before, UndoManager.SerializeDocument(c));
        }

        [AvaloniaTheory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public void CancelUnfinishedEditRestoresRectangleEvenAfterLateMouseUp(bool captureLoss, bool sticky)
        {
            using var editor = new EditorDrag();
            var c = editor.Canvas;
            c.KeepDrawingToolSelected = sticky;
            editor.Pick();
            editor.Down(Region.TopLeft);
            editor.Move(new Point(34, 30));
            Assert.NotEqual(Region, c.ImageRegion);
            Assert.True(c.IsToolDragActive);
            if (captureLoss) editor.Pointer.Capture(null);
            else c.CancelCurrentOperation(); // command invoked by the editor's Escape binding
            Dispatcher.UIThread.RunJobs();
            Assert.False(c.IsToolDragActive);
            Assert.False(c.IsMouseCaptured);
            Assert.Equal(ToolType.ImageRegion, c.Tool);
            Assert.Equal(Region, c.ImageRegion);
            editor.Up(new Point(44, 44));
            Assert.Equal(Region, c.ImageRegion);
            c.CancelCurrentOperation(); // subsequent idle cancellation uses the previous policy
            Assert.Null(c.ImageRegion);
            Assert.Equal(sticky ? ToolType.ImageRegion : ToolType.Pointer, c.Tool);
        }

        [AvaloniaTheory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task EditDoesNotTouchClipboardHistoryOrFill_ApplyUsesFinalPixelBounds(bool cut)
        {
            using var editor = new EditorDrag();
            var c = editor.Canvas;
            var path = NewPath();
            var before = UndoManager.SerializeDocument(c);
            var history = c.SerializeHistory().ToJsonString();
            await editor.Window.Clipboard.SetTextAsync("keep-me").ConfigureAwait(true);
            try
            {
                editor.Pick();
                int fillResets = 0;
                c.PropertyChanged += (_, e) =>
                {
                    if (e.Property == DrawingCanvas.ImageRegionReadyProperty && !c.ImageRegionReady)
                        fillResets++; // contract consumed by actual manual-fill checkbox/swatch
                };
                editor.Move(Region.Center, false);
                Assert.Same(CursorResources.Move, c.Cursor);
                editor.Down(Region.Center);
                editor.Move(new Point(34, 28));
                Assert.False(c.ApplyImageRegion(path, cut, Colors.Blue));
                Assert.False(File.Exists(path));
                editor.Up(new Point(34, 28));
                Assert.Equal(new Rect(24,18,20,20), c.ImageRegion);
                editor.Down(new Point(44, 38));
                editor.Up(new Point(50, 42)); // final position may arrive only on button-up
                var final = new Rect(24,18,26,24);
                Assert.Equal(final, c.ImageRegion);
                Assert.Equal(0, fillResets);
                EqualDocs(before, UndoManager.SerializeDocument(c));
                Assert.Equal(history, c.SerializeHistory().ToJsonString());
                Assert.Equal("keep-me", await editor.Window.Clipboard.TryGetTextAsync().ConfigureAwait(true));
                Assert.True(c.ApplyImageRegion(path, cut, Colors.Blue));
                Assert.Null(c.ImageRegion);
                var img = Assert.IsType<GraphicImage>(c.GraphicsList.Last());
                Assert.Equal(final, img.UnrotatedBounds);
                Assert.Equal(cut ? 5 : 4, c.Count);
                if (cut)
                {
                    var cover = Assert.IsType<GraphicFilledRectangle>(c.GraphicsList[3]);
                    Assert.True(cover.IsRegionCover);
                    Assert.Equal(final, cover.UnrotatedBounds);
                    Assert.Equal(Colors.Blue, cover.ObjectColor);
                }
                using (var png = SKBitmap.Decode(path))
                {
                    Assert.Equal(26, png.Width);
                    Assert.Equal(24, png.Height);
                    // Exact raster, handles and border not present even at the four corners.
                    for (int y = 0; y < png.Height; y++)
                        for (int x = 0; x < png.Width; x++)
                            Assert.Equal(x < 16 && y < 17 ? SKColors.Red : new SKColor(32,32,32), png.GetPixel(x,y));
                }
                c.Undo(); EqualDocs(before, UndoManager.SerializeDocument(c));
                c.Redo(); Assert.Equal(final, Assert.IsType<GraphicImage>(c.GraphicsList.Last()).UnrotatedBounds);
            }
            finally { File.Delete(path); }
        }

        [AvaloniaFact]
        public void MoveClampsWithoutShrinking_CrossedGripsStopAtOnePixel_OutsideReplaces()
        {
            using var editor = new EditorDrag();
            var c = editor.Canvas;
            editor.Pick();
            editor.Drag(Region.Center, new Point(-40,-80));
            Assert.Equal(new Rect(0,0,20,20), c.ImageRegion);
            editor.Drag(new Point(10,10), new Point(100,100));
            Assert.Equal(new Rect(60,40,20,20), c.ImageRegion);
            editor.Drag(new Point(60,40), new Point(95,75));
            Assert.Equal(new Rect(79,59,1,1), c.ImageRegion);
            editor.Drag(new Point(79.5,59.5), new Point(10.5,6.5));
            Assert.Equal(new Rect(10,6,1,1), c.ImageRegion);
            editor.Down(new Point(62,42));
            Assert.False(c.ImageRegionReady); // new selection resets fill
            editor.Up(new Point(46,27));
            Assert.Equal(new Rect(46,27,16,15), c.ImageRegion);
            editor.Drag(new Point(46,27), new Point(-50,-50));
            Assert.Equal(new Rect(0,0,62,42), c.ImageRegion);
            editor.Down(new Point(31,21));
            c.Tool = ToolType.Rectangle;
            Assert.False(c.IsMouseCaptured);
            editor.Up(new Point(77,58)); // no ghost object in the new tool after switching mid-drag
            Assert.Null(c.ImageRegion);
            Assert.Equal(3,c.Count);
        }

        [AvaloniaFact]
        public void UndoDuringDragReleasesCaptureAndLateReleaseCannotResurrectTheRectangle()
        {
            using var editor = new EditorDrag();
            var c = editor.Canvas;
            editor.Pick();
            editor.Down(Region.Center);
            editor.Move(new Point(34,28));
            c.Undo(); // undo the test artwork, not a transient region step
            Assert.False(c.IsMouseCaptured);
            Assert.False(c.IsToolDragActive);
            Assert.Null(c.ImageRegion);
            editor.Up(new Point(45,34));
            Assert.Null(c.ImageRegion);
            c.Redo(); // restore artwork and check input ownership is usable again
            editor.Pick();
        }

        [AvaloniaFact]
        public void ActualArtworkViewPaintsAllEightHandlesOnlyForReadyRegion()
        {
            using var editor = new EditorDrag();
            var c = editor.Canvas;
            var target = new Rect(12, 12, 52, 33);
            editor.Down(target.TopLeft); editor.Move(target.BottomRight);
            using var drawing = Frame();
            editor.Up(target.BottomRight);
            using var ready = Frame();
            var accent = GraphicBase.HandleColor;
            var centerColor = new SKColor(accent.R,accent.G,accent.B,accent.A);
            for (int i = 1; i <= 8; i++)
            {
                var grip = c.ImageRegionOutline.GetHandle(i, c.CanvasUiElementScale);
                int x = (int)grip.X, y = (int)grip.Y;
                Assert.Equal(centerColor, ready.GetPixel(x,y));
                Assert.NotEqual(centerColor, drawing.GetPixel(x,y));
            }

            SKBitmap Frame()
            {
                var view = new ArtworkView(c); // the same retained view that paints the canvas
                view.Measure(new Size(80,60)); view.Arrange(new Rect(0,0,80,60));
                using var bitmap = new RenderTargetBitmap(new PixelSize(80,60),new Vector(96,96));
                bitmap.Render(view);
                using var bytes = new MemoryStream();
                bitmap.Save(bytes,PngBitmapEncoderOptions.Default);
                return SKBitmap.Decode(bytes.ToArray());
            }
        }

        [AvaloniaTheory]
        [InlineData(0.5)]
        [InlineData(1)]
        [InlineData(2)]
        public void ResizeHitTargetHasConstantScreenSize(double zoom)
        {
            using var editor = new EditorDrag();
            var c = editor.Canvas;
            editor.Pick();
            c.ContentScale = zoom;
            var edge = new Point(40,25);
            editor.Move(edge + new Vector(5/zoom,0), false);
            Assert.Same(c.ImageRegionOutline.GetHandleCursor(4), c.Cursor);
            editor.Move(edge + new Vector(7/zoom,0), false);
            Assert.Same(CursorResources.Rect, c.Cursor);
        }

        [Fact]
        public void ClipAndHistogramAreDeterministic()
        {
            Assert.Equal(new Rect(-10, -5, 12, 8),
                RegionCapture.ClipToArtwork(new Rect(-50, -50, 52, 53), new Rect(-10, -5, 20, 20)).Value);
            Assert.Null(RegionCapture.ClipToArtwork(new Rect(50, 50, 20, 20), new Rect(0, 0, 20, 20)));
            var colors = new RegionCapture.BackgroundHistogram();
            colors.Add(DesktopColor, 7);
            colors.Add(Color.FromRgb(33, 33, 33), 6);
            colors.Add(Colors.White, 10);
            Assert.Equal(DesktopColor, colors.Dominant(Colors.Black));
            Assert.Equal(Colors.White, new RegionCapture.BackgroundHistogram().Dominant(Colors.White));
        }
    }
}
