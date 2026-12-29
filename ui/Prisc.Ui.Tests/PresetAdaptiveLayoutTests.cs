using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Prisc.UI.Controls.Presets;
using Xunit;

namespace Prisc.Ui.Tests
{
    [Collection(HeadlessApp.Collection)]
    public class PresetAdaptiveLayoutTests
    {
        [AvaloniaFact]
        public void PresetChoices_WrapAtAvailableWidth_WithoutChangingSelection()
        {
            foreach (var (width, firstLineCount) in new[] { (500d, 5), (250d, 3), (180d, 2) })
                CheckWidth(width, firstLineCount);
        }

        private static void CheckWidth(double width, int firstLineCount)
        {
            var bar = new SegmentBar<int>(Enumerable.Range(1, 5)
                .Select(i => (i, $"Option {i}", (string)null)), _ => { });
            var panel = Assert.IsType<WrapPanel>(bar.Root.Child);
            foreach (var cell in panel.Children.OfType<RadioButton>())
            {
                cell.Width = 80;
                cell.Height = 30;
            }

            bar.Select(5);
            bar.Root.Measure(new Size(width, double.PositiveInfinity));
            bar.Root.Arrange(new Rect(0, 0, width, bar.Root.DesiredSize.Height));
            var cells = panel.Children.OfType<RadioButton>().ToArray();
            Assert.Equal(5, cells.Length);
            Assert.Equal(firstLineCount, cells.Count(c => c.Bounds.Y == cells[0].Bounds.Y));
            Assert.All(cells, c => Assert.InRange(c.Bounds.Right, 0, panel.Bounds.Width));
            Assert.True(bar.TryGetSelected(out var selection));
            Assert.Equal(5, selection);
        }
    }
}
