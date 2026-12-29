using System.Threading.Tasks;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Prisc.Drawing.Graphics;
using Xunit;

namespace Prisc.Drawing.Tests
{
    public class TrackerBrushTests
    {
        [Fact]
        public async Task SharedSelectionTrackerBrushesAreImmutableAndReadableAcrossThreads()
        {
            // Access the shared values before handing them to a separate thread. A mutable
            // SolidColorBrush binds to its creating dispatcher and cannot be shared this way.
            ISolidColorBrush outer = GraphicBase.HandleBrush;
            ISolidColorBrush inner = GraphicBase.HandleBrush2;
            Assert.IsType<ImmutableSolidColorBrush>(outer);
            Assert.IsType<ImmutableSolidColorBrush>(inner);
            var expected = outer.Color;
            var colors = await Task.Run(() => (outer.Color, inner.Color, outer.Transform, inner.Transform));
            Assert.Equal(expected, colors.Item1);
            Assert.Equal(Colors.White, colors.Item2);
            Assert.Null(colors.Item3);
            Assert.Null(colors.Item4);
        }
    }
}
