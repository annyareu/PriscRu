using System;
using System.Globalization;
using System.Linq;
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
using Xunit;

namespace Prisc.Ui.Tests;

[Collection(HeadlessApp.Collection)]
public sealed class RestoreErasedAppearanceMenuTests
{
    private static MenuItem RestoreItem(ContextMenu menu)=>
        Assert.Single(menu.Items.OfType<MenuItem>(),x=>x.Name=="RestoreErasedAppearanceMenuItem");

    private static void Open(ContextMenu menu,Control target)
    {
        menu.Open(target);Dispatcher.UIThread.RunJobs();
    }

    private static void RightSelect(DrawingCanvas canvas,Window window,Point point)
    {
        var pointer=new Pointer(49,PointerType.Mouse,true);
        var source=canvas.Children[0];
        var root=canvas.TranslatePoint(point,window)??point;
        source.RaiseEvent(new PointerPressedEventArgs(source,pointer,window,root,0,
            new PointerPointProperties(RawInputModifiers.RightMouseButton,PointerUpdateKind.RightButtonPressed),
            KeyModifiers.None,1));
    }

    private static void Erase(DrawingCanvas canvas,Window window,Point point)
    {
        canvas.Tool=ToolType.Eraser;
        var pointer=new Pointer(53,PointerType.Mouse,true);
        var source=canvas.Children[0];
        var root=canvas.TranslatePoint(point,window)??point;
        source.RaiseEvent(new PointerPressedEventArgs(source,pointer,window,root,0,
            new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.LeftButtonPressed),
            KeyModifiers.None,1));
        source.RaiseEvent(new PointerReleasedEventArgs(source,pointer,window,root,32,
            new PointerPointProperties(RawInputModifiers.None,PointerUpdateKind.LeftButtonReleased),
            KeyModifiers.None,MouseButton.Left));
        Dispatcher.UIThread.RunJobs();canvas.Tool=ToolType.Pointer;
    }

    [AvaloniaTheory] [InlineData("ru-RU","Восстановить после ластика")] [InlineData("en-US","Restore after erasing")]
    public void ActualObjectContextMenuOnlyOffersRestoreWhenEligible_ClickUsesOneUndo(string culture,string expected)
    {
        var savedCulture=CultureInfo.CurrentUICulture;
        var savedSettings=SettingsRoot.Current;
        SettingsRoot.Current=new SettingsRoot();SettingsRoot.Current.Editor.EraserWholeObjects=false;
        PriscRuAcceptanceLocalizationTests.IncludeApplicationResources();
        CultureInfo.CurrentUICulture=CultureInfo.GetCultureInfo(culture);
        var canvas=new DrawingCanvas{Tool=ToolType.Pointer};
        var a=new GraphicFilledRectangle(Colors.Lime,new Rect(10,10,80,60));
        var b=new GraphicFilledRectangle(Colors.Red,new Rect(120,10,80,60));
        canvas.GraphicsList.Add(a);canvas.GraphicsList.Add(b);
        var window=new Window{Width=350,Height=250,Content=canvas};
        try
        {
            window.Show();Dispatcher.UIThread.RunJobs();
            Erase(canvas,window,new Point(40,40));
            var menu=canvas.ContextMenu;var restore=RestoreItem(menu);
            Assert.False(restore.IsVisible);
            Open(menu,canvas);Assert.False(restore.IsVisible);menu.Close();
            RightSelect(canvas,window,new Point(140,30));Open(menu,canvas);
            Assert.Same(b,Assert.Single(canvas.GraphicsList.SelectedItems));Assert.False(restore.IsVisible);menu.Close();
            RightSelect(canvas,window,new Point(25,25));Open(menu,canvas);
            Assert.Same(a,Assert.Single(canvas.GraphicsList.SelectedItems));Assert.True(restore.IsVisible);Assert.True(restore.IsEnabled);
            Assert.Equal(expected,restore.Header);
            Assert.Equal(EditorText.T("Extra_RestoreErasedAppearance_Tip"),ToolTip.GetTip(restore));
            Assert.DoesNotContain("Extra_",restore.Header.ToString());

            // Eligibility updates while the popup is open, including a stale/locked target.
            a.Locked=true;Dispatcher.UIThread.RunJobs();Assert.False(restore.IsVisible);
            restore.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            a.Locked=false;Dispatcher.UIThread.RunJobs();
            Assert.Equal(RestoreErasedAppearanceBlock.None,canvas.CheckRestoreErasedAppearance());
            Assert.True(restore.IsVisible);
            canvas.SetPanelSelection(b,false);Dispatcher.UIThread.RunJobs();
            Assert.False(restore.IsVisible);
            restore.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            canvas.SetPanelSelection(a,false);Dispatcher.UIThread.RunJobs();
            Assert.Equal(RestoreErasedAppearanceBlock.None,canvas.CheckRestoreErasedAppearance());
            menu.Close();

            RightSelect(canvas,window,new Point(25,25));Open(menu,canvas);
            Assert.True(restore.IsVisible);
            a.IsSelected=true;b.IsSelected=true;Dispatcher.UIThread.RunJobs();
            Assert.False(restore.IsVisible);menu.Close();

            canvas.SetPanelSelection(a,false);
            Open(menu,canvas);Assert.True(restore.IsVisible);
            var id=a.Id;
            restore.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Equal(2,canvas.GraphicsList.Count);
            Assert.Same(a,canvas.GraphicsList[0]);Assert.Equal(RestoreErasedAppearanceBlock.NoErasure,canvas.CheckRestoreErasedAppearance());Assert.False(restore.IsVisible);
            menu.Close();
            canvas.Undo();Dispatcher.UIThread.RunJobs();
            var undone=Assert.IsType<GraphicFilledRectangle>(canvas.GraphicsList[0]);
            Assert.Equal(id,undone.Id);
            canvas.SetPanelSelection(undone,false);Open(menu,canvas);Assert.True(restore.IsVisible);menu.Close();
            canvas.Redo();Dispatcher.UIThread.RunJobs();
            canvas.SetPanelSelection(canvas.GraphicsList[0],false);Assert.Equal(RestoreErasedAppearanceBlock.NoErasure,canvas.CheckRestoreErasedAppearance());Open(menu,canvas);Assert.False(restore.IsVisible);
        }
        finally
        {
            canvas.ContextMenu.Close();window.Close();SettingsRoot.Current=savedSettings;CultureInfo.CurrentUICulture=savedCulture;
        }
    }

    [AvaloniaFact]
    public void ScreenDrawingKeepsItsExistingRightClickThroughBehavior()
    {
        SettingsRoot.Current??=new SettingsRoot();
        PriscRuAcceptanceLocalizationTests.IncludeApplicationResources();
        var canvas=new DrawingCanvas{IsOverlayMode=true};
        Assert.Null(canvas.ContextMenu);
    }
}
