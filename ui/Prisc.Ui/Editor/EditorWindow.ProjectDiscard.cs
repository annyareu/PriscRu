using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Interactivity;
using Prisc.Localization;
using Prisc.UI.Helpers;

namespace Prisc.UI;

public partial class EditorWindow
{
    private readonly SessionManager _deleteManager; // injected only for an isolated project/library
    private SessionInfo _deleteOnClose;
    private DateTime _confirmedCreation;
    private bool _deletePromptOpen;

    private void DeleteCurrentProject_Click(object sender, RoutedEventArgs e)
    {
        if (HasEditorCommandKeyboardFocus) _ = RequestProjectDiscardAsync();
    }

    private bool CanDiscardProject(SessionInfo s) =>
        s != null && ReferenceEquals(s, _session) && !s.IsVideo && !s.IsUploadOnly && !s.IsProject
        && s.ActiveUpload == null && s.IsIdle && !_saving && !_copying
        && !drawingCanvas.IsToolDragActive;

    private async Task RequestProjectDiscardAsync()
    {
        if (_deletePromptOpen || _session == null) return;
        _deletePromptOpen = true;
        try {
            var target = _session;
            if (!CanDiscardProject(target)) {
                await NiceDialog.ShowNoticeAsync(this, NiceDialogIcon.Information, UiCorrectionText.T("ProjectDiscardBusy"));
                return;
            }
            var created = target.CreatedUtc;
            if (!await NiceDialog.ShowDialogAsync(this, NiceDialogIcon.Warning, UiCorrectionText.T("ProjectDiscardBody"),
                UiCorrectionText.T("ProjectDiscardQuestion", target.Name), Loc.T("Ui_Delete_e2d0a549"), Loc.T("SettingsExtra_a2892bb0e98b")))
                return;
            if (!ReferenceEquals(target, _session)) return; // the original owner was closed
            if (!CanDiscardProject(target)) {
                await NiceDialog.ShowNoticeAsync(this, NiceDialogIcon.Information, UiCorrectionText.T("ProjectDiscardBusy"));
                return;
            }
            // Waiting is asynchronous. All writes queued before confirmation finish against the
            // original folder. OnClosing checks once more after any external close veto/handler.
            drawingCanvas.Focus();
            drawingCanvas.FlushPendingState();
            Task writer;
            lock (_graphicsWriteLock) writer = _graphicsWriteTask;
            await writer;
            if (!ReferenceEquals(target, _session) || !IsVisible) return;
            _confirmedCreation = created;
            _deleteOnClose = target;
            Close();
        } catch (Exception ex) {
            SentryConfig.CaptureHandled(ex, "editor.project-discard");
            if (IsVisible) await NiceDialog.ShowNoticeAsync(this, NiceDialogIcon.Error, UiCorrectionText.T("ProjectDiscardFailed", ex.Message));
        } finally {
            // A modal can receive the Delete key-up before its owner regains focus.
            _pressedKeys.Remove(Avalonia.Input.Key.Delete);
            _deleteOnClose = null;
            _deletePromptOpen = false;
        }
    }

    private bool CommitProjectDiscard()
    {
        // Called synchronously on the UI thread after all Closing subscribers had a chance to
        // cancel. No yield between the final identity/eligibility check and moving the directory.
        var target = _deleteOnClose;
        string residual = null;
        try {
            bool idle;
            lock (_graphicsWriteLock) idle = _graphicsWriteTask.IsCompletedSuccessfully;
            if (!idle || !CanDiscardProject(target)
                || !(_deleteManager ?? SessionManager.Current).TryDiscardEditorProject(target, _confirmedCreation, out residual)) {
                _ = NiceDialog.ShowNoticeAsync(this, NiceDialogIcon.Information, UiCorrectionText.T("ProjectDiscardUnavailable"));
                return false;
            }
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) {
            SentryConfig.CaptureHandled(ex, "editor.project-discard-move");
            _ = NiceDialog.ShowNoticeAsync(this, NiceDialogIcon.Error, UiCorrectionText.T("ProjectDiscardFailed", ex.Message));
            return false;
        }
        if (residual != null)
            Closed += (_, _) => _ = NiceDialog.ShowNoticeAsync(null, NiceDialogIcon.Warning, UiCorrectionText.T("ProjectDiscardResidual", residual));
        return true;
    }
}
