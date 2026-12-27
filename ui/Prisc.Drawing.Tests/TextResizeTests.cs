using System;
using System.Text;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Prisc.Drawing.Graphics;
using Prisc.Drawing.Tools;
using Xunit;

namespace Prisc.Drawing.Tests
{
    public class TextResizeTests
    {
        private static readonly DpiScale Dpi = new(1, 1);

        private static GraphicText Make(string body = "First word second word third word fourth word") =>
            new GraphicText(Colors.Transparent, 2, new Point(100, 100), 0, body);

        private static PointerState State(Point p, IPointer pointer, bool left = true) =>
            new PointerState(p, KeyModifiers.None, left, false, false, pointer, 0, null);

        [AvaloniaFact]
        public void PlainText_SideDragWrapsText_AndUndoRedoRestoresSize()
        {
            var text = Make();
            var canvas = new DrawingCanvas { Tool = ToolType.None };
            canvas.GraphicsList.Add(text);
            canvas.AddCommandToHistory(false);
            canvas.Tool = ToolType.Pointer;
            text.IsSelected = true;

            var originalHeight = text.Bottom - text.Top;
            var grab = text.GetHandle(2, Dpi);
            var to = new Point(text.Left + 70, grab.Y);
            var mouse = new Pointer(1, PointerType.Mouse, true);
            Assert.Same(text, canvas.ToolPointer.MakeHitTest(canvas, grab, out var hit));
            Assert.Equal(2, hit);

            canvas.ToolPointer.OnMouseDown(canvas, State(grab, mouse), 1);
            canvas.ToolPointer.OnMouseMove(canvas, State(to, mouse));
            canvas.ToolPointer.OnMouseUp(canvas, State(to, mouse, false));

            Assert.Equal(70, text.Right - text.Left, 6);
            Assert.Equal(70 - GraphicText.PlainTextPadding * 2, text.WrapWidth, 6);
            Assert.True(text.Bottom - text.Top > originalHeight);
            Assert.Equal("First word second word third word fourth word", text.Body);

            canvas.Undo();
            var undone = Assert.IsType<GraphicText>(Assert.Single(canvas.GraphicsList));
            Assert.Equal(0, undone.WrapWidth);
            canvas.Redo();
            var redone = Assert.IsType<GraphicText>(Assert.Single(canvas.GraphicsList));
            Assert.Equal(70, redone.Right - redone.Left, 6);
            Assert.Equal(62, redone.WrapWidth, 6);
        }

        [AvaloniaFact]
        public void PlainText_LeftHandleKeepsOppositeRotatedTopCorner_AndDoesNotFlip()
        {
            var text = Make();
            text.Angle = 37;
            var anchor = text.ApplyRotation(new Point(text.Right, text.Top));
            var grab = text.GetHandle(3, Dpi);
            var target = text.ApplyRotation(new Point(text.Right - 80, grab.Y));
            text.MoveHandleTo(target, 3);

            var after = text.ApplyRotation(new Point(text.Right, text.Top));
            Assert.Equal(anchor.X, after.X, 6);
            Assert.Equal(anchor.Y, after.Y, 6);
            Assert.Equal(80, text.Right - text.Left, 6);

            // Crossing the opposite edge clamps the text width instead of flipping it.
            grab = text.GetHandle(3, Dpi);
            target = text.ApplyRotation(new Point(text.Right + 100, grab.Y));
            text.MoveHandleTo(target, 3);
            Assert.Equal(24, text.WrapWidth, 6);
            Assert.True(text.Right > text.Left);
        }

        [AvaloniaFact]
        public void PlainText_ManualWidthSurvivesFontFillAndSerialization_OldFilesStayAuto()
        {
            var text = Make(new string('W', 100));
            text.WrapWidth = 80;
            var height = text.Bottom - text.Top;
            text.FontSize *= 2;
            Assert.True(text.Bottom - text.Top > height);
            text.ObjectColor = Colors.LightYellow;
            Assert.Equal(80 + GraphicText.TextPadding * 2, text.Right - text.Left, 6);

            var bytes = GraphicsSerializer.SerializeToUtf8Bytes(new GraphicBase[] { text });
            var loaded = Assert.IsType<GraphicText>(Assert.Single(GraphicsSerializer.DeserializeFromUtf8Bytes(bytes)));
            Assert.Equal(text.Body, loaded.Body);
            Assert.Equal(80, loaded.WrapWidth);
            Assert.Equal(text.UnrotatedBounds, loaded.UnrotatedBounds);

            // No width in documents saved before the fork. Re-normalizing such a text uses
            // the old content-based size rather than a new fixed wrap width.
            var json = JsonNode.Parse(bytes)!.AsArray();
            Assert.True(json[0]!.AsObject().Remove("wrapWidth"));
            var old = Assert.IsType<GraphicText>(Assert.Single(
                GraphicsSerializer.DeserializeFromUtf8Bytes(Encoding.UTF8.GetBytes(json.ToJsonString()))));
            Assert.Equal(0, old.WrapWidth);
            old.Normalize();
            Assert.True(old.Right - old.Left > loaded.Right - loaded.Left);
        }

        [AvaloniaFact]
        public void StickyNote_SideHandleScalesSquareAndFont_NotWrapWidth()
        {
            var note = new GraphicStickyNote(Colors.LightYellow, new Point(200, 200), 1, 0, null, "Hi");
            var grab = note.GetHandle(2, Dpi);
            note.MoveHandleTo(new Point(note.Left + 324, grab.Y), 2);

            Assert.Equal(2, note.Scale);
            Assert.Equal(324, note.Right - note.Left, 6);
            Assert.Equal(324, note.Bottom - note.Top, 6);
            Assert.Equal(54, note.FittedFontSize);
            Assert.Equal(0, note.WrapWidth);
        }
    }
}
