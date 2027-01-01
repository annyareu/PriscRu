using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Prisc.Drawing.Graphics;
using Xunit;

namespace Prisc.Drawing.Tests;

public class GraphicFilledRectangleOpacityTests
{
    [AvaloniaFact]
    public void HalfOpacityBlackMaskActuallyDarkensOpaquePixelsWithoutReplacingTheImage()
    {
        Prisc.Config.SettingsRoot.Current ??= new Prisc.Config.SettingsRoot();
        var canvas = new DrawingCanvas { Tool = ToolType.Pointer };
        canvas.GraphicsList.Add(new GraphicFilledRectangle(Colors.White, new Rect(0, 0, 20, 20)));
        var mask = new GraphicFilledRectangle(Colors.Black, new Rect(0, 0, 12, 12)) { FillOpacityPercent = 50 };
        canvas.GraphicsList.Add(mask);
        using var bitmap = canvas.GraphicsList.DrawGraphicsToBitmap(null);
        if (Environment.GetEnvironmentVariable("PRISC_R085_SHADE_PNG") is { } path) bitmap.Save(path, PngBitmapEncoderOptions.Default);
        var pixels = new byte[20 * 20 * 4];
        var pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try { bitmap.CopyPixels(new PixelRect(0, 0, 20, 20), pin.AddrOfPinnedObject(), pixels.Length, 80); }
        finally { pin.Free(); }
        int inside = (4 * 20 + 4) * 4, outside = (16 * 20 + 16) * 4;
        Assert.InRange(pixels[inside], 126, 128);
        Assert.InRange(pixels[inside + 1], 126, 128);
        Assert.InRange(pixels[inside + 2], 126, 128);
        Assert.Equal(255, pixels[inside + 3]);
        Assert.Equal(255, pixels[outside]);
        // The existing ARGB color is authoritative, no competing stored opacity field.
        var restored = Assert.IsType<GraphicFilledRectangle>(Assert.Single(
            GraphicsSerializer.DeserializeFromUtf8Bytes(GraphicsSerializer.SerializeToUtf8Bytes([mask]))));
        Assert.Equal(mask.ObjectColor, restored.ObjectColor);
        Assert.Equal(50d, restored.FillOpacityPercent);
    }
}
