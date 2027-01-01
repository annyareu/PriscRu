using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Prisc.Config;
using Prisc.Drawing.Graphics;
using Prisc.Imaging;
using SkiaSharp;
using Xunit;

namespace Prisc.Drawing.Tests;

public sealed class ClipboardSelectionRenderTests
{
    static ClipboardSelectionRenderTests() => SettingsRoot.Current ??= new SettingsRoot();
    static SKBitmap Decode(Bitmap bitmap)
    {
        using var buffer = new MemoryStream();
        bitmap.Save(buffer, PngBitmapEncoderOptions.Default);
        return SKBitmap.Decode(buffer.ToArray());
    }

    [AvaloniaFact]
    public void ArrowAloneOverOpaqueBackgroundCopiesOnlyArrowAndAlpha()
    {
        var bg = new GraphicFilledRectangle(Colors.Fuchsia, new Rect(0,0,180,120));
        var arrow = new GraphicArrow(Colors.Lime, 3, new Point(43.2,36.4), new Point(80.2,55.4)) { IsSelected = true };
        GraphicBase[] scene = [bg, arrow];
        var picked = scene.Where(g => g.IsSelected).ToArray();
        using var whole = GraphicCollection.DrawGraphicsRegionToBitmap(scene, new Rect(0,0,180,120), null);
        using var selected = GraphicCollection.RenderClipboardSelection(picked);
        using var a = Decode(selected); using var b = Decode(whole);
        Assert.True(a.Width < b.Width && a.Height < b.Height);
        Assert.Contains(a.Pixels, px => px.Alpha == 0);
        Assert.Contains(a.Pixels, px => px.Green > 220 && px.Alpha > 220);
        Assert.DoesNotContain(a.Pixels, px => px.Red > 200 && px.Blue > 200 && px.Alpha > 200);
        Assert.Contains(b.Pixels, px => px.Red > 200 && px.Blue > 200);
        Assert.IsType<GraphicArrow>(Assert.Single(GraphicsSerializer.DeserializeFromUtf8Bytes(
            GraphicsSerializer.SerializeToUtf8Bytes(picked))));
    }

    [AvaloniaFact]
    public void AShadowCanExtendBeyondTheObjectWithoutClipping()
    {
        var g = new GraphicFilledRectangle(Colors.Lime, new Rect(10,10,20,20)) { DropShadowEffect = true };
        using var rendered = GraphicCollection.RenderClipboardSelection([g]);
        using var image = Decode(rendered);
        Assert.True(image.Width > 20 && image.Height > 20);
        Assert.Equal(0, image.GetPixel(0,0).Alpha);
        Assert.Contains(image.Pixels, p => p.Alpha > 1 && p.Alpha < 128 && p.Green < 8);
    }

    [AvaloniaFact]
    public void MultipleSelectionKeepsOriginalOrderAndExcludesUnselectedOverlapAndHiddenBounds()
    {
        var green = new GraphicFilledRectangle(Colors.Lime, new Rect(22,20,20,20));
        var red = new GraphicFilledRectangle(Colors.Red, new Rect(20,20,25,25));
        var hidden = new GraphicFilledRectangle(Colors.Blue, new Rect(700,300,100,100)) { Hidden = true };
        using var selected = GraphicCollection.RenderClipboardSelection([red,green,hidden]);
        using var image = Decode(selected);
        Assert.True(image.Width < 60 && image.Height < 60);
        Assert.Contains(image.Pixels, p => p.Red > 245 && p.Green < 4 && p.Alpha == 255);
        var center = image.GetPixel(image.Width / 2, image.Height / 2);
        Assert.True(center.Green > 245 && center.Red < 4 && center.Alpha == 255);
        Assert.Null(GraphicCollection.RenderClipboardSelection([hidden]));
        Assert.Null(GraphicCollection.RenderClipboardSelection([]));
    }

