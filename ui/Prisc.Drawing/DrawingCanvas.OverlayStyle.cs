using System;
using System.Reflection;

namespace Prisc.Drawing
{
    public partial class DrawingCanvas
    {
        /// <summary>Apply a toolbar stroke step to every selected unlocked stroke-capable graphic, as a single undo entry. Never change colour, text size or images.</summary>
        public int ApplyOverlaySelectionStrokeWidth(Func<ToolType, double> widthForTool)
        {
            ArgumentNullException.ThrowIfNull(widthForTool);
            if (!IsOverlayMode || _syncingState || SelectedCount == 0)
                return 0;

            int changed = 0;
            // Single-selection canvas bindings normally commit each bound property as a mergeable
            // edit. Suppress that path here so even a multi-selection produces one discrete append.
            _syncingState = true;
            try
            {
                foreach (var graphic in GraphicsList.SelectedItems)
                {
                    var skills = graphic.GetType().GetCustomAttribute<GraphicDescAttribute>()?.Skills ?? Skill.None;
                    if (graphic.Locked || (skills & Skill.Stroke) == Skill.None ||
                        ToolForGraphicType(graphic.GetType()) is not { } tool)
                        continue;
                    var width = widthForTool(tool);
                    if (!double.IsFinite(width) || width <= 0 || graphic.LineWidth == width)
                        continue;
                    graphic.LineWidth = width;
                    changed++;
                }
            }
            finally { _syncingState = false; }
            if (changed > 0)
                AddCommandToHistory(false);
            return changed;
        }
    }
}
