using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Prisc.Config;
using Prisc.Drawing;
using Prisc.Drawing.Graphics;
using Prisc.UI.Controls;
using Xunit;

namespace Prisc.Ui.Tests;

[Collection(HeadlessApp.Collection)]
public sealed class RestoreErasedAppearanceLayerMenuTests
{
    [AvaloniaFact]
    public void ActualLayerMenuCanRestoreCompletelyErasedSelectedObjectWithoutTouchingOtherRow()
    {
        var saved=SettingsRoot.Current;
        SettingsRoot.Current=new SettingsRoot();SettingsRoot.Current.Editor.EraserWholeObjects=false;
        PriscRuAcceptanceLocalizationTests.IncludeApplicationResources();
        var canvas=new DrawingCanvas{Tool=ToolType.Pointer};
        var baseLayer=new GraphicFilledRectangle(Colors.Blue,new Rect(0,0,180,120)){Locked=true};
        var target=new GraphicFilledRectangle(Colors.Red,new Rect(35,35,7,7));
        canvas.GraphicsList.Add(baseLayer);canvas.GraphicsList.Add(target);
        var panel=new LayersPanel();
        var window=new Window{Width=620,Height=400};
        var grid=new Grid{ColumnDefinitions=new ColumnDefinitions("*,220")};
        grid.Children.Add(canvas);grid.Children.Add(panel);Grid.SetColumn(panel,1);window.Content=grid;
        try
        {
            window.Show();Dispatcher.UIThread.RunJobs();
            canvas.Tool=ToolType.Eraser;
            var surface=canvas.Children[0];var pointer=new Pointer(58,PointerType.Mouse,true);
            var p=canvas.TranslatePoint(new Point(38,38),window)??new Point(38,38);
            surface.RaiseEvent(new PointerPressedEventArgs(surface,pointer,window,p,0,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.LeftButtonPressed),KeyModifiers.None,1));
            surface.RaiseEvent(new PointerReleasedEventArgs(surface,pointer,window,p,32,
                new PointerPointProperties(RawInputModifiers.None,PointerUpdateKind.LeftButtonReleased),KeyModifiers.None,MouseButton.Left));
            Dispatcher.UIThread.RunJobs();
            canvas.Tool=ToolType.Pointer;
            canvas.SetPanelSelection(target,false);Dispatcher.UIThread.RunJobs();
            Assert.Equal(RestoreErasedAppearanceBlock.None,canvas.CheckRestoreErasedAppearance());
            panel.Attach(canvas);Dispatcher.UIThread.RunJobs();
            var rows=panel.GetVisualDescendants().OfType<Border>().Where(b=>b.Classes.Contains("layerRow")).ToArray();
            Assert.Equal(2,rows.Length);
            var selected=Assert.Single(rows,b=>b.Classes.Contains("selected"));
            var other=Assert.Single(rows,b=>!b.Classes.Contains("selected"));
            var otherMenu=other.ContextMenu;
            otherMenu.Open(other);Dispatcher.UIThread.RunJobs();
            Assert.False(Assert.Single(otherMenu.Items.OfType<MenuItem>(),i=>i.Name=="RestoreErasedAppearanceMenuItem").IsVisible);
            otherMenu.Close();
            var menu=selected.ContextMenu;
            menu.Open(selected);Dispatcher.UIThread.RunJobs();
            var item=Assert.Single(menu.Items.OfType<MenuItem>(),i=>i.Name=="RestoreErasedAppearanceMenuItem");
            Assert.True(item.IsVisible);Assert.True(item.IsEnabled);var id=target.Id;
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Equal(2,canvas.GraphicsList.Count);Assert.Same(target,canvas.GraphicsList[1]);
            Assert.Equal(RestoreErasedAppearanceBlock.NoErasure,canvas.CheckRestoreErasedAppearance());
            menu.Close();canvas.Undo();Dispatcher.UIThread.RunJobs();
            var restoredSelection=canvas.GraphicsList[1];Assert.Equal(id,restoredSelection.Id);
            canvas.SetPanelSelection(restoredSelection,false);Dispatcher.UIThread.RunJobs();
            Assert.Equal(RestoreErasedAppearanceBlock.None,canvas.CheckRestoreErasedAppearance());
        }
        finally {panel.Detach();window.Close();SettingsRoot.Current=saved;}
    }
}