    [AvaloniaFact]
    public void MixedArrowAndCroppedRasterLeaveTransparentGapAndExcludeTheWholeScreen()
    {
        using var temp = new TemporaryRaster();
        var bg = new GraphicFilledRectangle(Colors.Fuchsia, new Rect(0,0,180,120));
        var raster = new GraphicImage(temp.Path, new Rect(12,12,16,12), new PixelRect(4,4,16,12)) { IsSelected = true };
        var arrow = new GraphicArrow(Colors.Lime, 3, new Point(50,30), new Point(73,45)) { IsSelected = true };
        GraphicBase[] scene = [bg, raster, arrow];
        using var rendered = GraphicCollection.RenderClipboardSelection(scene.Where(g => g.IsSelected).ToArray());
        using var pixels = Decode(rendered);
        Assert.True(pixels.Width < 100 && pixels.Height < 70);
        Assert.Equal(0, pixels.GetPixel(25, 4).Alpha); // the fully opaque magenta background must not leak
        Assert.Contains(pixels.Pixels, p => p.Alpha == 255 && p.Green > 220 && p.Red < 10);
        Assert.Contains(pixels.Pixels, p => p.Alpha == 255 && p.Green < 10 && p.Red < 10);
        Assert.DoesNotContain(pixels.Pixels, p => p.Red > 200 && p.Blue > 200 && p.Green < 10 && p.Alpha > 200);
        var encoded = ImageSaveEncoder.Encode(pixels, new ImageSavePreset { Format = ImageSaveFormat.Jpeg, Quality = 96 });
        using var jpeg = ImageSaveEncoder.Decode(encoded.Data);
        var gap = jpeg.GetPixel(25,4);
        Assert.True(gap.Red > 230 && gap.Green > 230 && gap.Blue > 230); // configured JPEG flattens to white, never magenta
        using var exact = SKBitmap.Decode(ImageSaveEncoder.EncodePng(pixels));
        Assert.Equal(pixels.Pixels.ToArray(), exact.Pixels.ToArray());
    }

    [AvaloniaFact]
    public void SelectedRasterOriginalPixelsSurviveDownscaledExternalJpegAndSourceDeletion()
    {
        using var tmp = new TemporaryRaster();
        var raster = new GraphicImage(tmp.Path, new Size(32, 24));
        using var selection = GraphicCollection.RenderClipboardSelection([raster]);
        using var source = Decode(selection);
        var original = ImageSaveEncoder.EncodePng(source);
        var preset = new ImageSavePreset { Format = ImageSaveFormat.Jpeg, ScalePercent = 50, Quality = 55 };
        var external = ImageSaveEncoder.Encode(source, preset);
        File.Delete(tmp.Path);
        using var restored = SKBitmap.Decode(original);
        using var jpeg = ImageSaveEncoder.Decode(external.Data);
        Assert.Equal(source.Width, restored.Width); Assert.Equal(source.Height, restored.Height);
        Assert.Equal(source.Pixels.ToArray(), restored.Pixels.ToArray());
        Assert.Contains(restored.Pixels, p => p.Alpha == 0);
        Assert.True(jpeg.Width < restored.Width && jpeg.Height < restored.Height);
        Assert.All(jpeg.Pixels, p => Assert.Equal(255, p.Alpha));
    }

    [AvaloniaFact]
    public async Task HeadlessClipboardSingleWriteKeepsExternalAndPrivatePixelVersionsSeparate()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Headless backend test must not touch the user's Win32 clipboard.");
        var window = new Window();
        window.Show();
        try {
            var clipboard = window.Clipboard;
            var bytes = new byte[] { 91, 93 }; // independent editable representation
            using var src = new SKBitmap(32, 24);
            src.Erase(SKColors.Transparent); src.SetPixel(15, 7, SKColors.Blue);
            using var downsample = new SKBitmap(8, 6);
            downsample.Erase(SKColors.White);
            var original = ImageSaveEncoder.EncodePng(src);
            var exported = ImageSaveEncoder.EncodePng(downsample);
            Assert.True(await ClipboardImpl.SetClipboardCanvasData(clipboard, null, exported, bytes, null, () => true, original).ConfigureAwait(true));
            var format = DataFormat.CreateBytesPlatformFormat(OperatingSystem.IsMacOS() ? "public.png" : "image/png");
            Assert.Equal(exported, await clipboard.TryGetValueAsync(format).ConfigureAwait(true));
            var (exact, graphics) = await ClipboardImpl.GetClipboardCanvasData(clipboard, () => true, preferExactSelection: true).ConfigureAwait(true);
            using (exact) {
                Assert.NotNull(exact);
                using var restored = Decode(exact);
                Assert.Equal(src.Pixels.ToArray(), restored.Pixels.ToArray());
                Assert.Equal(bytes, graphics);
            }
            Assert.False(await ClipboardImpl.SetClipboardCanvasData(clipboard, null, original, null, null, () => false, exported).ConfigureAwait(true));
            Assert.Equal(exported, await clipboard.TryGetValueAsync(format).ConfigureAwait(true));
        } finally { window.Close(); }
    }

    private sealed class TemporaryRaster : IDisposable
    {
        public readonly string Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid()+".png");
        public TemporaryRaster()
        {
            using var bmp = new SKBitmap(32, 24);
            bmp.Erase(new SKColor(0, 0, 0, 0));
            for (var y = 2; y < 22; y++)
                for (var x = 2; x < 30; x++)
                    bmp.SetPixel(x, y, ((x+y)%2)==0 ? SKColors.Black : SKColors.White);
            File.WriteAllBytes(Path, ImageSaveEncoder.EncodePng(bmp));
        }
        public void Dispose() => File.Delete(Path);
    }
}
