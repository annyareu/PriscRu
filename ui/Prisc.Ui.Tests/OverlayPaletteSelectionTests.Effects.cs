using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Media;
using Prisc.Drawing.Graphics;
using Prisc.Ipc;
using Prisc.UI.Controls.Tray;
using Prisc.UI.DrawOnScreen;
using Xunit;

namespace Prisc.Ui.Tests;
public partial class OverlayPaletteSelectionTests
{
    static T EffectField<T>(object instance,string name) =>
        (T)instance.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(instance)!;
    static MenuItem EffectItem(Fixture f,int id)
    {
        var b=EffectField<TrayButton>(f.Toolbar,"_effects");
        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,b));
        Fixture.Pump();
        return Assert.IsType<MenuItem>(EffectField<MenuFlyout>(f.Toolbar,"_toolStyleMenu").Items[id]);
    }
    static void ChooseEffect(Fixture f,int id)
    {
        var item=EffectItem(f,id);
        Assert.True(item.IsEnabled);
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent,item));
        EffectField<MenuFlyout>(f.Toolbar,"_toolStyleMenu")?.Hide();
        Fixture.Pump();
    }
    [AvaloniaFact]
    public void R085_ShadeMenuAndSliderDrawActualAlphaAndUndo()
    {
        using var f=new Fixture();
        f.RightClickSelectionTile();
        ChooseEffect(f,0);
        Assert.True(f.Session.State.SelectionLocked);
        Assert.Equal(ToolType.FilledRectangle,f.Canvas().Tool);
        var slider=EffectField<Slider>(f.Toolbar,"_shadeSlider");Assert.True(slider.IsVisible);
        Assert.Equal(50d, slider.Value);
        f.Toolbar.Tray.Orientation = Avalonia.Layout.Orientation.Vertical; Fixture.Pump();
        Assert.Equal(Avalonia.Layout.Orientation.Vertical, slider.Orientation); Assert.Equal(110d,slider.Height);
        Assert.True(double.IsNaN(slider.Width));
        f.Toolbar.Tray.Orientation = Avalonia.Layout.Orientation.Horizontal; Fixture.Pump();
        Assert.Equal(110d,slider.Width);
        slider.Value=25;
        f.Draw(0,new Point(40,40),new Point(140,90));
        var shade=Assert.IsType<GraphicFilledRectangle>(Assert.Single(f.Canvas().GraphicsList));
        Assert.Equal(64,shade.ObjectColor.A);
        Assert.Equal(0,shade.ObjectColor.R);
        f.Session.Undo(); Assert.Empty(f.Canvas().GraphicsList);
    }
    [AvaloniaFact]
    public void R085_LocalBlurUnavailableWithoutReceivingMirror()
    {
        using var f=new Fixture();
        Assert.False(EffectItem(f,1).IsEnabled);
        f.Session.PickTool(ToolType.Pixelate);
        Assert.NotEqual(ToolType.Pixelate,f.Session.State.Tool);
    }
    [AvaloniaFact]
    public void R085_MirrorGestureTwoAreasHideUndoClearThroughWireCodec()
    {
        var owner=new object();
        var published=new List<ShareRegionRect[]>();
        MirrorBlurOutput.Bind(owner,areas=>{
            var command=Assert.IsType<ShareRegionCommand.BlurAreas>(
                ShareRegionCodec.DecodeCommand(ShareRegionCodec.EncodeCommand(new ShareRegionCommand.BlurAreas(areas))));
            published.Add(command.Areas.ToArray()); return true; });
        try
        {
            using var f=new Fixture(two:true);
            ChooseEffect(f,1);
            f.Draw(0,new Point(30,40),new Point(130,100));
            Assert.IsType<GraphicMirrorBlurRegion>(Assert.Single(f.Canvas(0).GraphicsList));
            Assert.Equal(new ShareRegionRect(30,40,100,60),Assert.Single(published[^1]));
            f.Draw(1,new Point(20,30),new Point(80,90));
            Assert.Equal(2,published[^1].Length);
            Assert.Equal(new ShareRegionRect(520,30,60,60),published[^1][1]);
            f.Session.ToggleHide(); Assert.Equal(2,published[^1].Length);
            f.Session.Undo(); Assert.Single(published[^1]);
            f.Session.ClearAll(); Assert.Empty(published[^1]);
            f.Session.Undo(); Assert.Single(published[^1]);
            var last = published[^1]; var writes = published.Count;
            f.Session.ShutdownAsync().GetAwaiter().GetResult();
            Fixture.Pump();
            Assert.Equal(writes, published.Count);
            Assert.Equal(last, MirrorBlurOutput.Last);
        }
        finally { MirrorBlurOutput.Unbind(owner); }
    }

    [Fact]
    public void R085_MixedDpiNegativeMonitorRoundtrip()
    {
        var screen=new PixelRect(-1920,-120,1920,1080);
        var canvas=new Size(1280,720);
        var rect=new Rect(10,20,50,40);
        var capture=MirrorBlurOutput.ToDesktop(rect,screen,canvas);
        Assert.Equal(new ShareRegionRect(-1905,-90,75,60),capture);
        Assert.Equal(rect,MirrorBlurOutput.ToCanvas(capture,screen,canvas));
    }
}
