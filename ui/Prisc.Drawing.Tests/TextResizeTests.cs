using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Prisc.Drawing.Graphics;
using Prisc.Drawing.Rendering;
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
            var originalFont = text.FontSize;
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
            Assert.Equal(originalFont, text.FontSize);
            Assert.Equal("First word second word third word fourth word", text.Body);

            canvas.Undo();
            var undone = Assert.IsType<GraphicText>(Assert.Single(canvas.GraphicsList));
            Assert.Equal(0, undone.WrapWidth);
            canvas.Redo();
            var redone = Assert.IsType<GraphicText>(Assert.Single(canvas.GraphicsList));
            Assert.Equal(70, redone.Right - redone.Left, 6);
            Assert.Equal(62, redone.WrapWidth, 6);
        }

        private static DrawingCanvas SelectInPointer(GraphicText text)
        {
            var canvas = new DrawingCanvas { Tool = ToolType.None };
            canvas.GraphicsList.Add(text);
            canvas.AddCommandToHistory(false);
            canvas.Tool = ToolType.Pointer;
            text.IsSelected = true;
            _ = canvas.GraphicsList.SelectedItems; // force real property-bar binding
            return canvas;
        }

        private static Point Corner(GraphicText text, int handle) => text.ApplyRotation(text.GetHandle(handle, Dpi));
        private static int Opposite(int handle) => handle switch { 4 => 6, 5 => 7, 6 => 4, 7 => 5, _ => throw new ArgumentOutOfRangeException() };

        private static void EqualPoint(Point expected, Point actual)
        {
            Assert.Equal(expected.X, actual.X, 6);
            Assert.Equal(expected.Y, actual.Y, 6);
        }

        [AvaloniaTheory]
        [InlineData(4, 0)]
        [InlineData(5, 37)]
        [InlineData(6, -25)]
        [InlineData(7, 110)]
        public void PlainText_AllFourCornersScaleFrameFontAndPadding_ThroughPointer(int handle, double angle)
        {
            var text = Make("Short first line\nShort second line");
            text.WrapWidth = 180;
            text.Angle = angle;
            var canvas = SelectInPointer(text);
            var beforeFont = text.FontSize;
            var beforeWidth = text.Right - text.Left;
            var beforeHeight = text.Bottom - text.Top;
            var anchor = Corner(text, Opposite(handle));
            var grab = Corner(text, handle);
            var diagonal = grab - anchor;
            var target = anchor + diagonal * 2;
            var mouse = new Pointer(1, PointerType.Mouse, true);

            Assert.Equal(7, text.HandleCount);
            Assert.Same(text, canvas.ToolPointer.MakeHitTest(canvas, grab, out var hit));
            Assert.Equal(handle, hit);
            canvas.ToolPointer.OnMouseMove(canvas, State(grab, mouse, false));
            Assert.Same(text.GetHandleCursor(handle), canvas.Cursor);
            int appended = 0;
            canvas.HistoryAppended += (_, _) => appended++;
            canvas.ToolPointer.OnMouseDown(canvas, State(grab, mouse), 1);
            canvas.ToolPointer.OnMouseMove(canvas, State(anchor + diagonal * 1.5, mouse));
            canvas.ToolPointer.OnMouseMove(canvas, State(target, mouse));
            canvas.ToolPointer.OnMouseMove(canvas, State(target, mouse)); // repeated event cannot drift
            canvas.ToolPointer.OnMouseUp(canvas, State(target, mouse, false));

            Assert.Equal(1, appended);
            Assert.Equal(beforeFont * 2, text.FontSize, 6);
            Assert.Equal(360, text.WrapWidth, 6);
            Assert.Equal(GraphicText.PlainTextPadding * 2, text.Padding, 6);
            Assert.Equal(beforeWidth * 2, text.Right - text.Left, 6);
            // FormattedText's hinted line metrics may round by a device pixel; wrapping and font
            // are exactly proportional and the same two lines remain visible.
            Assert.InRange(text.Bottom - text.Top, beforeHeight * 2 - 2, beforeHeight * 2 + 2);
            EqualPoint(anchor, Corner(text, Opposite(handle)));
            Assert.Equal(angle, text.Angle, 6);

            var bytes = GraphicsSerializer.SerializeToUtf8Bytes(new GraphicBase[] { text });
            var loaded = Assert.IsType<GraphicText>(Assert.Single(GraphicsSerializer.DeserializeFromUtf8Bytes(bytes)));
            Assert.Equal(text.Body, loaded.Body);
            Assert.Equal(text.FontSize, loaded.FontSize, 6);
            Assert.Equal(text.Padding, loaded.Padding, 6);
            Assert.Equal(text.WrapWidth, loaded.WrapWidth, 6);
            loaded.Normalize();
            EqualPoint(anchor, Corner(loaded, Opposite(handle)));

            canvas.Undo();
            var undone = Assert.IsType<GraphicText>(Assert.Single(canvas.GraphicsList));
            Assert.Equal(beforeFont, undone.FontSize);
            Assert.Equal(180, undone.WrapWidth);
            Assert.Equal(GraphicText.PlainTextPadding, undone.Padding);
            EqualPoint(grab, Corner(undone, handle));
            canvas.Redo();
            var redone = Assert.IsType<GraphicText>(Assert.Single(canvas.GraphicsList));
            Assert.Equal(beforeFont * 2, redone.FontSize, 6);
            Assert.Equal(360, redone.WrapWidth, 6);
            EqualPoint(anchor, Corner(redone, Opposite(handle)));
        }

        [AvaloniaFact]
        public void PlainText_ClampAndReverseInSameDrag_AutoTextDoesNotAcquireWrapWidth()
        {
            var text = Make("Hi");
            var canvas = SelectInPointer(text);
            var mouse = new Pointer(1, PointerType.Mouse, true);
            var startFont = text.FontSize;
            var anchor = Corner(text, 4);
            var grab = Corner(text, 6);
            var diagonal = grab - anchor;
            canvas.ToolPointer.OnMouseDown(canvas, State(grab, mouse), 1);
            canvas.ToolPointer.OnMouseMove(canvas, State(anchor - diagonal, mouse));
            Assert.Equal(GraphicText.MinCornerFontSize, text.FontSize, 6);
            Assert.True(text.Right > text.Left && text.Bottom > text.Top);
            EqualPoint(anchor, Corner(text, 4));
            canvas.ToolPointer.OnMouseMove(canvas, State(anchor + diagonal * 100, mouse));
            Assert.Equal(GraphicText.MaxCornerFontSize, text.FontSize, 6);
            EqualPoint(anchor, Corner(text, 4));
            canvas.ToolPointer.OnMouseMove(canvas, State(grab, mouse));
            canvas.ToolPointer.OnMouseUp(canvas, State(grab, mouse, false));
            Assert.Equal(startFont, text.FontSize, 6);
            Assert.Equal(GraphicText.PlainTextPadding, text.Padding, 6);
            Assert.Equal(0, text.WrapWidth);
            EqualPoint(grab, Corner(text, 6));
        }

        [AvaloniaFact]
        public void PlainText_AtHighDpiAllCornerCentersAreHittableEvenForSmallText()
        {
            var text = Make("Hi");
            text.FontSize = 8;
            text.IsSelected = true;
            var dpi = new DpiScale(2, 2);
            for (int handle = 4; handle <= 7; handle++)
                Assert.Equal(handle, text.MakeHitTest(text.ApplyRotation(text.GetHandle(handle, dpi)), dpi));
        }

        [AvaloniaFact]
        public void FilledText_GrabOffsetAndWrapLimitPreserveOneScaleFactor()
        {
            var text = new GraphicText(Colors.LightYellow, 2, new Point(100, 100), 0, "AB CD")
            {
                WrapWidth = 36,
                FontSize = 18,
            };
            text.Angle = 19;
            var canvas = SelectInPointer(text);
            var mouse = new Pointer(1, PointerType.Mouse, true);
            var anchor = Corner(text, 4);
            var grab = Corner(text, 6);
            var diagonal = grab - anchor;
            var offset = new Vector(2, 2);
            var pressed = grab + offset;
            Assert.Equal(6, text.MakeHitTest(pressed, Dpi));
            canvas.ToolPointer.OnMouseDown(canvas, State(pressed, mouse), 1);
            canvas.ToolPointer.OnMouseMove(canvas, State(pressed, mouse));
            Assert.Equal(18, text.FontSize, 6); // no jump from the noncenter press
            EqualPoint(grab, Corner(text, 6));
            // Width minimum is reached before the font minimum; BOTH still scale by 2/3.
            canvas.ToolPointer.OnMouseMove(canvas, State(anchor - diagonal + offset, mouse));
            Assert.Equal(24, text.WrapWidth, 6);
            Assert.Equal(12, text.FontSize, 6);
            Assert.Equal(10, text.Padding, 6);
            EqualPoint(anchor, Corner(text, 4));
            canvas.ToolPointer.OnMouseMove(canvas, State(anchor + diagonal * 1.5 + offset, mouse));
            canvas.ToolPointer.OnMouseUp(canvas, State(anchor + diagonal * 1.5 + offset, mouse, false));
            Assert.Equal(54, text.WrapWidth, 6);
            Assert.Equal(27, text.FontSize, 6);
            Assert.Equal(22.5, text.Padding, 6);
            EqualPoint(anchor, Corner(text, 4));
        }

        [AvaloniaFact]
        public void PlainText_RealScreenRenderShowsEveryCornerTracker_AtHighDpi()
        {
            var text = Make("Short first line\nShort second line");
            text.WrapWidth = 180;
            var dpi = new DpiScale(2, 2);
            const int width = 400, height = 300;
            var options = new SceneRenderOptions(dpi, true, default, null, Colors.Transparent, new Rect(0, 0, width, height));
            byte[] Render(bool selected)
            {
                text.IsSelected = selected;
                var visual = new SceneVisual(width, height, new GraphicBase[] { text }, in options);
                visual.Measure(new Size(width, height));
                visual.Arrange(new Rect(0, 0, width, height));
                using var bitmap = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
                bitmap.Render(visual);
                return ReadPixels(bitmap);
            }
            var without = Render(false);
            var with = Render(true);
            for (int handle = 4; handle <= 7; handle++)
            {
                var corner = text.GetHandle(handle, dpi);
                // Outside the rectangle and glyphs; inside the colored corner circle.
                var x = (int)Math.Round(corner.X + (handle is 4 or 7 ? -4 : 4));
                var y = (int)Math.Round(corner.Y + (handle is 4 or 5 ? -4 : 4));
                var alphaIndex = (y * width + x) * 4 + 3;
                Assert.Equal(0, without[alphaIndex]);
                Assert.True(with[alphaIndex] > 127, $"corner {handle} was not rendered");
                Assert.Equal(handle, text.MakeHitTest(corner, dpi));
            }
        }

        private static byte[] ReadPixels(Bitmap bitmap)
        {
            var size = bitmap.PixelSize;
            var pixels = new byte[size.Width * size.Height * 4];
            var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
            try
            {
                bitmap.CopyPixels(new PixelRect(size), handle.AddrOfPinnedObject(), pixels.Length, size.Width * 4);
            }
            finally { handle.Free(); }
            return pixels;
        }

        private static int InkPixels(Bitmap bitmap)
        {
            var pixels = ReadPixels(bitmap);
            int count = 0;
            for (int i = 3; i < pixels.Length; i += 4)
                if (pixels[i] > 127) count++;
            return count;
        }

        [AvaloniaFact]
        public void PlainText_CornerDragEnlargesActualExportedGlyphs_StillEditable()
        {
            var text = Make("Editable text");
            var canvas = SelectInPointer(text);
            using var before = canvas.GraphicsList.DrawGraphicsToBitmap(null);
            var anchor = Corner(text, 4);
            var grab = Corner(text, 6);
            var mouse = new Pointer(1, PointerType.Mouse, true);
            var target = anchor + (grab - anchor) * 2;
            canvas.ToolPointer.OnMouseDown(canvas, State(grab, mouse), 1);
            canvas.ToolPointer.OnMouseMove(canvas, State(target, mouse));
            canvas.ToolPointer.OnMouseUp(canvas, State(target, mouse, false));
            using var after = canvas.GraphicsList.DrawGraphicsToBitmap(null);
            Assert.True(InkPixels(before) > 0);
            Assert.True(InkPixels(after) > InkPixels(before) * 2);
            Assert.True(after.PixelSize.Width > before.PixelSize.Width * 1.8);
            Assert.True(after.PixelSize.Height > before.PixelSize.Height * 1.8);
            text.Body = "Still editable";
            Assert.Equal("Still editable", text.Body);
            Assert.Equal(24, text.FontSize, 6);
        }

        [AvaloniaFact]
        public void StickyNote_CornerDragScalesSquareAndFittedFont_RotatedAnchorAndSingleUndo()
        {
            var note = new GraphicStickyNote(Colors.LightYellow, new Point(200, 200), 1, 0, null, "Hi");
            note.Angle = 27;
            var canvas = SelectInPointer(note);
            var beforeFont = note.FittedFontSize;
            var anchor = Corner(note, 5);
            var grab = Corner(note, 7);
            var mouse = new Pointer(1, PointerType.Mouse, true);
            var target = anchor + (grab - anchor) * 2;
            int appended = 0;
            canvas.HistoryAppended += (_, _) => appended++;
            Assert.Equal(7, note.MakeHitTest(grab, Dpi));
            canvas.ToolPointer.OnMouseDown(canvas, State(grab, mouse), 1);
            canvas.ToolPointer.OnMouseMove(canvas, State(anchor + (grab - anchor) * 1.5, mouse));
            canvas.ToolPointer.OnMouseMove(canvas, State(target, mouse));
            canvas.ToolPointer.OnMouseUp(canvas, State(target, mouse, false));
            Assert.Equal(2, note.Scale);
            Assert.Equal(324, note.Right - note.Left, 6);
            Assert.Equal(324, note.Bottom - note.Top, 6);
            Assert.Equal(beforeFont * 2, note.FittedFontSize);
            Assert.Equal(1, appended);
            EqualPoint(anchor, Corner(note, 5));
            canvas.Undo();
            Assert.Equal(1, Assert.IsType<GraphicStickyNote>(Assert.Single(canvas.GraphicsList)).Scale);
            canvas.Redo();
            Assert.Equal(2, Assert.IsType<GraphicStickyNote>(Assert.Single(canvas.GraphicsList)).Scale);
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
            Assert.True(json[0]!.AsObject().Remove("paddingScale"));
            var old = Assert.IsType<GraphicText>(Assert.Single(
                GraphicsSerializer.DeserializeFromUtf8Bytes(Encoding.UTF8.GetBytes(json.ToJsonString()))));
            Assert.Equal(0, old.WrapWidth);
            Assert.Equal(GraphicText.TextPadding, old.Padding);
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
