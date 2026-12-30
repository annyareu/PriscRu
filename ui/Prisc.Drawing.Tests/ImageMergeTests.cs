using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Prisc.Config;
using Prisc.Drawing.Graphics;
using SkiaSharp;
using Xunit;

namespace Prisc.Drawing.Tests;

public sealed class ImageMergeTests
{
    static ImageMergeTests() => SettingsRoot.Current ??= new SettingsRoot();

    private sealed class Scene : IDisposable
    {
        public readonly DirectoryInfo Directory = System.IO.Directory.CreateTempSubdirectory();
        public readonly DrawingCanvas Canvas = new() { Tool = ToolType.Pointer };
        public readonly string OriginalPath;
        public readonly string MergedPath;
        public readonly GraphicImage Original;
        public Scene(bool cropped = true, bool transparent = false)
        {
            OriginalPath = Path.Combine(Directory.FullName, "original.png");
            MergedPath = Path.Combine(Directory.FullName, "merged.png");
            WritePng(OriginalPath, 300, 240, transparent ? new SKColor(30, 60, 90, 110) : new SKColor(30, 60, 90, 255));
            Original = cropped
                ? new GraphicImage(OriginalPath, new Rect(10, 20, 200, 160), new PixelRect(40, 30, 200, 160))
                : new GraphicImage(OriginalPath, new Size(300, 240));
            Canvas.GraphicsList.Add(Original);
            Canvas.ApplyOriginalImageLock(Original, true);
            Canvas.AddCommandToHistory(false);
        }
        public string WriteOverlay()
        {
            var path = Path.Combine(Directory.FullName, "inserted.png");
            WritePng(path, 24, 16, new SKColor(230, 150, 40, 170));
            return path;
        }
        public void Add(params GraphicBase[] graphics)
        {
            foreach (var g in graphics) Canvas.GraphicsList.Add(g);
            Canvas.AddCommandToHistory(false);
        }
        public void Select(GraphicBase g) => Canvas.SetPanelSelection(g, false);
        public void Dispose() => Directory.Delete(true);
    }

