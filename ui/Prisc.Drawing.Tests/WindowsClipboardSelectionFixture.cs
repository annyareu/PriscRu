using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Prisc.Config;
using Prisc.Drawing.Graphics;
using Xunit;

namespace Prisc.Drawing.Tests;

// Only invoked explicitly from windows_selection_clipboard.ps1 on a disposable CI runner.
// This fixture publishes synthetic data. The separate Win32 reader never uses the Prisc format.
public sealed class WindowsClipboardSelectionFixture
{
    [AvaloniaFact]
    public async Task PublishSyntheticSelectedArrowToExternalReader()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() &&
            Environment.GetEnvironmentVariable("PRISC_DISPOSABLE_CLIPBOARD_TEST") == "1",
            "Only the isolated Windows external-clipboard acceptance script opts in.");
        SettingsRoot.Current ??= new SettingsRoot();
        var c = new DrawingCanvas();
        var bg = new GraphicFilledRectangle(Colors.Fuchsia, new Rect(0,0,180,120));
        var arrow = new GraphicArrow(Colors.Lime, 3, new Point(43.2,36.4), new Point(80.2,55.4)) { IsSelected = true };
        c.GraphicsList.Add(bg); c.GraphicsList.Add(arrow);
        var selected = c.GraphicsList.GetGraphicList(true);
        Assert.Same(arrow, Assert.Single(selected));
        using var bitmap = GraphicCollection.RenderClipboardSelection(selected);
        using var encoded = new System.IO.MemoryStream();
        bitmap.Save(encoded, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        var png = encoded.ToArray();
        // Exercise the same native publication route as an editor copy with an image preset.
        Assert.True(await ClipboardImpl.SetClipboardCanvasData(null, null, png,
            GraphicsSerializer.SerializeToUtf8Bytes(selected), null, () => true, png).ConfigureAwait(true));
    }
}
