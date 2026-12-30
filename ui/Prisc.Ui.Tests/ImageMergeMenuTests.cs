using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Prisc.Config;
using Prisc.Drawing;
using Prisc.Drawing.Graphics;
using Prisc.Localization;
using Prisc.UI;
using Xunit;

namespace Prisc.Ui.Tests;

[Collection(HeadlessApp.Collection)]
public sealed class ImageMergeMenuTests
{
    [AvaloniaFact]
    public void ActualContextMenuSelectsOverlayAndRoutesSingleMerge()
    {
        var before = SettingsRoot.Current;
        SettingsRoot.Current = new SettingsRoot();
        PriscRuAcceptanceLocalizationTests.IncludeApplicationResources();
        var dir = Directory.CreateTempSubdirectory();
        var sourcePath = Path.Combine(dir.FullName, "source.png");
        // This UI suite deliberately uses Avalonia's dummy drawing backend, which
        // reports a 1x1 decoded bitmap regardless of file size. Test the actual routed
        // context-menu semantics with a real 1x1 fixture; Drawing tests use real Skia pixels.
        using (var bitmap = new SkiaSharp.SKBitmap(1, 1))
        {
            bitmap.Erase(SkiaSharp.SKColors.White);
            using var image = SkiaSharp.SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            using var stream = File.Create(sourcePath);
            data.SaveTo(stream);
        }
        var canvas = new DrawingCanvas { Tool = ToolType.Pointer };
        var original = new GraphicImage(sourcePath, new Size(1, 1));
        var overlay = new GraphicFilledRectangle(Colors.Red, new Rect(0, 0, 1, 1));
        canvas.GraphicsList.Add(original);
        canvas.GraphicsList.Add(overlay);
        int clicked = 0;
        var item = EditorWindow.AttachMergeIntoImageMenu(canvas, () => original,
            (_, _) => { Assert.Same(overlay, Assert.Single(canvas.GraphicsList.SelectedItems)); clicked++; });
        var window = new Window { Width = 600, Height = 400, Content = canvas };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var point = new Point(.5, .5);
            var pointer = new Pointer(24, PointerType.Mouse, true);
            var rootPoint = canvas.TranslatePoint(point, window) ?? point;
            var source = canvas.Children[0];
            source.RaiseEvent(new PointerPressedEventArgs(source, pointer, window, rootPoint, 0,
                new PointerPointProperties(RawInputModifiers.RightMouseButton, PointerUpdateKind.RightButtonPressed),
                KeyModifiers.None, 1));
            Assert.Same(overlay, Assert.Single(canvas.GraphicsList.SelectedItems));
            Assert.True(canvas.CheckMergeIntoImage(original) == ImageMergeBlock.None,
                $"Eligibility {canvas.CheckMergeIntoImage(original)}: {original.BitmapPixelWidth}x{original.BitmapPixelHeight}, {original.UnrotatedBounds}, {original.Crop}");
            canvas.ContextMenu.Open(canvas);
            Dispatcher.UIThread.RunJobs();
            Assert.True(item.IsVisible);
            Assert.True(item.IsEnabled, "Eligibility=" + canvas.CheckMergeIntoImage(original)
                + "; tooltip=" + ToolTip.GetTip(item));
            Assert.Equal(EditorText.T("Extra_MergeIntoImage"), item.Header);
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Equal(1, clicked);
            canvas.ContextMenu.Close();
            canvas.UnselectAll();
            canvas.ContextMenu.Open(canvas);
            Dispatcher.UIThread.RunJobs();
            Assert.False(item.IsVisible);
        }
        finally
        {
            canvas.ContextMenu.Close();
            window.Close();
            dir.Delete(true);
            SettingsRoot.Current = before;
        }
    }
}
