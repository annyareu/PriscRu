using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Prisc.Config;
using Prisc.Drawing.Graphics;
using Xunit;

namespace Prisc.Drawing.Tests
{
    public class OverlayStrokeWidthTests
    {
        static OverlayStrokeWidthTests() => SettingsRoot.Current ??= new SettingsRoot();

        private static double Width(ToolType tool) => tool switch
        {
            ToolType.Brush => 7.5,
            ToolType.Count => 5,
            _ => 15,
        };

        [AvaloniaFact]
        public void MixedSelectionChangesStrokeOnlyInOneDiscreteUndoStep()
        {
            var canvas = new DrawingCanvas { IsOverlayMode = true, Tool = ToolType.Pointer };
            var arrow = new GraphicArrow(Colors.Red, 3, new Point(10, 10), new Point(45, 50));
            var brush = new GraphicBrush(Colors.Blue, 1.5, new Point(70, 70));
            var rect = new GraphicRectangle(Colors.Green, 3, new Rect(100, 100, 60, 40));
            var ellipse = new GraphicEllipse(Colors.Yellow, 3, new Rect(200, 200, 60, 40));
            var count = new GraphicCount(Colors.Red, 1, new Point(300, 300), "1");
            var text = new GraphicText(canvas, new Point(400, 400)) { Body = "hello" };
            var fill = new GraphicFilledRectangle(Colors.Purple, new Rect(500, 500, 20, 20));
            var locked = new GraphicRectangle(Colors.Black, 3, new Rect(600, 500, 20, 20)) { Locked = true };
            var other = new GraphicRectangle(Colors.Black, 3, new Rect(700, 500, 20, 20));
            var hidden = new GraphicRectangle(Colors.Black, 3, new Rect(800, 500, 20, 20)) { Hidden = true };
            var selected = new GraphicBase[] { arrow, brush, rect, ellipse, count, text, fill, locked, hidden };
            foreach (var graphic in selected)
                canvas.GraphicsList.Add(graphic);
            canvas.GraphicsList.Add(other);
            canvas.AddCommandToHistory(false);
            foreach (var graphic in selected)
                graphic.IsSelected = true;
            var textFont = text.FontSize;
            var textWidth = text.LineWidth;
            var fillWidth = fill.LineWidth;
            var countFont = count.FontSize;
            var brushBounds = brush.Bounds;
            int appended = 0;
            canvas.HistoryAppended += (_, _) => appended++;

            Assert.Equal(5, canvas.ApplyOverlaySelectionStrokeWidth(Width));
            Assert.Equal(1, appended);
            Assert.Equal(15, arrow.LineWidth);
            Assert.Equal(7.5, brush.LineWidth);
            Assert.True(brush.Bounds.Width > brushBounds.Width);
            Assert.Equal(15, rect.LineWidth);
            Assert.Equal(15, ellipse.LineWidth);
            Assert.Equal(5, count.LineWidth);
            Assert.Equal(countFont, count.FontSize);
            Assert.Equal(textFont, text.FontSize);
            Assert.Equal(textWidth, text.LineWidth);
            Assert.Equal(fillWidth, fill.LineWidth);
            Assert.Equal(3, locked.LineWidth);
            Assert.Equal(3, hidden.LineWidth);
            Assert.Equal(3, other.LineWidth);
            Assert.Equal(Colors.Red, arrow.ObjectColor);
            Assert.Equal(Colors.Blue, brush.ObjectColor);
            Assert.Equal(selected.Length, canvas.SelectedCount);
            Assert.Equal(ToolType.Pointer, canvas.Tool);
            Assert.Equal(0, canvas.ApplyOverlaySelectionStrokeWidth(Width));
            Assert.Equal(1, appended);

            canvas.Undo();
            Assert.Equal(3, arrow.LineWidth);
            Assert.Equal(1.5, brush.LineWidth);
            Assert.Equal(3, rect.LineWidth);
            Assert.Equal(3, ellipse.LineWidth);
            Assert.Equal(1, count.LineWidth);
            canvas.Redo();
            Assert.Equal(15, arrow.LineWidth);
            Assert.Equal(7.5, brush.LineWidth);
            Assert.Equal(5, count.LineWidth);
            Assert.Equal(1, appended);
        }

        [AvaloniaFact]
        public void OneSelectedBoundGraphicDoesNotMergeOrAppendTwice()
        {
            var canvas = new DrawingCanvas { IsOverlayMode = true, Tool = ToolType.Pointer };
            var arrow = new GraphicArrow(Colors.Blue, 3, new Point(10, 10), new Point(50, 50));
            canvas.GraphicsList.Add(arrow);
            canvas.AddCommandToHistory(false);
            arrow.IsSelected = true;
            int appended = 0;
            canvas.HistoryAppended += (_, _) => appended++;
            Assert.Equal(1, canvas.ApplyOverlaySelectionStrokeWidth(Width));
            Assert.Equal(1, appended);
            Assert.Equal(15, arrow.LineWidth);
            Assert.Equal(1, canvas.ApplyOverlaySelectionStrokeWidth(_ => 9));
            Assert.Equal(2, appended);
            canvas.Undo();
            Assert.Equal(15, arrow.LineWidth);
            canvas.Undo();
            Assert.Equal(3, arrow.LineWidth);
        }

