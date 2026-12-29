using System;
using Prisc.PlatformUtil;
using Prisc.UI;
using Xunit;
using static Prisc.UI.ShareRegionGeometry;

namespace Prisc.Ui.Tests
{
    public class RecordingFrameGeometryTests
    {
        private static readonly ScreenRect Desktop = new(-1920, -180, 4480, 1620);
        private static readonly ScreenRect Odd = new(-401, 121, 803, 447);
        private static readonly (int, int) Free = (0, 0);
        private static ScreenRect Drag(ScreenRect area, int handle, int dx, int dy, (int, int) ratio) =>
            RecordingFrameGeometry.ApplyDrag(area, handle, dx, dy, Desktop, ratio);

        [Theory]
        [InlineData(0, -411, 101, 813, 467)] [InlineData(1, -401, 101, 793, 467)]
        [InlineData(2, -411, 121, 813, 427)] [InlineData(3, -401, 121, 793, 427)]
        [InlineData(4, -411, 121, 813, 447)] [InlineData(5, -401, 101, 803, 467)]
        [InlineData(6, -401, 121, 793, 447)] [InlineData(7, -401, 121, 803, 427)]
        [InlineData(8, -411, 101, 803, 447)]
        public void Free_drag_updates_only_owned_edges(int handle, int x, int y, int w, int h) =>
            Assert.Equal(new ScreenRect(x, y, w, h), Drag(Odd, handle, -10, -20, Free));

        [Fact]
        public void Moving_clamps_at_negative_virtual_desktop_and_preserves_every_pixel()
        {
            Assert.Equal(new ScreenRect(-1920, 993, 803, 447), Drag(Odd, HandleBody, int.MinValue, int.MaxValue, (16, 9)));
            Assert.Equal(new ScreenRect(1757, -180, 803, 447), Drag(Odd, HandleBody, int.MaxValue, int.MinValue, Free));
            Assert.Equal(new ScreenRect(199, 121, 803, 447), Drag(Odd, HandleBody, 600, 0, (16, 9)));
        }

        [Fact]
        public void Crossing_opposite_corner_stops_at_recordable_minimum_not_negative_size()
        {
            Assert.Equal(new ScreenRect(386, 552, 16, 16), Drag(Odd, HandleTopLeft, int.MaxValue, int.MaxValue, Free));
            Assert.Equal(new ScreenRect(-401, 121, 32, 18), Drag(Odd, HandleBottomRight, int.MinValue, int.MinValue, (16, 9)));
            Assert.Equal(new ScreenRect(-401, 121, 803, 16), Drag(Odd, HandleBottom, 500, -10000, Free));
        }

        [Theory]
        [InlineData(16, 9)] [InlineData(9, 16)] [InlineData(4, 3)] [InlineData(3, 4)]
        [InlineData(1, 1)] [InlineData(4, 5)] [InlineData(5, 4)] [InlineData(21, 9)]
        public void Fit_and_every_drag_preserve_exact_preset_without_rounding_drift(int p, int q)
        {
            var fit = RecordingFrameGeometry.FitRatio(Odd, Desktop, (p, q));
            Assert.Equal((long)fit.Width * q, (long)fit.Height * p);
            Assert.InRange(fit.Width, 16, Odd.Width);
            Assert.InRange(fit.Height, 16, Odd.Height);
            Assert.InRange(Math.Abs(2 * (fit.X - Odd.X) + fit.Width - Odd.Width), 0, 1);
            Assert.InRange(Math.Abs(2 * (fit.Y - Odd.Y) + fit.Height - Odd.Height), 0, 1);
            Assert.Equal(fit, RecordingFrameGeometry.FitRatio(fit, Desktop, (p, q)));
            for (int handle = 0; handle <= HandleBody; handle++)
            {
                foreach (var (dx, dy) in new[] { (-890, -1700), (87, 136), (-81, 19), (0, 0), (2100, 2600) })
                {
                    var r = Drag(fit, handle, dx, dy, (p, q));
                    Assert.Equal((long)r.Width * q, (long)r.Height * p);
                    Assert.Equal((r.Width, r.Height), RecordingResolutionGuard.PredictWindowsOutput(r.Width, r.Height, 0, 0));
                    Assert.InRange(r.Width, 16, Desktop.Width);
                    Assert.InRange(r.Height, 16, Desktop.Height);
                    Assert.InRange(r.Left, Desktop.Left, Desktop.Right - r.Width);
                    Assert.InRange(r.Top, Desktop.Top, Desktop.Bottom - r.Height);
                    if (handle is HandleTopLeft or HandleBottomLeft or HandleLeft) Assert.Equal(fit.Right, r.Right);
                    if (handle is HandleTopRight or HandleBottomRight or HandleRight) Assert.Equal(fit.Left, r.Left);
                    if (handle is HandleTopLeft or HandleTopRight or HandleTop) Assert.Equal(fit.Bottom, r.Bottom);
                    if (handle is HandleBottomLeft or HandleBottomRight or HandleBottom) Assert.Equal(fit.Top, r.Top);
                }
            }
            if (p == 21) Assert.Equal(RecordingFrameGeometry.FitRatio(Odd, Desktop, (7, 3)), fit);
        }

