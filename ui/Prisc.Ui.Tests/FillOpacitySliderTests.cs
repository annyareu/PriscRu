using System;
using System.Globalization;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Prisc.Config;
using Prisc.Drawing;
using Prisc.Drawing.Graphics;
using Prisc.Localization;
using Prisc.UI;
using Prisc.UI.Controls;
using Xunit;

namespace Prisc.Ui.Tests;

[Collection(HeadlessApp.Collection)]
public class FillOpacitySliderTests
{
    private static void Pump() => Dispatcher.UIThread.RunJobs();

    [AvaloniaTheory]
    [InlineData(true,"ru-RU",1.25)] [InlineData(false,"ru-RU",1.25)]
    [InlineData(true,"en-US",1.0)] [InlineData(false,"en-US",1.0)]
    public void ActualTopControls_SliderNumericFocusWheelAndAlphaStayLinked_WithExplicitCompactCaptions(bool modern,string language,double dpi)
    {
        var old=SettingsRoot.Current;var culture=CultureInfo.CurrentUICulture;var culture2=CultureInfo.CurrentCulture;
        SettingsRoot.Current=new SettingsRoot();CultureInfo.CurrentUICulture=CultureInfo.GetCultureInfo(language);CultureInfo.CurrentCulture=CultureInfo.GetCultureInfo(language);
        PriscRuAcceptanceLocalizationTests.IncludeApplicationResources();Application.Current.Styles.Add(new Ursa.Themes.Semi.UrsaSemiTheme());
        foreach(var name in new[]{"CompactDropDown","ThemedDropDown","CompactSpinner","ThemedSpinner"})
        {
            var uri=new Uri("avares://Prisc.Ui/Controls/"+name+".axaml");Application.Current.Resources.MergedDictionaries.Add(new ResourceInclude(uri){Source=uri});
        }
        var editor=SettingsRoot.Current.Editor;var settings=editor.GetToolSettings(ToolType.FilledRectangle);
        settings.ObjectColor=Color.FromArgb(128,12,34,56);settings.CornerRadius=7;
        var canvas=new DrawingCanvas{Tool=ToolType.FilledRectangle,KeepDrawingToolSelected=true};
        var rect=new GraphicFilledRectangle(Color.FromArgb(153,10,20,30),new Rect(45,50,100,70)){CornerRadius=5};
        var other=new GraphicFilledRectangle(Colors.Red,new Rect(190,50,80,70));
        var dir=Directory.CreateTempSubdirectory();var file=Path.Combine(dir.FullName,"pixel.png");
        File.WriteAllBytes(file,Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4z8DwHwAFAAH/iZk9HQAAAABJRU5ErkJggg=="));
        var image=new GraphicImage(file,new Rect(300,50,70,70),default){OpacityPercent=61};
        var items=EditorWindow.BuildPropertyBarFields(canvas,editor,(_,_,_)=>{}).ToArray();
        StackPanel Row(Skill skill)=>items[Array.FindIndex(ToolStyleFields.All.ToArray(),f=>f.Skill==skill)];
        var row=Row(Skill.FillOpacity);var slider=row.Children.OfType<FillOpacitySlider>().Single();var numeric=row.Children.OfType<ThemedSpinner>().Single();
        var imageRow=Row(Skill.ImageOpacity);var imageNumber=imageRow.Children.OfType<ThemedSpinner>().Single();var imageSlider=imageRow.Children.OfType<StackPanel>().Single().Children.OfType<Border>().Select(b=>b.Child).OfType<Slider>().Single();Assert.NotSame(slider,imageSlider);Assert.Equal(120d,imageSlider.Width);
        var bar=new DockAndWrapPanel{Name="PropertiesBar",Orientation=Orientation.Horizontal,ItemHeight=modern?32:30};
        var caption=new TextBlock{VerticalAlignment=VerticalAlignment.Center,TextAlignment=TextAlignment.Center,TextWrapping=TextWrapping.NoWrap,FontWeight=FontWeight.Bold,LineHeight=14,FontSize=13};
        caption.Bind(TextBlock.TextProperty,new Avalonia.Data.Binding(nameof(DrawingCanvas.SubjectDisplayName)){Source=canvas});
        bar.Children.Add(new StackPanel{Orientation=Orientation.Horizontal,Children={caption}});
        foreach(var item in items){item.Orientation=Orientation.Horizontal;bar.Children.Add(item);}
        var grid=new Grid{RowDefinitions=new RowDefinitions("Auto,*"),Children={bar,canvas}};Grid.SetRow(canvas,1);grid.Classes.Add(modern?"modern":"compact");
        var uriStyles=new Uri("avares://Prisc.Ui/Assets/EditorPropertyNumericStyles.axaml");grid.Styles.Add(new StyleInclude(uriStyles){Source=uriStyles});
        var window=new Window{Width=1040,Height=450,FontSize=13,Content=grid};
        int sliderKeys=0;
        // Execute the same narrowly-scoped tunnel gate used by EditorWindow before its nudge path.
        window.AddHandler(InputElement.KeyDownEvent,(_,e)=>{if(FillOpacitySlider.OwnsNavigationKey(e,window.FocusManager?.GetFocusedElement()))sliderKeys++;},RoutingStrategies.Tunnel);
        try
        {
            window.Show();window.SetRenderScaling(dpi);Pump();
            var expected=language.StartsWith("ru")?"Закрашенный\nпрямоугольник":"Filled\nRectangle";
            Assert.Equal(expected,caption.Text);Assert.Equal(TextAlignment.Center,caption.TextAlignment);Assert.Equal(14d,caption.LineHeight);
            Assert.InRange(caption.Bounds.Height,25,30);Assert.True(caption.Bounds.Height<=bar.ItemHeight);
            var flat=new TextBlock{Text=expected.Replace('\n',' '),FontSize=13,FontWeight=FontWeight.Bold};flat.Measure(Size.Infinity);Assert.True(caption.Bounds.Width+5<flat.DesiredSize.Width);
            Assert.True(row.IsEffectivelyVisible);Assert.Equal(0d,slider.Minimum);Assert.Equal(100d,slider.Maximum);Assert.Equal(1d,slider.SmallChange);
            Assert.Equal(109d,slider.Width);Assert.Equal(109d,slider.Bounds.Width,0.8);Assert.Equal(50d,slider.Value);Assert.Equal(50d,numeric.Value);
            Assert.Equal(Color.FromArgb(128,12,34,56),settings.ObjectColor);Assert.Equal(7d,settings.CornerRadius);
            Assert.Equal(modern?57d:45d,numeric.Width);
            var sx=slider.TranslatePoint(new Point(),row)!.Value.X;var nx=numeric.TranslatePoint(new Point(),row)!.Value.X;
            Assert.True(nx>=sx+slider.Bounds.Width-0.8);Assert.True(nx+numeric.Bounds.Width<=row.Bounds.Width+1);
            Assert.False(imageRow.IsVisible);
            void KeyPress(Key key,PhysicalKey physical){window.KeyPress(key,RawInputModifiers.None,physical,"");window.KeyRelease(key,RawInputModifiers.None,physical,"");Pump();}
            void Wheel(double amount)
            {
                var pointer=new Pointer(49,PointerType.Mouse,true);var p=slider.TranslatePoint(new Point(2,2),window)!.Value;
                slider.RaiseEvent(new PointerWheelEventArgs(slider,pointer,window,p,0,new PointerPointProperties(RawInputModifiers.None,PointerUpdateKind.Other),KeyModifiers.None,new Vector(0,amount)));Pump();
            }
            Assert.False(slider.IsKeyboardFocusWithin);Wheel(1);Assert.Equal(50d,slider.Value);
            Assert.True(slider.Focus());Pump();KeyPress(Key.Right,PhysicalKey.ArrowRight);Assert.Equal(51d,slider.Value);Assert.Equal(1,sliderKeys);Assert.Equal(51d,numeric.Value);Assert.Equal(51d,settings.FillOpacityPercent);
            Wheel(.4);Assert.Equal(51d,slider.Value);Wheel(.6);Assert.Equal(52d,slider.Value);Wheel(-1);Assert.Equal(51d,slider.Value);Assert.Equal(51d,numeric.Value);
            var entry=numeric.GetVisualDescendants().OfType<TextBox>().Single(c=>c.Name=="PART_TextBox"&&c.IsEffectivelyVisible);
            Assert.True(entry.Focus());entry.SelectAll();window.KeyTextInput("37");KeyPress(Key.Enter,PhysicalKey.Enter);Assert.Equal(37d,slider.Value);Assert.Equal(37d,settings.FillOpacityPercent);
            Assert.Equal((byte)12,settings.ObjectColor.R);Assert.Equal((byte)34,settings.ObjectColor.G);Assert.Equal((byte)56,settings.ObjectColor.B);
            // Actual selected graphic, initial alpha untouched by two-way binding and both controls
            // edit the same alpha. A true thumb drag is one mergeable history operation.
            canvas.AddGraphic(rect);canvas.AddGraphic(other);canvas.AddGraphic(image);
            canvas.Tool=ToolType.Pointer;canvas.SetPanelSelection(rect,false);Pump();
            Assert.Equal(expected,caption.Text);Assert.Equal(60d,slider.Value);Assert.Equal(60d,numeric.Value);Assert.Equal((byte)153,rect.ObjectColor.A);
            Assert.Equal(37d,settings.FillOpacityPercent);
            var thumb=slider.GetVisualDescendants().OfType<Thumb>().Single(t=>t.IsEffectivelyVisible&&t.Bounds.Width>0&&t.Bounds.Height>0);
            var at=thumb.TranslatePoint(new Point(thumb.Bounds.Width/2,thumb.Bounds.Height/2),window)!.Value;
            var before=rect.ObjectColor;var dragPointer=new Pointer(53,PointerType.Mouse,true);
            thumb.RaiseEvent(new PointerPressedEventArgs(thumb,dragPointer,window,at,0,new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.LeftButtonPressed),KeyModifiers.None,1));Pump();
            thumb.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent,thumb,dragPointer,window,at+new Vector(17,0),16,new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.Other),KeyModifiers.None));Pump();
            thumb.RaiseEvent(new PointerReleasedEventArgs(thumb,dragPointer,window,at+new Vector(17,0),32,new PointerPointProperties(RawInputModifiers.None,PointerUpdateKind.LeftButtonReleased),KeyModifiers.None,MouseButton.Left));Pump();
            Assert.True(rect.FillOpacityPercent>60,$"Drag from {at}: value={slider.Value}, rect={rect.FillOpacityPercent}");Assert.Equal(rect.FillOpacityPercent,slider.Value);Assert.Equal(slider.Value,numeric.Value);
            Assert.Equal(Color.FromRgb(10,20,30),Color.FromRgb(rect.ObjectColor.R,rect.ObjectColor.G,rect.ObjectColor.B));
            Assert.Equal(5d,rect.CornerRadius);Assert.Equal(Colors.Red,other.ObjectColor);Assert.Equal(61d,image.OpacityPercent);Assert.Equal(37d,settings.FillOpacityPercent);
            var after=rect.ObjectColor;canvas.Undo();Pump();Assert.Equal(before,rect.ObjectColor);Assert.False(rect.IsSelected);Assert.False(row.IsVisible);
            canvas.SetPanelSelection(rect,false);Pump();Assert.Equal(60d,slider.Value);Assert.Equal(60d,numeric.Value);
            canvas.Redo();Pump();Assert.Equal(after,rect.ObjectColor);Assert.False(rect.IsSelected);
            canvas.SetPanelSelection(rect,false);Pump();Assert.Equal(rect.FillOpacityPercent,slider.Value);Assert.Equal(slider.Value,numeric.Value);
            entry=numeric.GetVisualDescendants().OfType<TextBox>().Single(c=>c.Name=="PART_TextBox"&&c.IsEffectivelyVisible);
            Assert.True(entry.Focus());entry.SelectAll();window.KeyTextInput("0");KeyPress(Key.Enter,PhysicalKey.Enter);Assert.Equal(0d,slider.Value);Assert.Equal((byte)0,rect.ObjectColor.A);
            entry.SelectAll();window.KeyTextInput("100");KeyPress(Key.Enter,PhysicalKey.Enter);Assert.Equal(100d,slider.Value);Assert.Equal((byte)255,rect.ObjectColor.A);
            canvas.ObjectColor=Color.FromArgb(51,10,20,30);Pump();Assert.Equal(20d,slider.Value);Assert.Equal(20d,numeric.Value);
            canvas.SetPanelSelection(image,false);Pump();Assert.False(row.IsVisible);Assert.True(imageRow.IsVisible);Assert.Equal(61d,imageNumber.Value);Assert.Equal(61d,imageSlider.Value);
            imageNumber.SetCurrentValue(ThemedSpinner.ValueProperty,75d);Pump();Assert.Equal(75d,image.OpacityPercent);Assert.Equal(75d,imageSlider.Value);Assert.Equal((byte)51,rect.ObjectColor.A);
            canvas.UnselectAll();canvas.Tool=ToolType.Count;Pump();Assert.Equal(language.StartsWith("ru")?"Нумерация\nшагов":"Step\nCount",caption.Text);
            Assert.False(row.IsVisible);Assert.InRange(caption.Bounds.Height,25,30);
            canvas.Tool=ToolType.Rectangle;Pump();Assert.DoesNotContain("\n",caption.Text);Assert.False(row.IsVisible);
            canvas.Tool=ToolType.FilledRectangle;Pump();Assert.Equal(37d,slider.Value);Assert.Equal(37d,numeric.Value);
        }
        finally{window.Close();dir.Delete(true);SettingsRoot.Current=old;CultureInfo.CurrentUICulture=culture;CultureInfo.CurrentCulture=culture2;}
    }
}
