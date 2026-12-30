using System;
using System.Reflection;
using Avalonia.Media;
using Prisc.Config;
using Prisc.Drawing.Graphics;

namespace Prisc.Drawing
{
    public partial class DrawingCanvas
    {
        private bool _overlayHybridGeometrySelection;

        /// <summary>Opt-in from the overlay's locked S button. The geometry tool can
        /// delegate an existing-shape gesture to Pointer without leaving the tool.</summary>
        public bool OverlayHybridGeometrySelection
        {
            get => _overlayHybridGeometrySelection;
            set
            {
                if (_overlayHybridGeometrySelection == value)
                    return;
                _overlayHybridGeometrySelection = value;
                SetHoveredGraphic(null);
                RefreshToolCursor();
            }
        }

        /// <summary>The overlay session owns the green lock; this also identifies canceled
        /// temporary Pointer gestures, where a physical release may outlive that tool.</summary>
        public bool OverlaySelectionLockActive { get; set; }

        /// <summary>Ctrl was held at the start of this locked overlay press. It remains
        /// additive across modifier changes until its pointer gesture finishes.</summary>
        public bool OverlayControlSelectionGesture { get; set; }

        /// <summary>Apply a toolbar stroke step to every selected unlocked stroke-capable graphic, as a single undo entry. Never change colour, text size or images.</summary>
        public int ApplyOverlaySelectionStrokeWidth(Func<ToolType, double> widthForTool)
        {
            ArgumentNullException.ThrowIfNull(widthForTool);
            return ApplyOverlaySelectionStyle(Skill.Stroke, (graphic, tool) =>
            {
                var width = widthForTool(tool);
                if (!double.IsFinite(width) || width <= 0 || graphic.LineWidth == width)
                    return false;
                graphic.LineWidth = width;
                return true;
            });
        }

        /// <summary>Apply a palette colour to the selected objects' own ink, as one undo
        /// step, following exactly the colour property used by the normal property bar.</summary>
        public int ApplyOverlaySelectionColor(Color color) =>
            ApplyOverlaySelectionStyle(Skill.Color, (graphic, _) =>
            {
                if (graphic is GraphicText text && graphic.ColorPropertyName == nameof(GraphicText.Foreground))
                {
                    if (text.Foreground == color)
                        return false;
                    text.Foreground = color;
                    return true;
                }

                // A solid brush is still opaque, regardless of the alpha in the palette.
                var ink = graphic is GraphicBrush { InkStyle: BrushInkStyle.Solid } and not GraphicHighlighter
                    ? Color.FromRgb(color.R, color.G, color.B) : color;
                if (graphic.ObjectColor == ink)
                    return false;
                graphic.ObjectColor = ink;
                return true;
            });

        /// <summary>The overlay size dots mean stroke width for ink and font size for text.
        /// Use one transaction even for a mixed selection, with no change to unrelated style.</summary>
        public int ApplyOverlaySelectionSize(Func<ToolType, double> widthForTool, Func<ToolType, double> fontSizeForTool)
        {
            ArgumentNullException.ThrowIfNull(widthForTool);
            ArgumentNullException.ThrowIfNull(fontSizeForTool);
            return ApplyOverlaySelectionStyle(Skill.Stroke | Skill.Font, (graphic, tool) =>
            {
                if (graphic is GraphicText text && graphic is not GraphicStickyNote)
                {
                    var size = fontSizeForTool(tool);
                    if (!double.IsFinite(size) || size <= 0 || text.FontSize == size || text.Editing) return false;
                    text.FontSize = size;
                    return true;
                }
                var skills = graphic.GetType().GetCustomAttribute<GraphicDescAttribute>()?.Skills ?? Skill.None;
                if (!skills.HasFlag(Skill.Stroke)) return false;
                var width = widthForTool(tool);
                if (!double.IsFinite(width) || width <= 0 || graphic.LineWidth == width) return false;
                graphic.LineWidth = width;
                return true;
            });
        }

        public int ApplyOverlaySelectionArrowHead(ArrowHeadStyle style) => Enum.IsDefined(style)
            ? ApplyOverlaySelectionStyle(Skill.ArrowHead, (graphic, _) =>
            {
                if (graphic is not GraphicArrow arrow || arrow.HeadStyle == style) return false;
                arrow.HeadStyle = style;
                return true;
            }) : 0;

        public int ApplyOverlaySelectionArrowHeadSize(double percent)
        {
            percent = ArrowHeadSizing.Normalize(percent);
            return ApplyOverlaySelectionStyle(Skill.ArrowHeadSize, (graphic, _) =>
            {
                if (graphic is not GraphicArrow arrow || arrow.HeadSizePercent == percent) return false;
                arrow.HeadSizePercent = percent;
                return true;
            });
        }

        private int ApplyOverlaySelectionStyle(Skill required, Func<GraphicBase, ToolType, bool> change)
        {
            if (!IsOverlayMode || _syncingState || IsToolDragActive || IsMouseCaptured ||
                SelectedCount == 0)
                return 0;

            int changed = 0;
            // Do not turn a single selected binding into an additional mergeable edit.
            // Every changed member of this canvas is one discrete undo entry.
            _syncingState = true;
            try
            {
                foreach (var graphic in GraphicsList.SelectedItems)
                {
                    var skills = graphic.GetType().GetCustomAttribute<GraphicDescAttribute>()?.Skills ?? Skill.None;
                    if (graphic.Locked || graphic.Hidden || (skills & required) == Skill.None ||
                        graphic is GraphicFilledRectangle { IsRegionCover: true } ||
                        ToolForGraphicType(graphic.GetType()) is not { } tool)
                        continue;
                    if (change(graphic, tool))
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
