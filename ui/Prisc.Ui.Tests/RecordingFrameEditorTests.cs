using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Threading;
using Prisc.Config;
using Prisc.PlatformUtil;
using Prisc.UI;
using Prisc.UI.Preview;
using Prisc.UI.Helpers;
using Xunit;

namespace Prisc.Ui.Tests
{
    [Collection(HeadlessApp.Collection)]
    public class RecordingFrameEditorTests
    {
        private static void Pump() => Dispatcher.UIThread.RunJobs();

        [AvaloniaFact]
        public void Actual_bands_leave_center_uncovered_preview_until_release_and_cancel_without_commit()
        {
            var previousSettings = SettingsRoot.Current;
            SettingsRoot.Current = new SettingsRoot();
            var uri = new Uri("avares://Prisc.Ui/Assets/VectorGeometries.axaml");
            Application.Current.Resources.MergedDictionaries.Add(new ResourceInclude(uri) { Source = uri });
            var area = new ScreenRect(80, 90, 321, 220);
            var border = new BorderWindow(area);
            border.Show();
            var accepted = new List<ScreenRect>();
            try
            {
                using var editor = new RecordingFrameEditor(border, area, accepted.Add);
                editor.Show(); Pump();
                Assert.Equal(4, editor.InputBands.Count);
                var center = new PixelPoint(area.Center.X, area.Center.Y);
                Assert.All(editor.InputBands, band =>
                {
                    Assert.False(band.ShowActivated);
                    Assert.False(band.Focusable);
                    Assert.Equal(CaptureRole.Tooltip, CaptureExclusion.GetRole(band));
                    Assert.False(new PixelRect(band.Position, new PixelSize((int)band.Width, (int)band.Height)).Contains(center));
                });

                var top = editor.InputBands[0];
                IPointer captured = null;
                top.AddHandler(InputElement.PointerPressedEvent, (_, e) => captured = e.Pointer, handledEventsToo: true);
                var edge = new Point(top.Width / 4, top.Height / 2);
                top.MouseDown(edge, MouseButton.Left); Pump();
                Assert.True(editor.IsDragging);
                top.MouseMove(edge + new Vector(18, 12)); Pump();
                Assert.Empty(accepted);
                Assert.Equal(area.Translate(18, 12), editor.Region);
                // The native window itself moved with the pointer. The local coordinate for
                // the same screen point is back at its original value.
                top.MouseUp(edge, MouseButton.Left); Pump();
                Assert.False(editor.IsDragging);
                Assert.Equal(editor.Region, Assert.Single(accepted));
                Assert.Equal(area.Size, accepted[0].Size);

                var corner = new Point(2, top.Height / 2);
                top.MouseDown(corner, MouseButton.Left); Pump();
                top.MouseMove(corner + new Vector(-10, -5)); Pump();
                Assert.True(editor.IsDragging);
                top.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
                top.MouseUp(corner, MouseButton.Left); Pump();
                Assert.False(editor.IsDragging);
                Assert.Equal(accepted[0], editor.Region);
                Assert.Single(accepted);
                top.MouseDown(corner, MouseButton.Left); Pump();
                top.MouseMove(corner + new Vector(12, 9)); Pump();
                top.MouseDown(corner, MouseButton.Right); Pump();
                top.MouseUp(corner, MouseButton.Right); top.MouseUp(corner, MouseButton.Left); Pump();
                Assert.False(editor.IsDragging);
                Assert.Equal(accepted[0], editor.Region);
                Assert.Single(accepted);
                top.MouseDown(corner, MouseButton.Left); Pump();
                top.MouseMove(corner + new Vector(18, 12)); Pump();
                Assert.True(editor.IsDragging);
                Assert.NotNull(captured);
                captured.Capture(null); Pump(); // the OS or another surface stole capture mid-drag
                top.MouseUp(corner, MouseButton.Left); Pump();
                Assert.False(editor.IsDragging);
                Assert.Equal(accepted[0], editor.Region);
                Assert.Single(accepted);
                Assert.True(editor.SelectRatio((16, 9)));
                Assert.Equal(editor.Region.Width * 9, editor.Region.Height * 16);
                Assert.Equal(2, accepted.Count);
                Assert.True(editor.SelectRatio((0, 0)));
                Assert.Equal(2, accepted.Count);
                var size = border.FindControl<TextBlock>("SizeText");
                Assert.Contains("×", size.Text);
                editor.Dispose(); Pump();
                Assert.All(editor.InputBands, b => Assert.False(b.IsVisible));
                Assert.False(border.FindControl<Border>("SizeBadge").IsVisible);
            }
            finally { border.Close(); SettingsRoot.Current = previousSettings; }
        }

        [Fact]
        public void Commit_during_WAIT_invalidates_spawn_rectangle_and_only_latest_area_builds_argv()
        {
            var page = new VideoCapturePage();
            page.CommitRegion(new ScreenRect(10, 4, 321, 240));
            Assert.False(page.HasMatchingRecorderRegion);
            Assert.Contains("10,4,321,240", page.BuildSpawnArguments());
            Assert.True(page.HasMatchingRecorderRegion);
            page.CommitRegion(new ScreenRect(35, 18, 320, 180));
            page.CommitRegion(new ScreenRect(62, 18, 288, 180));
            Assert.False(page.HasMatchingRecorderRegion); // production Start and respawn gate
            var latest = page.BuildSpawnArguments();
            Assert.Contains("62,18,288,180", latest);
            Assert.DoesNotContain("35,18,320,180", latest);
            Assert.True(page.HasMatchingRecorderRegion);
        }

        [Fact]
        public void Changed_region_uses_actual_video_or_icon_never_stale_preflight_photo()
        {
            var dir = Directory.CreateTempSubdirectory("prisc-frame-poster-test-").FullName;
            try
            {
                var poster = Path.Combine(dir, "cropped.png");
                var video = Path.Combine(dir, "video.mp4");
                File.WriteAllText(poster, "synthetic source");
                File.WriteAllText(video, "synthetic file for path selection; not decoded");
                var old = new PreviewRequest(dir, null, video, "video", false, null, null, 0, 64, 64);
                var changed = old with { IgnoreInitialCapturePoster = true };
                Assert.Equal(PreviewSourceKind.Video, SessionContentResolver.Resolve(changed).Kind);
                File.Delete(video);
                Assert.Equal(PreviewSourceKind.Image, SessionContentResolver.Resolve(old).Kind);
                Assert.NotEqual(PreviewSourceKind.Image, SessionContentResolver.Resolve(changed).Kind);
                Assert.True(File.Exists(poster)); // change of selection cannot delete a user file
            }
            finally { Directory.Delete(dir, true); }
        }
    }
}