        [AvaloniaFact]
        public void SelectedColorUsesVisibleInkAndSkipsLockedHiddenAndUnsupported()
        {
            var canvas = new DrawingCanvas { IsOverlayMode = true, Tool = ToolType.Pointer };
            var rect = new GraphicRectangle(Colors.Red, 3, new Rect(10, 10, 30, 30));
            var text = new GraphicText(canvas, new Point(50, 50)) { Body = "text", ObjectColor = Colors.Yellow, Foreground = Colors.Red };
            var count = new GraphicCount(Colors.Red, 3, new Point(100, 100), "1");
            var filled = new GraphicFilledRectangle(Colors.Red, new Rect(130, 130, 30, 30));
            var locked = new GraphicRectangle(Colors.Red, 3, new Rect(200, 200, 30, 30)) { Locked = true };
            var hidden = new GraphicRectangle(Colors.Red, 3, new Rect(300, 300, 30, 30)) { Hidden = true };
            var other = new GraphicRectangle(Colors.Red, 3, new Rect(400, 400, 30, 30));
            var note = new GraphicStickyNote(Colors.Pink, new Point(500, 500));
            var selected = new GraphicBase[] { rect, text, count, filled, locked, hidden, note };
            foreach (var item in selected) canvas.GraphicsList.Add(item);
            canvas.GraphicsList.Add(other);
            canvas.AddCommandToHistory(false);
            foreach (var item in selected) item.IsSelected = true;
            int appended = 0;
            canvas.HistoryAppended += (_, _) => appended++;

            Assert.Equal(4, canvas.ApplyOverlaySelectionColor(Colors.Blue));
            Assert.Equal(1, appended);
            Assert.Equal(Colors.Blue, rect.ObjectColor);
            Assert.Equal(Colors.Blue, text.Foreground);
            Assert.Equal(Colors.Yellow, text.ObjectColor);
            Assert.Equal(Colors.Blue, count.ObjectColor);
            Assert.Equal(Colors.Blue, filled.ObjectColor);
            Assert.Equal(Colors.Red, locked.ObjectColor);
            Assert.Equal(Colors.Red, hidden.ObjectColor);
            Assert.Equal(Colors.Red, other.ObjectColor);
            Assert.Equal(Colors.Pink, note.ObjectColor);
            Assert.Equal(3, rect.LineWidth);
            Assert.Equal(0, canvas.ApplyOverlaySelectionColor(Colors.Blue));
            Assert.Equal(1, appended);
            Assert.Equal(ToolType.Pointer, canvas.Tool);
            Assert.Equal(selected.Length, canvas.SelectedCount);
            canvas.Undo();
            Assert.Equal(Colors.Red, rect.ObjectColor);
            Assert.Equal(Colors.Red, text.Foreground);
            Assert.Equal(Colors.Red, count.ObjectColor);
            Assert.Equal(Colors.Red, filled.ObjectColor);
            canvas.Redo();
            Assert.Equal(Colors.Blue, rect.ObjectColor);
            Assert.Equal(Colors.Blue, text.Foreground);
        }

        [AvaloniaFact]
        public void ExistingSolidBrushOpacityAndArtisticStyleAreNotChangedByColor()
        {
            var canvas = new DrawingCanvas { IsOverlayMode = true, Tool = ToolType.Pointer };
            var solid = new GraphicBrush(Colors.Red, 3, new Point(10, 10), BrushInkStyle.Solid);
            var artistic = new GraphicBrush(Colors.Red, 3, new Point(50, 50), BrushInkStyle.Artistic);
            canvas.GraphicsList.Add(solid); canvas.GraphicsList.Add(artistic);
            canvas.AddCommandToHistory(false);
            solid.IsSelected = artistic.IsSelected = true;
            var color = Color.FromArgb(120, 10, 20, 30);
            Assert.Equal(2, canvas.ApplyOverlaySelectionColor(color));
            Assert.Equal(Color.FromRgb(10, 20, 30), solid.ObjectColor);
            Assert.Equal(color, artistic.ObjectColor);
            Assert.Equal(BrushInkStyle.Solid, solid.InkStyle);
            Assert.Equal(BrushInkStyle.Artistic, artistic.InkStyle);
            Assert.Equal(0, canvas.ApplyOverlaySelectionColor(color));
        }

