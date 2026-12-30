using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Prisc.Config;
using Prisc.Drawing.Graphics;
using SkiaSharp;
using Xunit;

namespace Prisc.Drawing.Tests;

public sealed class ObscureObjectTests
{
    static ObscureObjectTests() => SettingsRoot.Current ??= new SettingsRoot();

    private static void CreateImage(string path, int width = 140, int height = 100)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.White);
        using var raster = SKImage.FromBitmap(bitmap);
        using var encoded = raster.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = File.Create(path);
        encoded.SaveTo(stream);
    }

    private static void Drag(DrawingCanvas canvas, Window window, Point a, Point b, KeyModifiers modifiers = KeyModifiers.None)
    {
        var pointer = new Pointer(42, PointerType.Mouse, true);
        var source = canvas.Children[0];
        Point Root(Point p) => canvas.TranslatePoint(p, window) ?? p;
        source.RaiseEvent(new PointerPressedEventArgs(source, pointer, window, Root(a), 0,
            new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), modifiers, 1));
        source.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, source, pointer, window, Root(b), 1,
            new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other), modifiers));
        source.RaiseEvent(new PointerReleasedEventArgs(source, pointer, window, Root(b), 2,
            new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), modifiers, MouseButton.Left));
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void ActualPointer_SelectMoveLockEditAndDelete_OnlyOneEmbeddedEffect()
    {
        var dir = Directory.CreateTempSubdirectory();
        var path = Path.Combine(dir.FullName, "white.png");
        CreateImage(path);
        var settings = SavedToolSettings.CreateDefault(ToolType.Pixelate);
        settings.ObscureMode = ObscureMode.Solid;
        settings.BlurRadius = 8;
        var canvas = new DrawingCanvas { ToolSettingsResolver = _ => settings, KeepDrawingToolSelected = true, Tool = ToolType.Pixelate };
        var image = new GraphicImage(path, new Rect(50, 50, 560, 400), default) { Locked = true };
        canvas.GraphicsList.Add(image);
        canvas.AddCommandToHistory(false);
        var window = new Window { Width = 800, Height = 600, Content = canvas };
        window.Show(); Dispatcher.UIThread.RunJobs();
        try
        {
            Drag(canvas, window, new Point(90, 90), new Point(250, 210));
            canvas.ObscureMode = ObscureMode.Mosaic;
            Drag(canvas, window, new Point(190, 160), new Point(350, 280));
            Assert.Equal(2, image.ObscuredShapes.Length);
            var first = image.ObscuredShapes[0]; var second = image.ObscuredShapes[1];
            Assert.NotEqual(first.OperationId, second.OperationId);

            canvas.Tool = ToolType.Pointer;
            Drag(canvas, window, new Point(130, 130), new Point(130, 130));
            var selected = Assert.IsType<GraphicObscureHandle>(Assert.Single(canvas.GraphicsList.SelectedItems));
            Assert.False(image.IsSelected);
            Assert.Equal(Skill.ObscureMode | Skill.BlurRadius | Skill.BlurFeather, canvas.SubjectSkill);
            Assert.Equal(ObscureMode.Solid, selected.ObscureMode);
            Assert.Single(canvas.GraphicsList.GetGraphicList(false)); // handle is chrome, not persisted artwork

            Drag(canvas, window, new Point(220, 185), new Point(220, 185), KeyModifiers.Alt);
            Assert.Equal(ObscureMode.Mosaic,
                Assert.IsType<GraphicObscureHandle>(Assert.Single(canvas.GraphicsList.SelectedItems)).ObscureMode);
            Drag(canvas, window, new Point(130, 130), new Point(130, 130));
            Assert.Equal(ObscureMode.Solid,
                Assert.IsType<GraphicObscureHandle>(Assert.Single(canvas.GraphicsList.SelectedItems)).ObscureMode);

            Assert.True(canvas.CommandLock.CanExecute(null));
            canvas.CommandLock.Executed(null);
            Assert.True(image.ObscuredShapes[0].Locked);
            Assert.False(image.ObscuredShapes[1].Locked);
            var locked = image.ObscuredShapes[0];
            Drag(canvas, window, new Point(130, 130), new Point(160, 150));
            Assert.Equal(locked, image.ObscuredShapes[0]);
            Assert.Equal(second, image.ObscuredShapes[1]);

            Assert.True(canvas.CommandUnlock.CanExecute(null));
            canvas.CommandUnlock.Executed(null);
            Drag(canvas, window, new Point(130, 130), new Point(170, 150));
            var moved = image.ObscuredShapes[0];
            Assert.Equal(first.P0 + new Vector(10, 5), moved.P0);
            Assert.Equal(second, image.ObscuredShapes[1]);
            Assert.Equal(new Rect(50, 50, 560, 400), image.UnrotatedBounds);
            canvas.Undo();
            Assert.Equal(first, image.ObscuredShapes[0]);
            canvas.Redo();
            Assert.Equal(moved, image.ObscuredShapes[0]);

            Drag(canvas, window, new Point(170, 150), new Point(170, 150));
            var movedHandle = Assert.IsType<GraphicObscureHandle>(Assert.Single(canvas.GraphicsList.SelectedItems));
            var corner = movedHandle.GetHandle(5, canvas.CanvasUiElementScale);
            Drag(canvas, window, corner, corner + new Vector(20, 12));
            Assert.Equal(moved.P0, image.ObscuredShapes[0].P0);
            Assert.Equal(moved.P2 + new Vector(5, 3), image.ObscuredShapes[0].P2);
            Assert.Equal(second, image.ObscuredShapes[1]);
            canvas.Undo(); Assert.Equal(moved, image.ObscuredShapes[0]);
            Drag(canvas, window, new Point(170, 150), new Point(170, 150));
            Assert.IsType<GraphicObscureHandle>(Assert.Single(canvas.GraphicsList.SelectedItems));
            canvas.BlurRadius = 21;
            Assert.Equal(21d, image.ObscuredShapes[0].BlurRadius);
            Assert.Equal(second, image.ObscuredShapes[1]);
            canvas.Delete();
            Assert.Equal(second, Assert.Single(image.ObscuredShapes));
            Assert.Single(canvas.GraphicsList.GetGraphicList(false));
            canvas.Undo();
            Assert.Equal(2, image.ObscuredShapes.Length);
            Assert.Equal(21d, image.ObscuredShapes[0].BlurRadius);

            // A geometry tool draws OVER the mask without silently moving the selected image or
            // the mask. Only Pointer is allowed to select a redaction.
            var effects = image.ObscuredShapes.ToArray();
            canvas.Tool = ToolType.Arrow;
            Drag(canvas, window, new Point(160, 150), new Point(260, 185));
            Assert.Equal(effects, image.ObscuredShapes);
            Assert.Single(canvas.GraphicsList.GetGraphicList(false).OfType<GraphicArrow>());
        }
        finally { window.Close(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public void Overlap_PreservesBlackPixels_AndMaskDataRemainsInSerializedImage()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(dir.FullName, "white.png");
            CreateImage(path);
            var canvas = new DrawingCanvas { Tool = ToolType.None };
            var img = new GraphicImage(path, new Rect(0, 0, 140, 100), default);
            img.AddObscuredArea(new Rect(25, 20, 50, 40), 8, ObscureMode.Solid, "first");
            img.AddObscuredArea(new Rect(40, 30, 70, 50), 8, ObscureMode.Mosaic, "second");
            img.AddObscuredArea(new Rect(35, 25, 80, 65), 4, ObscureMode.Blur, "third");
            canvas.GraphicsList.Add(img);
            using (var result = canvas.GraphicsList.DrawGraphicsToBitmap(Brushes.Transparent))
            {
                var pixel = new byte[4];
                var pin = GCHandle.Alloc(pixel, GCHandleType.Pinned);
                try
                {
                    result.CopyPixels(new PixelRect(45, 35, 1, 1), pin.AddrOfPinnedObject(), 4, 4);
                    Assert.Equal(new byte[] { 0, 0, 0, 255 }, pixel);
                    result.CopyPixels(new PixelRect(5, 5, 1, 1), pin.AddrOfPinnedObject(), 4, 4);
                    Assert.Equal(new byte[] { 255, 255, 255, 255 }, pixel);
                }
                finally { pin.Free(); }
            }
            var restored = Assert.IsType<GraphicImage>(Assert.Single(GraphicsSerializer.DeserializeFromUtf8Bytes(
                GraphicsSerializer.SerializeToUtf8Bytes(canvas.GraphicsList.GetGraphicList(false)))));
            Assert.Equal(img.ObscuredShapes, restored.ObscuredShapes);
        }
        finally { dir.Delete(true); }
    }

    [AvaloniaFact]
    public void OneOperationAcrossMultipleImages_IsIndependentlyLockedAndRemappedBySelection()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(dir.FullName, "white.png");
            CreateImage(path);
            var canvas = new DrawingCanvas { Tool = ToolType.Pointer };
            var a = new GraphicImage(path, new Rect(0, 0, 140, 100), default);
            var b = new GraphicImage(path, new Rect(40, 0, 140, 100), default);
            // Enclosing the image should also mask it; the former corner-only check missed it.
            a.AddObscuredArea(new Rect(-1, -1, 190, 120), 8, ObscureMode.Blur, "group");
            b.AddObscuredArea(new Rect(-1, -1, 190, 120), 8, ObscureMode.Blur, "group");
            canvas.GraphicsList.Add(a); canvas.GraphicsList.Add(b);
            canvas.AddCommandToHistory(false);
            Assert.IsType<GraphicObscureHandle>(canvas.ResolveObscureSelection(b, new Point(60, 30)));
            canvas.SetSelectionLocked(true);
            Assert.True(Assert.Single(a.ObscuredShapes).Locked);
            Assert.True(Assert.Single(b.ObscuredShapes).Locked);
            canvas.Undo();
            Assert.False(Assert.Single(a.ObscuredShapes).Locked);
            Assert.False(Assert.Single(b.ObscuredShapes).Locked);
        }
        finally { dir.Delete(true); }
    }
}
