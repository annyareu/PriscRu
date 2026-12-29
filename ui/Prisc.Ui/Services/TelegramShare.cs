using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.Notifications;
using Microsoft.Win32;
using Prisc.Config;
using Prisc.Localization;
using Prisc.UI.Helpers;

namespace Prisc.UI.Services
{
    /// <summary>
    /// A local hand-off to Telegram Desktop's own Explorer "Send To" handler.
    /// https://github.com/telegramdesktop/tdesktop/wiki/Command-Line-Switches
    /// Telegram 6.2.5 replaced -sendpath with -- &lt;url/file&gt;. Both are its
    /// native file hand-off, not web share links; the recipient and send action
    /// are chosen in Telegram. This is deliberately separate from UploadManager:
    /// no bot credentials, web uploads or links, and Prisc cannot claim a send.
    /// </summary>
    public static class TelegramShare
    {
        public static bool IsEnabled => SettingsRoot.Current?.Uploads?.TelegramEnabled != false;
        public static string SessionMediaPath(SessionInfo session)
        {
            // Never send a recording's poster instead of its actual video, or a
            // project which has not been rendered yet.
            if (session == null || session.IsProject || !session.IsIdle)
                return null;
            var path = session.IsVideo ? session.VideoPath : session.PreviewImgPath;
            return !String.IsNullOrEmpty(path) && File.Exists(path) ? path : null;
        }

        public static async Task ShareSessionAsync(Window host, SessionInfo session)
        {
            if (!IsEnabled)
                return;
            var path = SessionMediaPath(session);
            if (path == null)
            {
                await MissingFileAsync(host);
                return;
            }

            if (session.IsVideo)
                await ShareFileAsync(host, path); // large finished video itself, not another copy
            else
                await ShareImageFileAsync(host, session, path);
        }

        /// <summary>For the capture overlay's explicit Telegram action, use the
        /// capturer's fixed cropped.png artifact, not a path read out of a
        /// session JSON that might have been edited after the capture.</summary>
        public static Task ShareCapturedImageAsync(Window host, SessionInfo session)
        {
            if (!IsEnabled)
                return Task.CompletedTask;
            if (session == null)
                return MissingFileAsync(host);
            var path = Path.Combine(Path.GetDirectoryName(session.FilePath)!, "cropped.png");
            return ShareImageFileAsync(host, session, path);
        }

        private static async Task ShareImageFileAsync(Window host, SessionInfo session, string path)
        {
            if (!IsEnabled)
                return;
            // PreviewImgPath is replaced and the previous PNG deleted on the
            // next edit. Hand over a dedicated snapshot instead.
            try
            {
                var copy = NewImageSharePath(session, Path.GetExtension(path));
                File.Copy(path, copy);
                path = copy;
            }
            catch (Exception)
            {
                await MissingFileAsync(host);
                return;
            }
            await ShareFileAsync(host, path);
        }

        /// <summary>
        /// Snapshot inside the session's managed storage, never the transient
        /// preview file or the user's original. Each explicit share gets its
        /// own path, so another edit/share does not invalidate a pending send.
        /// Session retention/Delete cleans the snapshot with the session.
        /// </summary>
        public static string NewImageSharePath(SessionInfo session, string extension = ".png")
        {
            var directory = Path.Combine(Path.GetDirectoryName(session.FilePath)!, "telegram", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            return Path.Combine(directory, Loc.T("Telegram_StillImageName") + extension);
        }

        public static Task MissingFileAsync(Window host) =>
            NiceDialog.ShowNoticeAsync(host, NiceDialogIcon.Warning,
                Loc.T("Telegram_NoFile"), Loc.T("Telegram_Send"));

        /// <summary>
        /// Builds exactly one executable launch with two separate arguments.
        /// The file name is never evaluated by a shell, even with spaces,
        /// Unicode, ampersands or other shell metacharacters.
        /// </summary>
        public static ProcessStartInfo CreateStartInfo(string telegramExe, string mediaFile, Version version)
        {
            var startInfo = new ProcessStartInfo(telegramExe)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(telegramExe)!,
            };
            // v6.2.4 launcher.cpp accepts -sendpath; v6.2.5 launcher.cpp
            // removed it and uses -- for paths as well as URLs. The Windows
            // executable embeds a standard FILEVERSION tuple (Telegram.rc).
            startInfo.ArgumentList.Add(version < new Version(6, 2, 5) ? "-sendpath" : "--");
            startInfo.ArgumentList.Add(Path.GetFullPath(mediaFile));
            return startInfo;
        }

