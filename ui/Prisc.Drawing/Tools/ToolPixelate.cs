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
