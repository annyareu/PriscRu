using System;
using System.IO;
using System.Linq;
using Avalonia;
using Prisc.Config;
using Prisc.Drawing;
using Prisc.Drawing.Graphics;
using Prisc.UI;
using Xunit;

namespace Prisc.Ui.Tests;

public sealed class ObscureClipboardTests
{
    [Fact]
    public void EditableImagePasteRemapsEffectIdsWithoutSplittingAnOperationOrChangingItsStyle()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(dir.FullName, "image.png");
            File.WriteAllBytes(path, new byte[] { 1 }); // clipboard reader verifies reference existence only
            var shared = new GraphicImage.ObscuredShape(new Point(1,1), new Point(7,1),
                new Point(7,7), new Point(1,7), 12, ObscureMode.Blur, "shared", true);
            var first = new GraphicImage(path, new Size(10,10)) { ObscuredShapes = new[] { shared } };
            var second = new GraphicImage(path, new Size(10,10)) { ObscuredShapes = new[] { shared } };
            var bytes = GraphicsSerializer.SerializeToUtf8Bytes(new GraphicBase[] { first, second });
            var pasted = EditorWindow.ReadClipboardGraphics(bytes).OfType<GraphicImage>().ToArray();
            Assert.Equal(2, pasted.Length);
            var a = Assert.Single(pasted[0].ObscuredShapes);
            var b = Assert.Single(pasted[1].ObscuredShapes);
            Assert.NotEqual(shared.OperationId, a.OperationId);
            Assert.Equal(a.OperationId, b.OperationId);
            Assert.Equal(shared, a with { OperationId = shared.OperationId });
            Assert.Equal(shared, first.ObscuredShapes[0]);
            var again = (GraphicImage)EditorWindow.ReadClipboardGraphics(bytes)[0];
            Assert.NotEqual(a.OperationId, again.ObscuredShapes[0].OperationId);
        }
        finally { dir.Delete(true); }
    }
}
