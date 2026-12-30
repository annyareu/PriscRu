using Prisc.Drawing.Tools;

namespace Prisc.Drawing;

public partial class DrawingCanvas
{
    private bool _usePolygonRegions;
    /// <summary>One form preference shared by the existing region and obscure tools.</summary>
    public bool UsePolygonRegions
    {
        get => _usePolygonRegions;
        set
        {
            if (_usePolygonRegions == value) return;
            if ((Tool is ToolType.Pixelate or ToolType.ImageRegion) &&
                (IsToolDragActive || ImageRegionReady || CurrentTool.Instance.HasPendingSelection))
            {
                if (IsToolDragActive) _skipCancelledRepeatRelease = true;
                CancelCurrentOperation(preserveTool: true);
                if (Tool == ToolType.ImageRegion) SetImageRegion(null, false);
            }
            _usePolygonRegions = value;
        }
    }

    // A close-click can hand a one-shot tool back to Pointer. Its double-click
    // residue must not activate crop (or start another draft) on the same pixel.
    private Avalonia.Point? _polygonClosedAt;
    internal void RememberPolygonCloseClick(Avalonia.Point point) => _polygonClosedAt = point;
    private bool ConsumePolygonCloseResidue(Avalonia.Point point, int clicks)
    {
        var previous = _polygonClosedAt;
        _polygonClosedAt = null;
        return clicks > 1 && previous.HasValue &&
            RegionShape.Distance(point, previous.Value) <= 7 * CanvasUiElementScale.DpiScaleX;
    }

    internal PolygonDraft RegionPolygonPreview { get; private set; }

    internal void SetPolygonPreview(PolygonDraft draft)
    {
        RegionPolygonPreview = draft is { HasPending: true } ? draft : null;
        InvalidateArtwork();
    }
}
