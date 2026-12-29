using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Prisc.Drawing.Graphics;
using Prisc.Drawing.Tools;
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