        /// <summary>Extract only the registered executable, not its URL argument
        /// template. The standard desktop registration quotes paths with spaces;
        /// accept legacy unquoted absolute paths too.</summary>
        public static string ExecutableFromRegistration(string command)
        {
            if (String.IsNullOrWhiteSpace(command))
                return null;
            command = command.Trim();
            if (command[0] == '"')
            {
                var closing = command.IndexOf('"', 1);
                return closing > 1 ? command.Substring(1, closing - 1) : null;
            }
            var end = command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (end < 0)
                return null;
            end += 4;
            return end == command.Length || Char.IsWhiteSpace(command[end])
                ? command.Substring(0, end) : null;
        }

        private static bool IsTelegramExe(string path)
        {
            return !String.IsNullOrWhiteSpace(path)
                && Path.IsPathFullyQualified(path)
                && String.Equals(Path.GetFileName(path), "Telegram.exe", StringComparison.OrdinalIgnoreCase)
                && File.Exists(path);
        }

        private static string FindDesktopClient()
        {
            if (!OperatingSystem.IsWindows())
                return null;

            // Prefer a running Telegram Desktop: it may be a portable install.
            try
            {
                var processes = Process.GetProcessesByName("Telegram");
                try
                {
                    foreach (var process in processes)
                    {
                        try
                        {
                            var path = process.MainModule?.FileName;
                            if (IsTelegramExe(path))
                                return path;
                        }
                        catch { /* a different user's process or one which exited */ }
                    }
                }
                finally
                {
                    foreach (var process in processes)
                        process.Dispose();
                }
            }
            catch { }

            // A registered tg:// handler identifies custom install locations.
            // Never launch the registration's command template or use a
            // protocol URL: Telegram's public share URL cannot attach files.
            try
            {
                using var command = Registry.ClassesRoot.OpenSubKey(@"tg\shell\open\command");
                var path = ExecutableFromRegistration(command?.GetValue(null) as string);
                if (IsTelegramExe(path))
                    return path;
            }
            catch { }

            foreach (var root in new[] {
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            })
            {
                if (String.IsNullOrWhiteSpace(root))
                    continue;
                var path = Path.Combine(root, "Telegram Desktop", "Telegram.exe");
                if (IsTelegramExe(path))
                    return path;
            }

            return null;
        }

        /// <summary>Called only by an explicit "Send to Telegram" action (or the
        /// completion of a requested Telegram video render). Success means
        /// the local file was handed to the client, not that it was sent.</summary>
        public static async Task ShareFileAsync(Window host, string path)
        {
            if (!IsEnabled)
                return;
            if (String.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                await MissingFileAsync(host);
                return;
            }

            var executable = FindDesktopClient();
            if (executable != null)
            {
                try
                {
                    var fileVersion = FileVersionInfo.GetVersionInfo(executable);
                    if (fileVersion.FileMajorPart > 0)
                    {
                        var version = new Version(fileVersion.FileMajorPart, fileVersion.FileMinorPart, fileVersion.FileBuildPart, fileVersion.FilePrivatePart);
                        using var process = Process.Start(CreateStartInfo(executable, path, version));
                        if (process != null)
                        {
                            Toast.Show(host ?? Toast.GetActiveOrMainWindow(), Loc.T("Telegram_ChooseRecipient"));
                            return;
                        }
                    } // unknown version: do not guess the obsolete/current command dialect
                }
                catch { /* e.g. packaged client disallows Win32 activation: manual file hand-off */ }
            }

            // No Win32 desktop client or launch failed (Store installations
            // can behave differently). Offer the actual file via the clipboard
            // and explain that the user still needs to open Telegram and paste.
            // ClipboardImpl uses CF_HDROP directly on Windows, even tray-only.
            host ??= Toast.GetActiveOrMainWindow();
            if (OperatingSystem.IsWindowsVersionAtLeast(6, 1))
            {
                try
                {
                    await ClipboardImpl.SetClipboardFiles(host?.Clipboard, host?.StorageProvider, path);
                    await NiceDialog.ShowNoticeAsync(host, NiceDialogIcon.Information,
                        Loc.T("Telegram_ManualPaste"), Loc.T("Telegram_Send"));
                    return;
                }
                catch { }
            }

            // No claim that anything has been sent or copied when the platform
            // could not provide either. Preserve the file and give its location.
            await NiceDialog.ShowNoticeAsync(host, NiceDialogIcon.Warning,
                Loc.T("Telegram_ManualAttach", path), Loc.T("Telegram_Send"));
        }
    }
}
