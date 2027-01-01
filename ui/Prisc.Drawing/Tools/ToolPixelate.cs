using System;
using System.Linq;
using Avalonia;
using Prisc.Drawing.Graphics;

namespace Prisc.Drawing.Tools
{
    internal class ToolPixelate : ToolSelection
    {
        public ToolPixelate() : base(() => CursorResources.Obscure)
        {
        }

        protected override void MakeSelection(DrawingCanvas canvas, RegionShape selectedArea)
        {
            if (canvas.IsOverlayMode)
            {
                if (canvas.AllowMirrorBlur && selectedArea.Bounds.Width >= 2 && selectedArea.Bounds.Height >= 2)
                {
                    canvas.GraphicsList.Add(new GraphicMirrorBlurRegion(selectedArea.Bounds));
                    canvas.AddCommandToHistory(false);
                }
                return;
            }
            var images = canvas.GraphicsList.OfType<GraphicImage>().ToArray();
            if (images.Any())
            {
                var id = Guid.NewGuid().ToString();
                foreach (var g in images)
                {
                    g.AddObscuredArea(selectedArea, canvas.BlurRadius, canvas.ObscureMode, id, canvas.BlurFeatherPercent);
                }

                canvas.AddCommandToHistory(false);
            }
        }
    }
}
