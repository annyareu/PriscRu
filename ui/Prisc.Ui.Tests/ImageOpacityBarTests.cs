using System;
using System.IO;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Prisc.Config;
using Prisc.Localization;
using Prisc.Drawing;
using Prisc.Drawing.Graphics;
using Prisc.UI;
using Prisc.UI.Controls;
using Xunit;

namespace Prisc.Ui.Tests;

[Collection(HeadlessApp.Collection)]
public class ImageOpacityBarTests
{
    private static void Pump() => Dispatcher.UIThread.RunJobs();

    [AvaloniaTheory]
    [InlineData(true,"ru-RU",1.25)] [InlineData(false,"ru-RU",1.25)]
    [InlineData(true,"en-US",1.0)] [InlineData(false,"en-US",1.0)]
    public void ActualPropertyBar_ImageSliderAndNumber_EditOnlySelectedImage_AndKeepFillSeparate(bool modern,string language,double dpi)
    {
        var before = SettingsRoot.Current;
        var culture=CultureInfo.CurrentUICulture;var culture2=CultureInfo.CurrentCulture;
        CultureInfo.CurrentUICulture=CultureInfo.GetCultureInfo(language);CultureInfo.CurrentCulture=CultureInfo.GetCultureInfo(language);
        SettingsRoot.Current = new SettingsRoot();
        PriscRuAcceptanceLocalizationTests.IncludeApplicationResources();
        Application.Current.Styles.Add(new Ursa.Themes.Semi.UrsaSemiTheme());
        foreach (var name in new[] { "CompactDropDown", "ThemedDropDown", "CompactSpinner", "ThemedSpinner" })
        {
            var uri = new Uri("avares://Prisc.Ui/Controls/" + name + ".axaml");
            Application.Current.Resources.MergedDictionaries.Add(
                new Avalonia.Markup.Xaml.Styling.ResourceInclude(uri) { Source = uri });
        }

        var dir = Directory.CreateTempSubdirectory();
        // Tiny, valid opaque PNG; no machine-local assets or clipboard required.
        var path = Path.Combine(dir.FullName, "pixel.png");
        File.WriteAllBytes(path, Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4z8DwHwAFAAH/iZk9HQAAAABJRU5ErkJggg=="));
        var canvas = new DrawingCanvas { Tool = ToolType.Pointer };
        var first = new GraphicImage(path, new Rect(0, 0, 30, 30), default, angle: 23);
        var second = new GraphicImage(path, new Rect(40, 0, 30, 30), default) { OpacityPercent = 61 };
        var shape = new GraphicRectangle(Colors.Black, 1, new Rect(80, 0, 30, 30));
        var filled = new GraphicFilledRectangle(Color.FromArgb(153,12,34,56), new Rect(120,0,30,30)){CornerRadius=3};
        canvas.AddGraphics([first,second,shape,filled]);

        var fields = EditorWindow.BuildPropertyBarFields(canvas, SettingsRoot.Current.Editor, (_, _, _) => { }).ToArray();
        var bar=new DockAndWrapPanel{Name="PropertiesBar",Orientation=Orientation.Horizontal,ItemHeight=60};
        foreach(var row in fields){row.Orientation=Orientation.Horizontal;bar.Children.Add(row);}
        var layout=new Grid{RowDefinitions=new RowDefinitions("Auto,*"),Children={bar,canvas}};Grid.SetRow(canvas,1);
        layout.Classes.Add(modern?"modern":"compact");
        var styles=new Uri("avares://Prisc.Ui/Assets/EditorPropertyNumericStyles.axaml");
        layout.Styles.Add(new StyleInclude(styles){Source=styles});
        var window = new Window { Width = 800, Height = 600, FontSize=13, Content = layout };
        int sliderKeys=0;
        window.AddHandler(InputElement.KeyDownEvent,(_,e)=>{if(FillOpacitySlider.OwnsNavigationKey(e,window.FocusManager?.GetFocusedElement()))sliderKeys++;},RoutingStrategies.Tunnel);
        var item = fields[Array.FindIndex(ToolStyleFields.All.ToArray(), f => f.Skill == Skill.ImageOpacity)];
        var spinner = item.Children.OfType<ThemedSpinner>().Single();
        var track=item.Children.OfType<StackPanel>().Single();
        var label=track.Children.OfType<Border>().Select(b=>b.Child).OfType<TextBlock>().Single();
        var slider=track.Children.OfType<Border>().Select(b=>b.Child).OfType<FillOpacitySlider>().Single();
        var fillRow=fields[Array.FindIndex(ToolStyleFields.All.ToArray(),f=>f.Skill==Skill.FillOpacity)];
        var fillSlider=fillRow.Children.OfType<FillOpacitySlider>().Single();
        // Only the image-opacity instance uses neutral local theme tokens. The independently
        // bound fill-opacity slider keeps its installed Semi/accent theme, including all states.
        foreach (var variant in new[] { ThemeVariant.Dark, ThemeVariant.Light })
        foreach (var key in new[] { "SliderTrackForeground", "SliderTrackDisabledForeground",
            "SliderThumbBorderBrush", "SliderThumbPointeroverBorderBrush", "SliderThumbPressedBorderBrush",
            "SliderThumbDisabledBorderBrush" })
        {
            Assert.True(slider.Resources.TryGetResource(key, variant, out var resource));
            var color=Assert.IsAssignableFrom<ISolidColorBrush>(resource).Color;
            Assert.Equal(color.R,color.G); Assert.Equal(color.G,color.B); Assert.Equal(255,color.A);
            Assert.False(fillSlider.Resources.TryGetResource(key, variant, out _));
        }
        var source=File.ReadAllBytes(path);
        void KeyPress(Key key,PhysicalKey physical)
        {window.KeyPress(key,RawInputModifiers.None,physical,"");window.KeyRelease(key,RawInputModifiers.None,physical,"");Pump();}
        void Wheel(double amount)
        {
            var pointer=new Pointer(49,PointerType.Mouse,true);var pt=slider.TranslatePoint(new Point(2,2),window)!.Value;
            slider.RaiseEvent(new PointerWheelEventArgs(slider,pointer,window,pt,0,new PointerPointProperties(RawInputModifiers.None,PointerUpdateKind.Other),KeyModifiers.None,new Vector(0,amount)));Pump();
        }
        try
        {
            window.Show(); window.SetRenderScaling(dpi); Pump();
            Assert.False(item.IsVisible);
            canvas.SetPanelSelection(first, false); Pump();
            Assert.True(item.IsVisible);
            Assert.Equal(100d, spinner.Value);
            Assert.Equal(0d, spinner.Min);
            Assert.Equal(100d, spinner.Max);
            Assert.Equal("", spinner.Suffix);
            Assert.Equal(0d,slider.Minimum);Assert.Equal(100d,slider.Maximum);Assert.Equal(1d,slider.SmallChange);
            Assert.Equal(120d,slider.Width);Assert.Equal(120d,slider.Bounds.Width,.8);
            Assert.Equal(modern?57d:45d,spinner.Width);Assert.Equal(spinner.Width,spinner.Bounds.Width,.8);
            Assert.Equal(100d,slider.Value);Assert.False(fillRow.IsVisible);
            Assert.Equal(Loc.Translate("Opacity"),label.Text);
            var labelAt=label.TranslatePoint(new Point(),item)!.Value;
            var sliderAt=slider.TranslatePoint(new Point(),item)!.Value;
            var numericAt=spinner.TranslatePoint(new Point(),item)!.Value;
            Assert.True(labelAt.Y+label.Bounds.Height<=sliderAt.Y+1);
            Assert.True(numericAt.X>=sliderAt.X+slider.Bounds.Width-.8);
            Assert.True(numericAt.X+spinner.Bounds.Width<=item.Bounds.Width+1);

            // Start the opacity history with a genuine thumb drag on the selected graphic.
            // That edit is one mergeable history operation, just like the existing numeric bar.
            var thumb=slider.GetVisualDescendants().OfType<Thumb>().Single(t=>t.IsEffectivelyVisible&&t.Bounds.Width>0&&t.Bounds.Height>0);
            var at=thumb.TranslatePoint(new Point(thumb.Bounds.Width/2,thumb.Bounds.Height/2),window)!.Value;
            var dragPointer=new Pointer(53,PointerType.Mouse,true);
            thumb.RaiseEvent(new PointerPressedEventArgs(thumb,dragPointer,window,at,0,new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.LeftButtonPressed),KeyModifiers.None,1));Pump();
            thumb.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent,thumb,dragPointer,window,at-new Vector(25,0),16,new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.Other),KeyModifiers.None));Pump();
            thumb.RaiseEvent(new PointerReleasedEventArgs(thumb,dragPointer,window,at-new Vector(25,0),32,new PointerPointProperties(RawInputModifiers.None,PointerUpdateKind.LeftButtonReleased),KeyModifiers.None,MouseButton.Left));Pump();
            var changed=first.OpacityPercent;Assert.True(changed<100);Assert.Equal(changed,spinner.Value);Assert.Equal(changed,slider.Value);
            canvas.Undo();Pump();Assert.Equal(100d,first.OpacityPercent);
            canvas.SetPanelSelection(first,false);Pump();Assert.Equal(100d,slider.Value);
            canvas.Redo();Pump();Assert.Equal(changed,first.OpacityPercent);
            canvas.SetPanelSelection(first,false);Pump();Assert.Equal(changed,slider.Value);
            Assert.True(slider.Focus());KeyPress(Key.End,PhysicalKey.End);Assert.Equal(100d,first.OpacityPercent);
            Assert.True(canvas.Focus());Pump();
            Assert.False(slider.IsKeyboardFocusWithin);Wheel(-1);Assert.Equal(100d,slider.Value);
            Assert.True(slider.Focus());Pump();var beforeKeys=sliderKeys;KeyPress(Key.Left,PhysicalKey.ArrowLeft);
            Assert.Equal(99d,slider.Value);Assert.Equal(99d,spinner.Value);Assert.Equal(99d,first.OpacityPercent);Assert.Equal(beforeKeys+1,sliderKeys);
            Wheel(-.4);Assert.Equal(99d,slider.Value);Wheel(-.6);Assert.Equal(98d,slider.Value);Wheel(1);Assert.Equal(99d,slider.Value);
            var entry=spinner.GetVisualDescendants().OfType<TextBox>().Single(c=>c.Name=="PART_TextBox"&&c.IsEffectivelyVisible);
            Assert.True(entry.Focus());Pump();entry.SelectAll();window.KeyTextInput("37");KeyPress(Key.Enter,PhysicalKey.Enter);
            Assert.Equal(37d,slider.Value);Assert.Equal(37d,first.OpacityPercent);
            KeyPress(Key.Down,PhysicalKey.ArrowDown);Assert.Equal(36d,slider.Value);Assert.Equal(36d,first.OpacityPercent);
            Assert.Equal(61d,second.OpacityPercent);Assert.Equal(23d,first.Angle);Assert.Equal(60d,filled.FillOpacityPercent);
            canvas.SetPanelSelection(second,false);Pump();Assert.Equal(61d,slider.Value);Assert.Equal(61d,spinner.Value);
            entry=spinner.GetVisualDescendants().OfType<TextBox>().Single(c=>c.Name=="PART_TextBox"&&c.IsEffectivelyVisible);
            Assert.True(entry.Focus());entry.SelectAll();window.KeyTextInput("0");KeyPress(Key.Enter,PhysicalKey.Enter);
            Assert.Equal(0d,slider.Value);Assert.Equal(0d,second.OpacityPercent);
            Assert.True(slider.Focus());KeyPress(Key.End,PhysicalKey.End);Assert.Equal(100d,second.OpacityPercent);Assert.Equal(100d,spinner.Value);
            canvas.SetPanelSelection(shape,false);Pump();Assert.False(item.IsVisible);
            canvas.SetPanelSelection(filled,false);Pump();Assert.False(item.IsVisible);Assert.True(fillRow.IsVisible);
            Assert.Equal(109d,fillSlider.Width);Assert.Equal(60d,fillSlider.Value);
            canvas.SetPanelSelection(first,false);Pump();Assert.Equal(36d,slider.Value);Assert.Equal(23d,first.Angle);
            Assert.Equal(source,File.ReadAllBytes(path));
        }
        finally
        {
            window.Close();
            dir.Delete(true);
            SettingsRoot.Current = before;
            CultureInfo.CurrentUICulture=culture;CultureInfo.CurrentCulture=culture2;
        }
    }
}
