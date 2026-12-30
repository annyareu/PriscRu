using System;
using System.IO;
using System.Linq;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Prisc.Config;
using Prisc.Drawing;
using Prisc.Drawing.Graphics;
using Prisc.Localization;
using Prisc.UI;
using Prisc.UI.Controls;
using SkiaSharp;
using Xunit;

namespace Prisc.Ui.Tests;

[Collection(HeadlessApp.Collection)]
public class BlurFeatherBarTests
{
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void ActualBarOnlyShowsBlurFeatherAndChangesSelectedOperationNotDefaults(bool modern)
    {
        var old = SettingsRoot.Current;
        var culture = CultureInfo.CurrentUICulture;
        SettingsRoot.Current = new SettingsRoot();
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("ru-RU");
        var dir = Directory.CreateTempSubdirectory();
        var path = Path.Combine(dir.FullName,"img.png");
        using (var pixels = new SKBitmap(140,100))
        {
            pixels.Erase(SKColors.White);
            using var raster = SKImage.FromBitmap(pixels);
            using var data = raster.Encode(SKEncodedImageFormat.Png,100);
            using var file = File.Create(path);
            data.SaveTo(file);
        }
        PriscRuAcceptanceLocalizationTests.IncludeApplicationResources();
        Application.Current.Styles.Add(new Ursa.Themes.Semi.UrsaSemiTheme());
        foreach (var name in new[] {"CompactSpinner","ThemedSpinner","CompactDropDown","ThemedDropDown"})
        {
            var uri = new Uri("avares://Prisc.Ui/Controls/" + name + ".axaml");
            Application.Current.Resources.MergedDictionaries.Add(
                new Avalonia.Markup.Xaml.Styling.ResourceInclude(uri) { Source = uri });
        }
        var editor = SettingsRoot.Current.Editor;
        var defaults = editor.GetToolSettings(ToolType.Pixelate);
        var canvas = new DrawingCanvas { Tool = ToolType.Pixelate, KeepDrawingToolSelected = true };
        var image = new GraphicImage(path,new Rect(0,0,500,350),default) { Locked = true };
        canvas.GraphicsList.Add(image);
        var rows = EditorWindow.BuildPropertyBarFields(canvas,editor,(_,_,_)=>{}).ToArray();
        var bar = new StackPanel { Width = 200, Spacing = 5 };
        foreach(var row in rows) bar.Children.Add(row);
        var layout = new DockPanel();
        DockPanel.SetDock(bar,Dock.Left);
        layout.Children.Add(bar);
        layout.Children.Add(new Border { Child = canvas, ClipToBounds = true });
        var window = new Window { Width = 900, Height = 600, Content = layout };
        void Pump() => Dispatcher.UIThread.RunJobs();
        StackPanel Row(Skill skill) => rows[Array.FindIndex(ToolStyleFields.All.ToArray(),f=>f.Skill==skill)];
        void Drag(Point a,Point b)
        {
            var source = canvas.Children[0];
            var pointer = new Pointer(42,PointerType.Mouse,true);
            var begin=canvas.TranslatePoint(a,window).Value;
            var end=canvas.TranslatePoint(b,window).Value;
            source.RaiseEvent(new PointerPressedEventArgs(source,pointer,window,begin,0,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.LeftButtonPressed),KeyModifiers.None,1));
            source.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent,source,pointer,window,end,0,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.Other),KeyModifiers.None));
            source.RaiseEvent(new PointerReleasedEventArgs(source,pointer,window,end,0,
                new PointerPointProperties(RawInputModifiers.None,PointerUpdateKind.LeftButtonReleased),KeyModifiers.None,MouseButton.Left));
            Pump();
        }
        try
        {
            window.Show(); Pump();
            var featherRow=Row(Skill.BlurFeather);
            var feather=featherRow.Children.OfType<ThemedSpinner>().Single();
            var strength=Row(Skill.BlurRadius).Children.OfType<ThemedSpinner>().Single();
            var mode=Row(Skill.ObscureMode).Children.OfType<ThemedDropDown>().Single();
            feather.IsModern=strength.IsModern=mode.IsModern=modern;
            Pump();
            Assert.Equal("Плавность края",featherRow.Children.OfType<TextBlock>().Single().Text);
            Assert.Equal("Плавность края",Loc.Translate("Edge softness"));
            Assert.False(featherRow.IsEffectivelyVisible);
            mode.SelectedItem=ObscureMode.Blur; Pump();
            Assert.True(featherRow.IsEffectivelyVisible);
            Assert.Equal(0d,feather.Min); Assert.Equal(25d,feather.Max);
            Assert.Equal(5d,feather.Value);
            void Spin(ThemedSpinner s)
            {
                var entry=s.GetVisualDescendants().OfType<TextBox>().Single(c=>c.Name=="PART_TextBox"&&c.IsEffectivelyVisible);
                entry.Focus();
                window.KeyPress(Key.Up,RawInputModifiers.None,PhysicalKey.ArrowUp,"");
                window.KeyRelease(Key.Up,RawInputModifiers.None,PhysicalKey.ArrowUp,"");
                Pump();
            }
            Spin(feather);
            Assert.Equal(6d,defaults.BlurFeatherPercent);
            Drag(new Point(60,60),new Point(250,220));
            Assert.Equal(6d,Assert.Single(image.ObscuredShapes).FeatherPercent);
            canvas.Tool=ToolType.Pointer; Pump();
            Drag(new Point(100,100),new Point(100,100));
            var selected=Assert.Single(canvas.GraphicsList.SelectedItems);
            Assert.Equal("Obscure",canvas.SubjectName);
            Assert.True(featherRow.IsEffectivelyVisible);
            Spin(feather);
            Spin(strength);
            Assert.Same(selected,Assert.Single(canvas.GraphicsList.SelectedItems));
            Assert.Equal(7d,image.ObscuredShapes[0].FeatherPercent);
            Assert.Equal(9d,image.ObscuredShapes[0].BlurRadius);
            Assert.Equal(6d,defaults.BlurFeatherPercent);
            Assert.Equal(8d,defaults.BlurRadius);
            mode.SelectedItem=ObscureMode.Solid; Pump();
            Assert.False(featherRow.IsEffectivelyVisible);
            mode.SelectedItem=ObscureMode.Mosaic; Pump();
            Assert.False(featherRow.IsEffectivelyVisible);
            mode.SelectedItem=ObscureMode.Blur; Pump();
            Assert.True(featherRow.IsEffectivelyVisible);
            Assert.Equal(7d,feather.Value);
            canvas.SetSelectionLocked(true); Pump();
            Assert.False(featherRow.IsEffectivelyVisible);

            var oldSettings=System.Text.Json.JsonSerializer.Deserialize<SavedToolSettings>("{}",
                SettingsService.CreateJsonOptions());
            Assert.Equal(5d,oldSettings.BlurFeatherPercent);
            var serialized=System.Text.Json.JsonSerializer.Serialize(defaults,SettingsService.CreateJsonOptions());
            var reloaded=System.Text.Json.JsonSerializer.Deserialize<SavedToolSettings>(serialized,SettingsService.CreateJsonOptions());
            Assert.Equal(6d,reloaded.BlurFeatherPercent);
            var copy=defaults.Clone();
            Assert.Equal(6d,copy.BlurFeatherPercent);
            copy.ResetToDefault(ToolType.Pixelate);
            Assert.Equal(5d,copy.BlurFeatherPercent);
        }
        finally
        {
            window.Close();
            CultureInfo.CurrentUICulture=culture;
            SettingsRoot.Current=old;
            dir.Delete(true);
        }
    }
}
