using System;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Prisc.Localization;
using Prisc.UI;
using Prisc.UI.Services;
using Prisc.Config;
using Xunit;

namespace Prisc.Ui.Tests
{
    public sealed class TelegramShareTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "PriscTelegramTest", Guid.NewGuid().ToString("N"));

        public TelegramShareTests() => Directory.CreateDirectory(_root);
        public void Dispose()
        {
            try { Directory.Delete(_root, recursive: true); }
            catch { }
        }

        [Theory]
        [InlineData("\"C:\\Program Files\\Telegram Desktop\\Telegram.exe\" -- \"%1\"", "C:\\Program Files\\Telegram Desktop\\Telegram.exe")]
        [InlineData("C:\\Users\\Name\\Telegram Desktop\\Telegram.exe -workdir x", "C:\\Users\\Name\\Telegram Desktop\\Telegram.exe")]
        [InlineData("invalid command", null)]
        [InlineData("\"missing closing quote", null)]
        public void Extract_only_the_registered_executable_not_the_commands(string command, string expected)
            => Assert.Equal(expected, TelegramShare.ExecutableFromRegistration(command));

        [Theory]
        [InlineData(6, 2, 4, "-sendpath")]
        [InlineData(6, 2, 5, "--")]
        [InlineData(7, 0, 0, "--")]
        public void File_is_one_separate_argument_not_a_url_or_shell_command(int major, int minor, int build, string flag)
        {
            var executable = Path.Combine(_root, "Telegram Desktop", "Telegram.exe");
            var file = Path.Combine(_root, "Снимок & (1).png");
            File.WriteAllBytes(file, new byte[] { 137, 80, 78, 71 });
            var launch = TelegramShare.CreateStartInfo(executable, file, new Version(major, minor, build, 0));
            Assert.Equal(executable, launch.FileName);
            Assert.False(launch.UseShellExecute);
            Assert.Equal(new[] { flag, file }, launch.ArgumentList.ToArray());
            Assert.Equal(Path.GetDirectoryName(executable), launch.WorkingDirectory);
            Assert.Equal(String.Empty, launch.Arguments);
        }

        [Fact]
        public void Selects_actual_image_or_finished_video_never_a_video_poster_or_unrendered_project()
        {
            using var session = new SessionInfo(Path.Combine(_root, "session.json"));
            var png = Path.Combine(_root, "poster.png");
            File.WriteAllBytes(png, new byte[] { 1, 2, 3 });
            session.PreviewImgPath = png;
            Assert.Equal(png, TelegramShare.SessionMediaPath(session));
            session.ContentKind = "video";
            session.SingleTrack = true;
            Assert.Null(TelegramShare.SessionMediaPath(session)); // poster not sent for a missing recording
            var video = Path.Combine(_root, "video.mp4");
            File.WriteAllBytes(video, new byte[] { 4, 5, 6 });
            session.VideoPath = video;
            Assert.Equal(video, TelegramShare.SessionMediaPath(session));
            session.IsVideoProject = true;
            Assert.Null(TelegramShare.SessionMediaPath(session));
        }

        [Fact]
        public void Pending_image_snapshot_is_never_reused_or_removed_by_another_share()
        {
            using var session = new SessionInfo(Path.Combine(_root, "session.json"));
            var first = TelegramShare.NewImageSharePath(session);
            File.WriteAllBytes(first, new byte[] { 1, 2, 3 });
            var second = TelegramShare.NewImageSharePath(session);
            File.WriteAllBytes(second, new byte[] { 4, 5, 6 });
            Assert.NotEqual(first, second);
            Assert.Equal(".png", Path.GetExtension(first));
            Assert.StartsWith(Path.Combine(_root, "telegram"), first);
            Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(first));
        }

        [Fact]
        public void Capture_marker_can_be_consumed_once_only_and_never_consumes_upload()
        {
            var marker = Path.Combine(_root, "action.txt");
            File.WriteAllText(marker, "upload\n");
            Assert.False(CaptureSessionDispatcher.TryConsumeTelegramCaptureAction(_root));
            Assert.True(File.Exists(marker));
            File.WriteAllText(marker, "telegram\n");
            Assert.True(CaptureSessionDispatcher.TryConsumeTelegramCaptureAction(_root));
            Assert.False(File.Exists(marker));
            Assert.False(CaptureSessionDispatcher.TryConsumeTelegramCaptureAction(_root));
        }

        [Fact]
        public void Concurrent_capture_notifications_consume_the_marker_exactly_once()
        {
            for (var attempt = 0; attempt < 32; attempt++)
            {
                var folder = Path.Combine(_root, "race-" + attempt);
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, "action.txt"), "telegram\n");
                var successes = 0;
                Parallel.For(0, 16, _ =>
                {
                    if (CaptureSessionDispatcher.TryConsumeTelegramCaptureAction(folder))
                        Interlocked.Increment(ref successes);
                });
                Assert.Equal(1, successes);
                Assert.False(File.Exists(Path.Combine(folder, "action.txt")));
                Assert.True(File.Exists(Path.Combine(folder, ".telegram-action-consumed")));
            }
        }

        [Fact]
        public void A_claim_prevents_sharing_and_default_edit_even_if_the_original_marker_remains()
        {
            var marker = Path.Combine(_root, "action.txt");
            File.WriteAllText(marker, "telegram\n");
            File.WriteAllText(Path.Combine(_root, ".telegram-action-consumed"), String.Empty);
            Assert.False(CaptureSessionDispatcher.TryConsumeTelegramCaptureAction(_root));
            var readCalled = false;
            Assert.False(CaptureSessionDispatcher.TryReadUnconsumedCaptureAction(
                _root, _ => { readCalled = true; return "telegram"; }, out var action));
            Assert.False(readCalled);
            Assert.Null(action);
            Assert.True(File.Exists(marker));
        }

        [Fact]
        public void A_marker_removed_between_the_initial_check_and_read_is_not_a_default_Edit()
        {
            File.WriteAllText(Path.Combine(_root, "action.txt"), "telegram\n");
            var read = CaptureSessionDispatcher.TryReadUnconsumedCaptureAction(_root, marker =>
            {
                // Deterministic interleaving: the second completion claims and
                // removes Telegram after our first check but before we read action.txt.
                Assert.True(CaptureSessionDispatcher.TryConsumeTelegramCaptureAction(_root));
                Assert.False(File.Exists(marker));
                return null;
            }, out var action);
            Assert.False(read); // production returns before default Edit or session registration
            Assert.Null(action);
        }

        [Fact]
        public void Markers_and_render_requests_are_explicit_and_never_implicit_shares()
        {
            Assert.Equal(CaptureAction.Telegram, CaptureSessionDispatcher.ParseSessionAction("telegram"));
            Assert.Equal(CaptureAction.Telegram, CaptureSessionDispatcher.ParseSessionAction("TELEGRAM"));
            Assert.Equal(CaptureAction.Copy, CaptureSessionDispatcher.ParseSessionAction("copy"));
            Assert.Equal(CaptureAction.Edit, CaptureSessionDispatcher.ParseSessionAction(null));
            var settings = new SettingsVideoEditor();
            var plain = RenderPresets.Create(RenderPreset.Share, settings);
            Assert.False(plain.SendToTelegram);
            var requested = plain with { SendToTelegram = true };
            Assert.True(requested.SendToTelegram);
            Assert.False(RenderPresets.Create(RenderPreset.Share, settings).SendToTelegram);
        }

        [Theory]
        [InlineData(true, true, true, "launched")]
        [InlineData(true, true, false, "manual")]
        [InlineData(true, false, true, "missing")]
        [InlineData(false, true, true, "")]
        public async Task ShareIsOnlyAFileHandoffWithAnExplicitFallbackPath(
            bool enabled, bool exists, bool launchWorks, string expected)
        {
            var path = Path.Combine(_root, "Проверка 6 — тест.png");
            if (exists)
                File.WriteAllBytes(path, new byte[] { 4, 2 });
            var outcome = "";
            var attempts = 0;
            await TelegramShare.ShareFileAsync(path, enabled,
                file => { Assert.Equal(path, file); attempts++; return launchWorks; },
                () => { outcome += "missing"; return Task.CompletedTask; },
                () => outcome += "launched",
                file => { Assert.Equal(path, file); outcome += "manual"; return Task.CompletedTask; });
            Assert.Equal(enabled && exists ? 1 : 0, attempts);
            Assert.Equal(expected, outcome);
            if (exists)
                Assert.Equal(new byte[] { 4, 2 }, File.ReadAllBytes(path));
        }

        [Fact]
        public void The_button_and_all_outcomes_have_accurate_russian_localization()
        {
            var saved = CultureInfo.CurrentUICulture;
            try
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("ru-RU");
                Assert.Equal("Отправить в Telegram", Loc.T("Telegram_Send"));
                Assert.Contains("скрепку", Loc.T("Telegram_ManualAttach", "test.png"));
                Assert.DoesNotContain("буфер", Loc.T("Telegram_ManualAttach", "test.png"));
                Assert.Contains("Выберите чат", Loc.T("Telegram_ChooseRecipient"));
                Assert.Contains("C:\\test.png", Loc.T("Telegram_ManualAttach", "C:\\test.png"));
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
                Assert.Equal("Send to Telegram", Loc.T("Telegram_Send"));
            }
            finally { CultureInfo.CurrentUICulture = saved; }
        }
    }
}
