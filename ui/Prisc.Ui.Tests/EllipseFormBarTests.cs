using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Prisc.Config;
using Prisc.Drawing;
using Prisc.Drawing.Graphics;
using Prisc.UI;
using Prisc.UI.Controls;
using Xunit;

namespace Prisc.Ui.Tests;

[Collection(HeadlessApp.Collection)]
public class EllipseFormBarTests
{
    [AvaloniaFact]
    public void SameEllipseTool_DrawsTheVariantFromItsPicker_SelectionEditsOnlyItsOwnForm()
    {
        var old=SettingsRoot.Current;
        SettingsRoot.Current=new SettingsRoot();
        PriscRuAcceptanceLocalizationTests.IncludeApplicationResources();
        var c=new DrawingCanvas{Tool=ToolType.Ellipse};
        var bar=new StackPanel();
        var rows=EditorWindow.BuildPropertyBarFields(c,SettingsRoot.Current.Editor,(_,_,_)=>{}).ToArray();
        foreach(var row in rows)bar.Children.Add(row);
        var host=new DockPanel();DockPanel.SetDock(bar,Dock.Left);host.Children.Add(bar);host.Children.Add(c);
        var w=new Window{Width=830,Height=580,Content=host};
        try
        {
            w.Show();Dispatcher.UIThread.RunJobs();
            var row=rows[Array.FindIndex(ToolStyleFields.All.ToArray(),f=>f.Skill==Skill.EllipseShape)];
            Assert.True(row.IsVisible);
            var pick=Assert.Single(row.Children.OfType<ThemedDropDown>());
            Assert.Equal(EllipseForm.Full,pick.SelectedItem);
            pick.SetCurrentValue(ThemedDropDown.SelectedItemProperty,EllipseForm.HalfArc);
            var surface=c.Children[0];var p=new Pointer(89,PointerType.Mouse,true);
            var a=c.TranslatePoint(new Point(45,50),w).Value;var b=c.TranslatePoint(new Point(190,150),w).Value;
            surface.RaiseEvent(new PointerPressedEventArgs(surface,p,w,a,0,new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.LeftButtonPressed),KeyModifiers.None,1));
            surface.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent,surface,p,w,b,0,new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.Other),KeyModifiers.None));
            surface.RaiseEvent(new PointerReleasedEventArgs(surface,p,w,b,0,new PointerPointProperties(RawInputModifiers.None,PointerUpdateKind.LeftButtonReleased),KeyModifiers.None,MouseButton.Left));
            Dispatcher.UIThread.RunJobs();
            var g=Assert.IsType<GraphicEllipse>(Assert.Single(c.GraphicsList));
            Assert.Equal(EllipseForm.HalfArc,g.Form);
            c.Tool=ToolType.Pointer;g.IsSelected=true;c.ResyncToolSettings();Dispatcher.UIThread.RunJobs();
            pick.SetCurrentValue(ThemedDropDown.SelectedItemProperty,EllipseForm.QuarterArc);
            Assert.Equal(EllipseForm.QuarterArc,g.Form);
            Assert.Equal(EllipseForm.HalfArc,SettingsRoot.Current.Editor.GetToolSettings(ToolType.Ellipse).EllipseShape);
            g.IsSelected=false;c.Tool=ToolType.Rectangle;c.ResyncToolSettings();Dispatcher.UIThread.RunJobs();
            Assert.False(row.IsVisible);
        }
        finally{w.Close();SettingsRoot.Current=old;}
    }
}
