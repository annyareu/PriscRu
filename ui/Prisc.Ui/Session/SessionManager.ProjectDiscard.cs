using System;
using System.IO;
using System.Text.Json;
using Avalonia.Threading;
using Prisc.UI.Preview;

namespace Prisc;

public partial class SessionManager
{
    // Only the calling editor can authorise deletion of an open screenshot session. Under the
    // manager lock allocate a fresh destination below a non-project directory: a single rename
    // removes the project from the active namespace or fails without touching its contents.
    // No user-specified save/import path is ever passed to a filesystem removal API.
    internal bool TryDiscardEditorProject(SessionInfo target, DateTime confirmedCreation, out string residual)
    {
        Dispatcher.UIThread.VerifyAccess();
        residual = null;
        lock (_lock) {
            if (target == null || !Sessions.Contains(target)
                || target.OpenEditor is not { IsVideoEditor: false } || target.IsVideo || target.IsUploadOnly || target.IsProject
                || target.ActiveUpload != null || !target.IsIdle || target.CreatedUtc != confirmedCreation)
                return false;
            var dir = new DirectoryInfo(Path.GetDirectoryName(target.FilePath)!);
            if (!PathEquals(dir.Parent?.FullName, SessionRoot) || !PathEquals(Path.GetFileName(target.FilePath), "session.json")
                || PathEquals(dir.Name, ".discarded") || !dir.Exists || !File.Exists(target.FilePath))
                return false;
            for (var ancestor = dir; ancestor != null; ancestor = ancestor.Parent)
                if ((ancestor.Attributes & FileAttributes.ReparsePoint) != 0) return false;
            static bool OrdinaryTree(DirectoryInfo folder) {
                foreach (var item in folder.EnumerateFileSystemInfos()) {
                    if ((item.Attributes & FileAttributes.ReparsePoint) != 0) return false;
                    if (item is DirectoryInfo child && !OrdinaryTree(child)) return false;
                }
                return true;
            }
            if (!OrdinaryTree(dir)) return false;
            // Do not accept a replacement project written to a reused path during confirmation.
            try {
                using var json = JsonDocument.Parse(File.ReadAllBytes(target.FilePath));
                if (!json.RootElement.TryGetProperty(nameof(SessionInfo.CreatedUtc), out var stamp)
                    || !stamp.TryGetDateTime(out var created) || created != confirmedCreation) return false;
            } catch (JsonException) { return false; }
            var holding = Directory.CreateDirectory(Path.Combine(SessionRoot, ".discarded"));
            if ((holding.Attributes & FileAttributes.ReparsePoint) != 0
                || File.Exists(Path.Combine(holding.FullName, "session.json"))) return false;
            var detached = Path.Combine(holding.FullName, Guid.NewGuid().ToString("N"));
            SessionPreviewEngine.Current.PurgeSession(dir.FullName);
            Directory.Move(dir.FullName, detached);
            Sessions.Remove(target);
            if (ReferenceEquals(LastCreated, target)) LastCreated = null;
            target.Dispose();
            try { DeleteDirectoryWithRetry(detached); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                residual = detached;
                SentryConfig.CaptureHandled(ex, "editor.project-discard-cleanup");
            }
            return true;
        }
    }
}