    private static void WritePng(string path, int width, int height, SKColor color)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(color);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = File.Create(path);
        data.SaveTo(stream);
    }

    private static SKColor[] ScenePixels(DrawingCanvas canvas)
    {
        using var bmp = canvas.DrawGraphicsToBitmap();
        using var stream = new MemoryStream();
        bmp.Save(stream, PngBitmapEncoderOptions.Default);
        stream.Position = 0;
        using var decoded = SKBitmap.Decode(stream);
        return decoded.Pixels;
    }

    private static void EqualPixels(SKColor[] a, SKColor[] b)
    {
        Assert.Equal(a.Length, b.Length);
        for (int i = 0; i < a.Length; i++)
        {
            var x = a[i]; var y = b[i];
            Assert.InRange(Math.Abs(x.Red - y.Red), 0, 1);
            Assert.InRange(Math.Abs(x.Green - y.Green), 0, 1);
            Assert.InRange(Math.Abs(x.Blue - y.Blue), 0, 1);
            Assert.InRange(Math.Abs(x.Alpha - y.Alpha), 0, 1);
        }
    }

    [AvaloniaTheory]
    [InlineData("rectangle")]
    [InlineData("inserted")]
    [InlineData("text")]
    [InlineData("note")]
    public void MergeOnlySelectedIntoNativeCrop_PreservesPixelsIdentityGeometryAndHistoryOnReopen(string kind)
    {
        using var s = new Scene();
        var originalBytes = File.ReadAllBytes(s.OriginalPath);
        var baseCrop = s.Original.Crop;
        var baseBounds = s.Original.Bounds;
        var id = s.Original.Id;
        GraphicBase overlay = kind switch
        {
            "inserted" => new GraphicImage(s.WriteOverlay(), new Rect(95, 70, 42, 28), default, angle: 12) { OpacityPercent = 75 },
            "text" => new GraphicText(Colors.Black, 1, new Point(95, 75), body: "AB"),
            "note" => new GraphicStickyNote(Colors.Yellow, new Point(115, 90), scale: .35, body: "A"),
            _ => new GraphicFilledRectangle(Color.FromArgb(160, 240, 40, 40), new Rect(95, 70, 42, 28))
        };
        var other = new GraphicFilledRectangle(Colors.Green, new Rect(20, 30, 18, 12));
        // A disjoint intervening layer is kept as an independent graphic.
        s.Add(other, overlay);
        s.Select(overlay);
        var before = ScenePixels(s.Canvas);
        var overlayId = overlay.Id;
        Assert.Equal(ImageMergeBlock.None, s.Canvas.CheckMergeIntoImage(s.Original));
        Assert.Equal(ImageMergeBlock.None, s.Canvas.MergeIntoImage(s.Original, s.MergedPath));
        Assert.Equal(2, s.Canvas.Count);
        Assert.Same(s.Original, s.Canvas.GraphicsList[0]);
        Assert.Same(other, s.Canvas.GraphicsList[1]);
        Assert.Equal(id, s.Original.Id);
        Assert.Equal(baseCrop, s.Original.Crop);
        Assert.Equal(baseBounds, s.Original.Bounds);
        Assert.True(s.Original.Locked);
        Assert.Equal(s.MergedPath, s.Original.BitmapFilePath);
        Assert.Equal(originalBytes, File.ReadAllBytes(s.OriginalPath));
        EqualPixels(before, ScenePixels(s.Canvas));
        using (var merged = SKBitmap.Decode(s.MergedPath))
        {
            Assert.Equal(300, merged.Width);
            Assert.Equal(240, merged.Height);
            Assert.Equal(new SKColor(30, 60, 90, 255), merged.GetPixel(2, 2)); // outside crop
        }
        s.Canvas.Undo();
        Assert.Equal(s.OriginalPath, s.Original.BitmapFilePath);
        Assert.Contains(s.Canvas.GraphicsList, g => g.Id == overlayId);
        EqualPixels(before, ScenePixels(s.Canvas));
        s.Canvas.Redo();
        Assert.Equal(s.MergedPath, s.Original.BitmapFilePath);
        Assert.DoesNotContain(s.Canvas.GraphicsList, g => g.Id == overlayId);
        EqualPixels(before, ScenePixels(s.Canvas));

        var document = UndoManager.SerializeDocument(s.Canvas);
        var history = (JsonObject)JsonNode.Parse(s.Canvas.SerializeHistory().ToJsonString());
        var reopened = new DrawingCanvas();
        reopened.RestoreState(document);
        Assert.True(reopened.TryRestoreHistory(history, document));
        var newSource = Assert.IsType<GraphicImage>(reopened.GraphicsList[0]);
        Assert.Equal(id, newSource.Id);
        Assert.Equal(s.MergedPath, newSource.BitmapFilePath);
        EqualPixels(before, ScenePixels(reopened));
        reopened.Undo();
        Assert.Equal(s.OriginalPath, newSource.BitmapFilePath);
        Assert.Contains(reopened.GraphicsList, g => g.Id == overlayId);
        EqualPixels(before, ScenePixels(reopened));
    }

    [AvaloniaTheory]
    [InlineData(ObscureMode.Solid)]
    [InlineData(ObscureMode.Mosaic)]
    [InlineData(ObscureMode.Blur)]
    public void UnrelatedEditableRedactionRemainsSeparateAndProtected(ObscureMode mode)
    {
        using var s = new Scene();
        var overlay = new GraphicFilledRectangle(Colors.Red, new Rect(155, 125, 35, 25));
        var mask = new GraphicImage.ObscuredShape(new Point(47, 37), new Point(87, 37),
            new Point(87, 77), new Point(47, 77), 10, mode, "test-mask", true);
        s.Original.ObscuredShapes = new[] { mask };
        s.Add(overlay); s.Select(overlay);
        var before = ScenePixels(s.Canvas);
        Assert.Equal(ImageMergeBlock.None, s.Canvas.MergeIntoImage(s.Original, s.MergedPath));
        Assert.Equal(mask, Assert.Single(s.Original.ObscuredShapes));
        EqualPixels(before, ScenePixels(s.Canvas));
        s.Canvas.Undo();
        Assert.Equal(mask, Assert.Single(s.Original.ObscuredShapes));
        EqualPixels(before, ScenePixels(s.Canvas));
    }

    [AvaloniaFact]
    public void RoundedWindowCaptureRetainsEditableCorners()
    {
        using var s = new Scene();
        s.Original.CornerRadius = 24;
        var overlay = new GraphicFilledRectangle(Colors.Red, new Rect(11, 21, 12, 12));
        s.Add(overlay); s.Select(overlay);
        Assert.Equal(ImageMergeBlock.OutsideSource, s.Canvas.CheckMergeIntoImage(s.Original));
        overlay.Move(70, 50);
        s.Canvas.AddCommandToHistory(false);
        var before = ScenePixels(s.Canvas);
        Assert.Equal(ImageMergeBlock.None, s.Canvas.MergeIntoImage(s.Original, s.MergedPath));
        Assert.Equal(24, s.Original.CornerRadius);
        EqualPixels(before, ScenePixels(s.Canvas));
    }

    [AvaloniaFact]
    public void CursorRemainsSeparateAndVisibleOrHidden_OverlapIsRejected()
    {
        using var s = new Scene();
        var cursorPath = Path.Combine(s.Directory.FullName, "cursor.png");
        WritePng(cursorPath, 20, 20, new SKColor(255, 255, 255, 255));
        s.Original.CursorFilePath = cursorPath;
        s.Original.CursorPosition = new PixelRect(110, 80, 20, 20);
        s.Original.CursorVisible = true;
        var overlay = new GraphicFilledRectangle(Colors.Red, new Rect(80, 70, 30, 20));
        s.Add(overlay); s.Select(overlay);
        Assert.Equal(ImageMergeBlock.CursorOverlap, s.Canvas.CheckMergeIntoImage(s.Original));
        s.Original.CursorVisible = false;
        Assert.Equal(ImageMergeBlock.CursorOverlap, s.Canvas.CheckMergeIntoImage(s.Original));
        overlay.Move(70, 40);
        s.Canvas.AddCommandToHistory(false);
        var before = ScenePixels(s.Canvas);
        Assert.Equal(ImageMergeBlock.None, s.Canvas.MergeIntoImage(s.Original, s.MergedPath));
        Assert.False(s.Original.CursorVisible);
        Assert.Equal(cursorPath, s.Original.CursorFilePath);
        Assert.Equal(new PixelRect(110, 80, 20, 20), s.Original.CursorPosition);
        EqualPixels(before, ScenePixels(s.Canvas));
        s.Original.CursorVisible = true;
        Assert.False(before.SequenceEqual(ScenePixels(s.Canvas)));
    }

    [AvaloniaFact]
    public void TransparentSourceWithTranslucentFillPreservesAlphaAndNewBackground()
    {
        using var s = new Scene(transparent: true);
        var overlay = new GraphicFilledRectangle(Color.FromArgb(110, 200, 30, 80), new Rect(80, 70, 45, 28));
        s.Add(overlay); s.Select(overlay);
        s.Canvas.ArtworkBackground = Colors.Transparent;
        var transparent = ScenePixels(s.Canvas);
        s.Canvas.ArtworkBackground = Colors.White;
        var onWhite = ScenePixels(s.Canvas);
        s.Canvas.ArtworkBackground = Colors.Black;
        var onBlack = ScenePixels(s.Canvas);
        Assert.Equal(ImageMergeBlock.None, s.Canvas.MergeIntoImage(s.Original, s.MergedPath));
        EqualPixels(onBlack, ScenePixels(s.Canvas));
        s.Canvas.ArtworkBackground = Colors.White;
        EqualPixels(onWhite, ScenePixels(s.Canvas));
        s.Canvas.ArtworkBackground = Colors.Transparent;
        var after = ScenePixels(s.Canvas);
        Assert.Equal(transparent.Length, after.Length);
        static int P(byte value, byte alpha) => (value * alpha + 127) / 255;
        for (int i = 0; i < transparent.Length; i++)
        {
            var a = transparent[i]; var b = after[i];
            Assert.InRange(Math.Abs(a.Alpha - b.Alpha), 0, 1);
            Assert.InRange(Math.Abs(P(a.Red, a.Alpha) - P(b.Red, b.Alpha)), 0, 1);
            Assert.InRange(Math.Abs(P(a.Green, a.Alpha) - P(b.Green, b.Alpha)), 0, 1);
            Assert.InRange(Math.Abs(P(a.Blue, a.Alpha) - P(b.Blue, b.Alpha)), 0, 1);
        }
    }

    [AvaloniaFact]
    public void BackdropDependentMarkerOnTransparentSourceCannotSilentlyChangeVisual()
    {
        using var s = new Scene(transparent: true);
        var marker = new GraphicHighlighter(Color.FromArgb(180, 230, 230, 30), 12, new Point(80, 80), 42)
        {
            Samples = new[] { new GraphicBrush.Sample(new Point(0, 0), 0),
                new GraphicBrush.Sample(new Point(60, 14), 30), new GraphicBrush.Sample(new Point(75, 12), 60) }
        };
        s.Add(marker); s.Select(marker);
        s.Canvas.ArtworkBackground = Colors.White;
        var before = ScenePixels(s.Canvas);
        Assert.Equal(ImageMergeBlock.VisualConflict, s.Canvas.MergeIntoImage(s.Original, s.MergedPath));
        Assert.False(File.Exists(s.MergedPath));
        Assert.Equal(s.OriginalPath, s.Original.BitmapFilePath);
        Assert.Equal(2, s.Canvas.Count);
        EqualPixels(before, ScenePixels(s.Canvas));
    }

    [AvaloniaFact]
    public void MarkerBlendOnOpaqueSourceMergesWithActualPaperResult()
    {
        using var s = new Scene();
        var marker = new GraphicHighlighter(Color.FromArgb(180, 230, 230, 30), 12, new Point(80, 80), 42)
        {
            Samples = new[] { new GraphicBrush.Sample(new Point(0, 0), 0),
                new GraphicBrush.Sample(new Point(60, 14), 30), new GraphicBrush.Sample(new Point(75, 12), 60) }
        };
        s.Add(marker); s.Select(marker);
        var before = ScenePixels(s.Canvas);
        Assert.Equal(ImageMergeBlock.None, s.Canvas.MergeIntoImage(s.Original, s.MergedPath));
        EqualPixels(before, ScenePixels(s.Canvas));
    }

    [AvaloniaFact]
    public void CannotSilentlyChangeZOrderOrOverwriteSource()
    {
        using var s = new Scene();
        var under = new GraphicFilledRectangle(Colors.Green, new Rect(90, 70, 50, 40));
        var overlay = new GraphicFilledRectangle(Colors.Red, new Rect(95, 75, 35, 25));
        s.Add(under, overlay); s.Select(overlay);
        var doc = UndoManager.SerializeDocument(s.Canvas).ToJsonString();
        Assert.Equal(ImageMergeBlock.LayerOrder, s.Canvas.MergeIntoImage(s.Original, s.MergedPath));
        Assert.False(File.Exists(s.MergedPath));
        Assert.Equal(doc, UndoManager.SerializeDocument(s.Canvas).ToJsonString());
        under.Hidden = true;
        Assert.Equal(ImageMergeBlock.LayerOrder, s.Canvas.CheckMergeIntoImage(s.Original));
        under.Move(70, 60);
        s.Canvas.AddCommandToHistory(false);
        var originalBytes = File.ReadAllBytes(s.OriginalPath);
        Assert.Throws<IOException>(() => s.Canvas.MergeIntoImage(s.Original, s.OriginalPath));
        Assert.Equal(originalBytes, File.ReadAllBytes(s.OriginalPath));
        Assert.Equal(3, s.Canvas.Count);
    }

    [AvaloniaFact]
    public void ProtectedSourceAndOutsideBoundsRefuseWithoutChangingHistory()
    {
        using var s = new Scene();
        var overlay = new GraphicFilledRectangle(Colors.Red, new Rect(190, 130, 50, 30));
        s.Add(overlay); s.Select(overlay);
        Assert.Equal(ImageMergeBlock.OutsideSource, s.Canvas.CheckMergeIntoImage(s.Original));
        overlay.Move(-80, -40);
        s.Original.ObscuredShapes = new[] { new GraphicImage.ObscuredShape(new Point(115, 95), new Point(160, 95),
            new Point(160, 140), new Point(115, 140), 10, ObscureMode.Solid) };
        s.Canvas.AddCommandToHistory(false);
        var initial = UndoManager.SerializeDocument(s.Canvas).ToJsonString();
        Assert.Equal(ImageMergeBlock.ProtectedSource, s.Canvas.MergeIntoImage(s.Original, s.MergedPath));
        Assert.False(File.Exists(s.MergedPath));
        Assert.Equal(initial, UndoManager.SerializeDocument(s.Canvas).ToJsonString());
    }
}
