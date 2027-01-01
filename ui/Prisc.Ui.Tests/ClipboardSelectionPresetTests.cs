using Avalonia;
using Avalonia.Media;
using Prisc.Config;
using Prisc.Drawing.Graphics;
using Prisc.UI;
using Xunit;

namespace Prisc.Ui.Tests;

public sealed class ClipboardSelectionPresetTests
{
    [Fact]
    public void VectorUsesPng_RasterMixedAndWholeSceneUseExternalSetting()
    {
        var configured = new ImageSavePreset { Format = ImageSaveFormat.Jpeg, ScalePercent = 50 };
        var arrow = new GraphicArrow(Colors.Blue, 2, new Point(0,0), new Point(20,10));
        var image = new GraphicImage("input.png", new Size(20,10));
        Assert.Same(ImageSavePreset.MaximumQuality, EditorWindow.ChooseObjectCopyPreset(true,[arrow],configured));
        Assert.Same(configured, EditorWindow.ChooseObjectCopyPreset(true,[image],configured));
        Assert.Same(configured, EditorWindow.ChooseObjectCopyPreset(true,[arrow,image],configured));
        Assert.Same(configured, EditorWindow.ChooseObjectCopyPreset(false,[arrow],configured));
    }
}
