using System;
using System.Collections.Generic;
using System.Linq;
using Prisc.Drawing;
using Prisc.Drawing.Graphics;
using Prisc.Config;

namespace Prisc.UI
{
    internal static class OriginalImageLockPolicy
    {
        internal static GraphicImage Find(IEnumerable<GraphicBase> graphics, string originalId) =>
            String.IsNullOrEmpty(originalId) ? null
                : graphics.OfType<GraphicImage>().FirstOrDefault(g => String.Equals(g.Id, originalId, StringComparison.Ordinal));

        // A legacy image session already contains the originally opened desktop.png (or imported
        // source written there). Do not ever select the first image merely by its position, which
        // may now be a pasted fragment. New sessions persist the exact stable identity.
        internal static GraphicImage FindLegacy(IEnumerable<GraphicBase> graphics, string originalPath)
        {
            if (String.IsNullOrWhiteSpace(originalPath))
                return null;
            return graphics.OfType<GraphicImage>().FirstOrDefault(g => SamePath(g.BitmapFilePath, originalPath));
        }

        private static bool SamePath(string first, string second)
        {
            if (String.IsNullOrEmpty(first))
                return false;
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            try {
                return String.Equals(System.IO.Path.GetFullPath(first), System.IO.Path.GetFullPath(second), comparison);
            } catch {
                return String.Equals(first, second, comparison);
            }
        }

        internal static bool RememberPreference(SettingsEditor settings, string originalId, GraphicBase graphic, bool locked)
        {
            if (graphic is not GraphicImage || String.IsNullOrEmpty(originalId)
                || !String.Equals(graphic.Id, originalId, StringComparison.Ordinal)
                || settings.LockOriginalImage == locked)
                return false;
            settings.LockOriginalImage = locked;
            return true;
        }

        // The toolbar is a thin route to the same selection/layer commands. With no
        // selection, the captured/imported original is still directly accessible.
        internal static void ToggleSelectionOrOriginal(DrawingCanvas canvas, GraphicImage original)
        {
            if (canvas.IsToolDragActive || canvas.IsTextEditing)
                return;
            if (canvas.SelectedCount > 0)
                canvas.SetSelectionLocked(canvas.GraphicsList.SelectedItems.Any(g => !g.Locked));
            else if (original != null)
                canvas.ToggleLocked(original);
        }

        // A clipboard graphic retains its source ID. If the original is presently deleted,
        // GraphicCollection's collision guard alone cannot prevent a pasted clone from stealing
        // the reserved identity (and therefore the shared preference).
        internal static void ReserveIdentityForPaste(IEnumerable<GraphicBase> graphics, string originalId)
        {
            if (String.IsNullOrEmpty(originalId))
                return;
            foreach (var graphic in graphics)
                if (String.Equals(graphic.Id, originalId, StringComparison.Ordinal))
                    graphic.Id = Guid.NewGuid().ToString();
        }
    }
}