        [AvaloniaFact]
        public void OverlayPaletteDoesNotCommitWhilePointerOwnsAnUnfinishedGesture()
        {
            var canvas = new DrawingCanvas { IsOverlayMode = true, Tool = ToolType.Pointer };
            var r = new GraphicRectangle(Colors.Red, 3, new Rect(10, 10, 50, 50));
            canvas.GraphicsList.Add(r);
            canvas.AddCommandToHistory(false);
            r.IsSelected = true;
            var pointer = new Avalonia.Input.Pointer(42, Avalonia.Input.PointerType.Mouse, true);
            canvas.CaptureMouse(pointer);
            Assert.Equal(0, canvas.ApplyOverlaySelectionStrokeWidth(Width));
            Assert.Equal(0, canvas.ApplyOverlaySelectionColor(Colors.Blue));
            Assert.Equal(3, r.LineWidth);
            Assert.Equal(Colors.Red, r.ObjectColor);
            canvas.ReleaseMouseCapture();
        }

        [AvaloniaFact]
        public void ActualSkiaOverlayMarqueeSelectsFourArrowsAndRestylesAll()
        {
            var canvas = new DrawingCanvas { IsOverlayMode = true, Tool = ToolType.Pointer };
            var window = new Avalonia.Controls.Window { Width = 400, Height = 350, Content = canvas };
            window.Show();
            try
            {
                for (int i = 0; i < 4; i++)
                    canvas.GraphicsList.Add(new GraphicArrow(Colors.Red, 3,
                        new Point(40, 50 + 50 * i), new Point(220, 50 + 50 * i)));
                var outside = new GraphicArrow(Colors.Red, 3, new Point(280, 80), new Point(340, 80));
                canvas.GraphicsList.Add(outside);
                canvas.AddCommandToHistory(false);
                var source = canvas.Children[0];
                var pointer = new Avalonia.Input.Pointer(42, Avalonia.Input.PointerType.Mouse, true);
                Point Root(Point p) => canvas.TranslatePoint(p, window)!.Value;
                var from = Root(new Point(10, 10));
                var to = Root(new Point(255, 240));
                source.RaiseEvent(new Avalonia.Input.PointerPressedEventArgs(source, pointer, window, from, 0,
                    new Avalonia.Input.PointerPointProperties(Avalonia.Input.RawInputModifiers.LeftMouseButton,
                        Avalonia.Input.PointerUpdateKind.LeftButtonPressed), Avalonia.Input.KeyModifiers.None, 1));
                source.RaiseEvent(new Avalonia.Input.PointerEventArgs(Avalonia.Input.InputElement.PointerMovedEvent, source,
                    pointer, window, to, 16, new Avalonia.Input.PointerPointProperties(
                        Avalonia.Input.RawInputModifiers.LeftMouseButton, Avalonia.Input.PointerUpdateKind.Other),
                    Avalonia.Input.KeyModifiers.None));
                source.RaiseEvent(new Avalonia.Input.PointerReleasedEventArgs(source, pointer, window, to, 32,
                    new Avalonia.Input.PointerPointProperties(Avalonia.Input.RawInputModifiers.None,
                        Avalonia.Input.PointerUpdateKind.LeftButtonReleased), Avalonia.Input.KeyModifiers.None,
                    Avalonia.Input.MouseButton.Left));
                Assert.Equal(4, canvas.GraphicsList.SelectedItems.Length);
                Assert.False(outside.IsSelected);
                Assert.Equal(4, canvas.ApplyOverlaySelectionColor(Colors.Blue));
                Assert.Equal(4, canvas.ApplyOverlaySelectionStrokeWidth(_ => 15));
                Assert.All(canvas.GraphicsList.SelectedItems, shape =>
                {
                    Assert.Equal(Colors.Blue, shape.ObjectColor);
                    Assert.Equal(15, shape.LineWidth);
                });
                Assert.Equal(Colors.Red, outside.ObjectColor);
                Assert.Equal(3, outside.LineWidth);
                Assert.Equal(4, canvas.SelectedCount);
                canvas.Undo(); // grouped within this canvas
                foreach (var shape in canvas.GraphicsList)
                    Assert.Equal(3, shape.LineWidth);
            }
            finally { window.Close(); }
        }

        [AvaloniaFact]
        public void OverlayMethodLeavesEditorUntouched()
        {
            var canvas = new DrawingCanvas { Tool = ToolType.Pointer };
            var arrow = new GraphicArrow(Colors.Blue, 3, new Point(10, 10), new Point(50, 50));
            canvas.GraphicsList.Add(arrow);
            canvas.AddCommandToHistory(false);
            arrow.IsSelected = true;
            Assert.Equal(0, canvas.ApplyOverlaySelectionStrokeWidth(Width));
            Assert.Equal(0, canvas.ApplyOverlaySelectionColor(Colors.Red));
            Assert.Equal(3, arrow.LineWidth);
            Assert.Equal(Colors.Blue, arrow.ObjectColor);
        }
    }
}
