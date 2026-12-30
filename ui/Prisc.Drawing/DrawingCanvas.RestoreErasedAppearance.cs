using Prisc.Drawing.Graphics;

namespace Prisc.Drawing;

// Optional local-mask operation; UI placement and wording can be chosen independently.
// This is the model operation behind "discard erasing / restore the original appearance".
public enum RestoreErasedAppearanceBlock
{
    None, SelectOneObject, ActiveEdit, Locked, Hidden, Unsupported, NoErasure
}

public partial class DrawingCanvas
{
    public RestoreErasedAppearanceBlock CheckRestoreErasedAppearance()
    {
        if (IsToolDragActive || IsTextEditing || ImageRegionReady || IsCropOpen() || _syncingState)
            return RestoreErasedAppearanceBlock.ActiveEdit;
        var selected = GraphicsList.SelectedItems;
        if (selected.Length != 1 || !GraphicsList.Contains(selected[0]))
            return RestoreErasedAppearanceBlock.SelectOneObject;
        var target = selected[0];
        if (target.Locked) return RestoreErasedAppearanceBlock.Locked;
        if (target.Hidden) return RestoreErasedAppearanceBlock.Hidden;
        // The allow-list is shared with the real local mask renderer. v9 excludes source
        // bitmaps; optional R076 extends Supports to text/other overlays and continues to
        // exclude its original-session base image. No bypass for unsupported / redaction handles.
        if (!EraseMask.Supports(target)) return RestoreErasedAppearanceBlock.Unsupported;
        if (!target.HasEraseMask) return RestoreErasedAppearanceBlock.NoErasure;
        return RestoreErasedAppearanceBlock.None;
    }

    /// <summary>Remove only the selected object’s local erase mask, restoring its intact
    /// geometry in the current pose/style. The object, its id, layer order, selection and
    /// all other document records remain; one undo restores the former holes.</summary>
    public RestoreErasedAppearanceBlock RestoreErasedAppearance()
    {
        var blocked = CheckRestoreErasedAppearance();
        if (blocked != RestoreErasedAppearanceBlock.None) return blocked;
        var target = GraphicsList.SelectedItems[0];
        target.EraseStrokes = null;
        AddCommandToHistory(false);
        GraphicsList.RequestValidation();
        RequeryCommands();
        return RestoreErasedAppearanceBlock.None;
    }
}
