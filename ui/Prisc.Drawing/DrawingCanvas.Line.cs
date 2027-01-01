using Prisc.Drawing.Tools;

namespace Prisc.Drawing;

public partial class DrawingCanvas
{
    private bool _useContinuousLine;
    internal ToolLine LineTool { get; private set; }

    /// <summary>Separate editor-only creation mode of the ordinary Line tool.</summary>
    public bool UseContinuousLine
    {
        get => _useContinuousLine;
        set
        {
            if (_useContinuousLine == value) return;
            if (Tool == ToolType.Line && !IsOverlayMode && LineTool != null)
            {
                if (LineTool.HasPendingSelection) LineTool.CommitPending(this);
                else if (IsToolDragActive) CancelCurrentOperation(preserveTool: true);
            }
            _useContinuousLine = value;
        }
    }
}
