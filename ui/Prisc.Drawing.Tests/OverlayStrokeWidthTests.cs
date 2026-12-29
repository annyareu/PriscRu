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
            var selected = new GraphicBase[] { arrow, brush, rect, ellipse, count, text, fill, locked };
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
        public void OverlayMethodLeavesEditorUntouched()
        {
            var canvas = new DrawingCanvas { Tool = ToolType.Pointer };
            var arrow = new GraphicArrow(Colors.Blue, 3, new Point(10, 10), new Point(50, 50));
            canvas.GraphicsList.Add(arrow);
            canvas.AddCommandToHistory(false);
            arrow.IsSelected = true;
            Assert.Equal(0, canvas.ApplyOverlaySelectionStrokeWidth(Width));
            Assert.Equal(3, arrow.LineWidth);
        }
    }
}
