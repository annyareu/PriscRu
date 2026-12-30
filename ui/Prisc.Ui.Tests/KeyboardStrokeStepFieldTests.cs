using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Prisc.Config;
using Prisc.UI.Controls;
using Prisc.UI;
using Prisc.Drawing;
using Prisc.Drawing.Graphics;
using Xunit;

namespace Prisc.Ui.Tests;

[Collection(HeadlessApp.Collection)]
public class KeyboardStrokeStepFieldTests
{
    private static void Pump()
    {
        Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(1); Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaTheory] [InlineData(true)] [InlineData(false)]
    public void ActualSpinner_Type_ClickArrow_Wheel_AndReopenSettings(bool modern)
    {
        PriscRuAcceptanceLocalizationTests.IncludeApplicationResources();
        Application.Current.Styles.Add(new Ursa.Themes.Semi.UrsaSemiTheme());
        foreach(var name in new[]{"CompactSpinner","ThemedSpinner"}) {
            var uri=new Uri("avares://Prisc.Ui/Controls/"+name+".axaml");
            Application.Current.Resources.MergedDictionaries.Add(new ResourceInclude(uri){ Source=uri });
        }
        var dir=Directory.CreateTempSubdirectory("prisc-key-step");
        var path=Path.Combine(dir.FullName,"settings.json");
        var root=new SettingsRoot();
        var field=new KeyboardStrokeStepField(root.Editor,()=>SettingsService.Save(root,path));
        field.StepSpinner.IsModern=modern;
        var other=new TextBox { Text="123" };
        var window=new Window { Width=480,Height=220, Content=new StackPanel { Children={field,other} } };
        try {
            window.Show(); Pump();
            var entry=field.StepSpinner.GetVisualDescendants().OfType<TextBox>()
                .Single(c=>c.Name=="PART_TextBox"&&c.IsEffectivelyVisible);
            Assert.True(entry.Focus()); entry.SelectAll(); window.KeyTextInput("101");
            window.KeyPress(Key.Enter,0,PhysicalKey.Enter,"");window.KeyRelease(Key.Enter,0,PhysicalKey.Enter,""); Pump();
            Assert.Equal(101,root.Editor.KeyboardStrokeStep);
            var up=field.StepSpinner.GetVisualDescendants().OfType<Button>().First(b=>b.IsEffectivelyVisible &&
                (b.Name?.Contains("Increase",StringComparison.OrdinalIgnoreCase)==true ||
                 b.Name?.Contains("Up",StringComparison.OrdinalIgnoreCase)==true));
            up.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,up)); Pump();
            Assert.Equal(102,root.Editor.KeyboardStrokeStep);
            Assert.True(entry.Focus());
            var pointer=new Pointer(19,PointerType.Mouse,true);
            var wheel=new PointerWheelEventArgs(entry,pointer,window,entry.TranslatePoint(new Point(2,2),window)!.Value,
                100,default,0,new Vector(0,-1));
            entry.RaiseEvent(wheel);Pump();
            Assert.Equal(101,root.Editor.KeyboardStrokeStep);
            Assert.True(other.Focus());other.RaiseEvent(new PointerWheelEventArgs(other,pointer,window,
                other.TranslatePoint(new Point(2,2),window)!.Value,101,default,0,new Vector(0,1)));Pump();
            Assert.Equal(101,root.Editor.KeyboardStrokeStep);
            Assert.Equal(101,SettingsService.Load(path).Editor.KeyboardStrokeStep);
        } finally { window.Close();dir.Delete(true); }
    }

    [AvaloniaFact]
    public void RealEditorRoutesCapturedArrowsBeforeSelectedObjectNudgeAndRestoresIdleNudge()
    {
        PriscRuAcceptanceLocalizationTests.IncludeApplicationResources();
        var old=SettingsRoot.Current;SettingsRoot.Current=new SettingsRoot();
        var dir=Directory.CreateTempSubdirectory("prisc-editor-stroke");
        using var session=new SessionInfo(Path.Combine(dir.FullName,"session.json"));
        EditorWindow window=null;
        try {
            window=new EditorWindow(session);window.Show();Pump();
            var canvas=window.FindControl<DrawingCanvas>("drawingCanvas")!;
            canvas.Tool=ToolType.Rectangle;canvas.KeepDrawingToolSelected=true;
            var a=new Point(50,60);var pointer=new Pointer(19,PointerType.Mouse,true);
            var source=canvas.Children[0];
            Point Root(Point p)=>canvas.TranslatePoint(p,window)!.Value;
            source.RaiseEvent(new PointerPressedEventArgs(source,pointer,window,Root(a),0,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.LeftButtonPressed),0,1));
            void PressKey(Key k,RawInputModifiers mods,PhysicalKey physical) {
                window.KeyPress(k,mods,physical,"");window.KeyRelease(k,mods,physical,"");
            }
            PressKey(Key.Right,RawInputModifiers.Shift,PhysicalKey.ArrowRight);
            PressKey(Key.Right,RawInputModifiers.Shift,PhysicalKey.ArrowRight);
            PressKey(Key.Down,RawInputModifiers.Shift,PhysicalKey.ArrowDown);
            source.RaiseEvent(new PointerReleasedEventArgs(source,pointer,window,Root(a),25,
                new PointerPointProperties(0,PointerUpdateKind.LeftButtonReleased),KeyModifiers.Shift,MouseButton.Left));
            var r=Assert.IsType<GraphicRectangle>(Assert.Single(canvas.GraphicsList));
            Assert.Equal((50d,60d,52d,61d),(r.Left,r.Top,r.Right,r.Bottom));
            canvas.Tool=ToolType.Pointer; canvas.SelectAll(); Pump(); Assert.True(r.IsSelected);
            PressKey(Key.Right,RawInputModifiers.None,PhysicalKey.ArrowRight);
            Assert.Equal((51d,60d,53d,61d),(r.Left,r.Top,r.Right,r.Bottom));
        } finally { window?.Close();SettingsRoot.Current=old;dir.Delete(true); }
    }
}
