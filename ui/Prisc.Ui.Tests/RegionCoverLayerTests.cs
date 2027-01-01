using System;
using System.IO;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.VisualTree;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Prisc.Config;
using Prisc.Drawing;
using Prisc.Drawing.Graphics;
using Prisc.UI;
using Prisc.UI.Controls;
using Prisc.UI.Dialogs.ColorPicker;
using Prisc.Localization;
using Prisc.Util;
using Xunit;

namespace Prisc.Ui.Tests
{
    [Collection(HeadlessApp.Collection)]
    public class RegionCoverLayerTests
    {
        [AvaloniaFact]
        public void CutFillIsAnExplicitLockedLayerAndAllRowsHaveRealIndices()
        {
            var previous = SettingsRoot.Current;
            SettingsRoot.Current = new SettingsRoot();
            var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".png");
            var canvas = new DrawingCanvas { Tool = ToolType.ImageRegion };
            var window = new Window { Width = 400, Height = 300, Content = canvas };
            var panel = new LayersPanel();
            try
            {
                var desktop = new GraphicFilledRectangle(Colors.Gray, new Rect(0, 0, 200, 150));
                var shape = new GraphicFilledRectangle(Colors.Red, new Rect(20, 20, 30, 30));
                canvas.GraphicsList.Add(desktop);
                canvas.GraphicsList.Add(shape);
                window.Show();
                var surface = canvas.Children[0];
                var pointer = new Pointer(42, PointerType.Mouse, true);
                Point root(Point p) => canvas.TranslatePoint(p, window) ?? p;
                surface.RaiseEvent(new PointerPressedEventArgs(surface, pointer, window, root(new Point(20, 20)), 0,
                    new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None, 1));
                surface.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, surface, pointer, window, root(new Point(50, 50)), 0,
                    new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other), KeyModifiers.None));
                surface.RaiseEvent(new PointerReleasedEventArgs(surface, pointer, window, root(new Point(50, 50)), 0,
                    new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left));
                Assert.True(canvas.ImageRegionReady);
                Assert.True(canvas.ApplyImageRegion(path, true));
                Assert.Equal(4, canvas.Count);
                var cover = Assert.IsType<GraphicFilledRectangle>(canvas.GraphicsList[2]);
                Assert.True(cover.IsRegionCover);
                Assert.IsType<GraphicImage>(canvas.GraphicsList[3]);
                panel.Attach(canvas);
                var host = (IRowReorderDragHost)panel;
                Assert.Equal(4, host.RowCount);
                Assert.True(cover.Locked);
                host.Drop(1, 0);
                Assert.Same(cover, canvas.GraphicsList[2]); // locked cover cannot be reordered directly

                // Move the bottom *visible* layer to top. A naive row-number subtraction
                // would place it one index short, beneath the image, because of the cover.
                host.Drop(3, 0);
                Dispatcher.UIThread.RunJobs();
                Assert.Same(desktop, canvas.GraphicsList.Last());
                Assert.Equal(4, host.RowCount);
                Assert.Contains(cover, canvas.GraphicsList);
                canvas.Undo();
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(desktop.Id, canvas.GraphicsList[0].Id);
                Assert.IsType<GraphicImage>(canvas.GraphicsList.Last());
                Assert.Equal(4, host.RowCount);
            }
            finally
            {
                panel.Detach();
                window.Close();
                SettingsRoot.Current = previous;
                File.Delete(path);
            }
        }
        [AvaloniaFact]
        public void ActualEditorLayersUnlockSelectRecolorDeleteAndUndoCutFill()
        {
            var previous = SettingsRoot.Current;
            var culture = CultureInfo.CurrentUICulture;
            SettingsRoot.Current = new SettingsRoot();
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("ru-RU");
            var dir = Directory.CreateTempSubdirectory("prisc-layer-cut-");
            using var session = new SessionInfo(Path.Combine(dir.FullName, "session.json"));
            EditorWindow window = null;
            void Pump()
            {
                Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
                Dispatcher.UIThread.RunJobs();
            }
            try
            {
                PriscRuAcceptanceLocalizationTests.IncludeApplicationResources();
                foreach (var name in new[] { "ToolButton", "CompactSpinner", "ThemedSpinner", "CompactDropDown", "ThemedDropDown" })
                {
                    var uri = new Uri("avares://Prisc.Ui/Controls/" + name + ".axaml");
                    Application.Current.Resources.MergedDictionaries.Add(new ResourceInclude(uri) { Source = uri });
                }
                window = new EditorWindow(session) { Width = 1120, Height = 820 };
                window.Show(); Pump();
                var canvas = window.FindControl<DrawingCanvas>("drawingCanvas")!;
                canvas.AddGraphics(new GraphicBase[] {
                    new GraphicFilledRectangle(Colors.Gray, new Rect(0,0,200,150)),
                    new GraphicFilledRectangle(Colors.Red, new Rect(20,20,30,30))
                });
                canvas.Tool = ToolType.ImageRegion; Pump();
                var surface = canvas.Children[0];
                var pointer = new Pointer(42, PointerType.Mouse, true);
                Point root(Point p) => canvas.TranslatePoint(p, window)!.Value;
                var origin = new Point(20,20);
                var end = new Point(50,50);
                surface.RaiseEvent(new PointerPressedEventArgs(surface,pointer,window,root(origin),0,
                    new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.LeftButtonPressed),0,1));
                surface.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent,surface,pointer,window,root(end),1,
                    new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.Other),0));
                surface.RaiseEvent(new PointerReleasedEventArgs(surface,pointer,window,root(end),2,
                    new PointerPointProperties(0,PointerUpdateKind.LeftButtonReleased),0,MouseButton.Left));
                Pump();
                Assert.True(canvas.ImageRegionReady);
                var path=Path.Combine(dir.FullName,"fragment.png");
                Assert.True(canvas.ApplyImageRegion(path,true,Colors.White));
                Pump();
                var cover = Assert.Single(canvas.GraphicsList.OfType<GraphicFilledRectangle>(),g=>g.IsRegionCover);
                var id = cover.Id;
                Assert.True(cover.Locked);
                Assert.False(cover.IsSelected);
                window.SidebarVisible = true; Pump();
                var panel = window.FindControl<LayersPanel>("layersPanel")!;
                Border Row()
                {
                    var label = panel.GetVisualDescendants().OfType<TextBlock>()
                        .Single(b => b.Text == "Фон выреза");
                    return label.GetVisualAncestors().OfType<Border>().First(r => r.Classes.Contains("layerRow"));
                }
                Button Button(string key) => Row().GetVisualDescendants().OfType<Button>()
                    .Single(b => Equals(ToolTip.GetTip(b), Loc.T(key)));
                void ClickButton(Button b)
                {
                    b.RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent,b)); Pump();
                }
                void PickRow()
                {
                    var row=Row();
                    var pt=row.TranslatePoint(new Point(row.Bounds.Width/2,row.Bounds.Height/2),window)!.Value;
                    row.RaiseEvent(new PointerPressedEventArgs(row,new Pointer(51,PointerType.Mouse,true),window,pt,0,
                        new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.LeftButtonPressed),0,1));
                    Pump();
                }
                Assert.False(Button("SettingsExtra_24c5c254304d").IsEnabled);
                PickRow(); Assert.False(cover.IsSelected);
                ClickButton(Button("SettingsExtra_227eed52565e")); // actual row lock control
                Assert.False(cover.Locked);
                Assert.True(Button("SettingsExtra_24c5c254304d").IsEnabled);
                PickRow(); Assert.Same(cover,Assert.Single(canvas.GraphicsList.SelectedItems));
                Assert.Equal("Фон выреза", canvas.SubjectDisplayName);
                var bar=window.FindControl<DockAndWrapPanel>("PropertiesBar")!;
                var swatch=Assert.Single(bar.GetVisualDescendants().OfType<Border>(), b =>
                    b.Classes.Contains("colorSwatch") && b.IsEffectivelyVisible);
                var pt=swatch.TranslatePoint(new Point(swatch.Bounds.Width/2,swatch.Bounds.Height/2),window)!.Value;
                window.MouseMove(pt);window.MouseDown(pt,MouseButton.Left);window.MouseUp(pt,MouseButton.Left);Pump();
                var popup=window.FindControl<Avalonia.Controls.Primitives.Popup>("miniColorPopup")!;
                Assert.True(popup.IsOpen);
                var dialog=window.FindControl<MiniColorDialog>("miniColor")!;
                dialog.CurrentColor=HslRgbColor.FromColor(Colors.Blue);dialog.Accept();Pump();
                Assert.Equal(Colors.Blue, cover.ObjectColor);
                Assert.Contains(canvas.GraphicsList.OfType<GraphicFilledRectangle>(),g=>!g.IsRegionCover && g.ObjectColor==Colors.Red);
                Assert.False(canvas.HasStyleSubject);
                ClickButton(Button("SettingsExtra_5b64e0a7dc58")); // actual selected row Delete
                Assert.DoesNotContain(canvas.GraphicsList,g=>g.Id==id);
                canvas.Undo(); Pump();
                var restored=Assert.IsType<GraphicFilledRectangle>(Assert.Single(canvas.GraphicsList,g=>g.Id==id));
                Assert.False(restored.Locked);Assert.Equal(Colors.Blue,restored.ObjectColor);
                Assert.NotNull(Row());
                canvas.Redo();Pump();
                Assert.DoesNotContain(canvas.GraphicsList,g=>g.Id==id);
            }
            finally
            {
                window?.Close(); SettingsRoot.Current=previous;
                CultureInfo.CurrentUICulture=culture;dir.Delete(true);
            }
        }
    }
}