        [Fact]
        public void Side_resizes_symmetrically_then_slides_perpendicular_to_fit_boundary()
        {
            var area = new ScreenRect(100, 100, 160, 90);
            Assert.Equal(new ScreenRect(100, 55, 320, 180), Drag(area, HandleRight, 160, 500, (16, 9)));
            Assert.Equal(new ScreenRect(20, 10, 320, 180), Drag(area, HandleTop, 500, -90, (16, 9)));
            var edge = new ScreenRect(100, -180, 160, 90);
            Assert.Equal(new ScreenRect(100, -180, 320, 180), Drag(edge, HandleRight, 160, 0, (16, 9)));
            Assert.Equal(area, Drag(area, HandleRight, 0, 200, (16, 9)));
        }

        [Fact]
        public void Exact_ratio_uses_reduced_units_and_grows_only_to_minimum_if_too_thin()
        {
            var narrow = new ScreenRect(-1920, -180, 1, 900);
            Assert.Equal(new ScreenRect(-1920, 238, 36, 64), RecordingFrameGeometry.FitRatio(narrow, Desktop, (9, 16)));
            var odd = new ScreenRect(10, 10, 103, 53);
            Assert.Equal(new ScreenRect(19, 18, 84, 36), RecordingFrameGeometry.FitRatio(odd, Desktop, (21, 9)));
            var small = new ScreenRect(0, 0, 15, 15);
            Assert.Equal(small, RecordingFrameGeometry.FitRatio(small, small, (16, 9)));
        }

        [Fact]
        public void Free_zero_delta_and_invalid_presets_never_reframe_or_change_other_axis()
        {
            Assert.Equal(Odd, RecordingFrameGeometry.FitRatio(Odd, Desktop, Free));
            foreach (var r in new[] { (-1, 4), (0, 4), (4, 0), (int.MaxValue, 1) })
            {
                Assert.Equal(Odd, RecordingFrameGeometry.FitRatio(Odd, Desktop, r));
                Assert.Equal(Odd, Drag(Odd, HandleBottomRight, 5, 6, r));
            }
            for (int i = 0; i <= HandleBody; i++) Assert.Equal(Odd, Drag(Odd, i, 0, 0, (16, 9)));
        }

        [Fact]
        public void Large_negative_coordinates_and_extreme_delta_do_not_wrap()
        {
            var bounds = new ScreenRect(int.MinValue, -100, int.MaxValue, 1000);
            var anchor = new ScreenRect(int.MinValue + 100, 20, 51, 35);
            var rect = RecordingFrameGeometry.ApplyDrag(anchor, HandleRight, int.MaxValue, -89, bounds, Free);
            Assert.Equal(-1, rect.Right);
            Assert.Equal((anchor.Left, anchor.Top, anchor.Height), (rect.Left, rect.Top, rect.Height));
        }
    }
}
