using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Prisc.Config;
using Prisc.Drawing;
using Prisc.Drawing.Graphics;
using Prisc.UI.Controls;
using Xunit;

namespace Prisc.Ui.Tests
{
    [Collection(HeadlessApp.Collection)]
    public class RegionCoverLayerTests
    {
        [AvaloniaFact]
        public void CutPaintIsNotALayerRowAndVisibleRowsReorderAcrossItsRealIndex()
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
                Assert.Equal(3, host.RowCount); // internal paint is not exposed as an annotation row

                // Move the bottom *visible* layer to top. A naive row-number subtraction
                // would place it one index short, beneath the image, because of the cover.
                host.Drop(2, 0);
                Dispatcher.UIThread.RunJobs();
                Assert.Same(desktop, canvas.GraphicsList.Last());
                Assert.Equal(3, host.RowCount);
                Assert.Contains(cover, canvas.GraphicsList);
                canvas.Undo();
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(desktop.Id, canvas.GraphicsList[0].Id);
                Assert.IsType<GraphicImage>(canvas.GraphicsList.Last());
                Assert.Equal(3, host.RowCount);
            }
            finally
            {
                panel.Detach();
                window.Close();
                SettingsRoot.Current = previous;
                File.Delete(path);
            }
        }
    }
}
