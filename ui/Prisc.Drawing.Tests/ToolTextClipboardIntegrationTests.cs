using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Prisc.Config;
using Prisc.Drawing.Graphics;
using Prisc.Drawing.Tools;
using Xunit;

namespace Prisc.Drawing.Tests
{
    // Do not substitute TextBox.Text assignment, Paste() calls or stand-alone text controls.
    // The test starts from the actual canvas hit surface, exercises the routed keyboard/clipboard
    // input on the ToolText-created editor, commits via Enter, and renders the resulting annotation.
    public class ToolTextClipboardIntegrationTests
    {
        private static IPointer BeginPointer(Window window, DrawingCanvas canvas, Point point)
        {
            var surface = canvas.Children[0];
            Point rootPoint = canvas.TranslatePoint(point, window) ?? point;
            var pointer = new Pointer(42, PointerType.Mouse, true);
            surface.RaiseEvent(new PointerPressedEventArgs(surface, pointer, window, rootPoint, 0,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed),
                KeyModifiers.None, 1));
            return pointer;
        }

        private static void MovePointer(Window window, DrawingCanvas canvas, IPointer pointer, Point point)
        {
            var surface = canvas.Children[0];
            Point rootPoint = canvas.TranslatePoint(point, window) ?? point;
            surface.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, surface, pointer, window, rootPoint, 0,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other), KeyModifiers.None));
        }

        private static void ReleasePointer(Window window, DrawingCanvas canvas, IPointer pointer, Point point)
        {
            var surface = canvas.Children[0];
            Point rootPoint = canvas.TranslatePoint(point, window) ?? point;
            surface.RaiseEvent(new PointerReleasedEventArgs(surface, pointer, window, rootPoint, 0,
                new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased),
                KeyModifiers.None, MouseButton.Left));
            Dispatcher.UIThread.RunJobs();
        }

        private static void ClickCanvas(Window window, DrawingCanvas canvas, Point point)
            => ReleasePointer(window, canvas, BeginPointer(window, canvas, point), point);

        private static void Press(Window window, Key key, RawInputModifiers modifiers, PhysicalKey physicalKey, string symbol)
        {
            window.KeyPress(key, modifiers, physicalKey, symbol);
            window.KeyRelease(key, modifiers, physicalKey, symbol);
            Dispatcher.UIThread.RunJobs();
        }

        private static async Task Paste(Window window, string content, string keySymbol)
        {
            await window.Clipboard.SetTextAsync(content).ConfigureAwait(true);
            Press(window, Key.V, RawInputModifiers.Control, PhysicalKey.V, keySymbol);
            await Task.Yield();
            Dispatcher.UIThread.RunJobs();
        }

        private static byte[] GetPixels(Bitmap bmp)
        {
            var pixels = new byte[bmp.PixelSize.Width * bmp.PixelSize.Height * 4];
            var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
            try
            {
                bmp.CopyPixels(new PixelRect(bmp.PixelSize), handle.AddrOfPinnedObject(),
                    pixels.Length, bmp.PixelSize.Width * 4);
                return pixels;
            }
            finally
            {
                handle.Free();
            }
        }

        private static int VisibleLines(Window window, TextBox box)
        {
            window.UpdateLayout();
            return box.GetVisualDescendants().OfType<TextPresenter>().Single().TextLayout.TextLines.Count;
        }

        private static void EqualPoint(Point actual, Point expected, double tolerance = 1)
        {
            Assert.InRange(Math.Abs(actual.X - expected.X), 0, tolerance);
            Assert.InRange(Math.Abs(actual.Y - expected.Y), 0, tolerance);
        }

        [AvaloniaTheory]
        [InlineData(TextDraftHintPlacement.Above, false, 1)]
        [InlineData(TextDraftHintPlacement.Inside, true, 1)]
        [InlineData(TextDraftHintPlacement.Off, false, 1)]
        [InlineData(TextDraftHintPlacement.Above, false, 0.5)]
        [InlineData(TextDraftHintPlacement.Above, false, 2)]
        public void ClickAnchorsLeftEdgeMidpoint_AndLiveTextExpandsRight(TextDraftHintPlacement placement, bool autoFill,double zoom)
        {
            var previous = SettingsRoot.Current;
            SettingsRoot.Current = new SettingsRoot();
            SettingsRoot.Current.Editor.TextDraftHintPlacement = placement;
            var canvas = new DrawingCanvas { Tool = ToolType.Text, KeepDrawingToolSelected = true };
            var window = new Window { Width = 900, Height = 500, Content = canvas };
            window.Show();
            try
            {
                canvas.ObjectFillAuto = autoFill;
                canvas.ContentScale = zoom;
                var anchor = new Point(420 / zoom, 230 / zoom);
                // Sub-threshold pointer jitter is still a click at the original press point.
                var pointer = BeginPointer(window, canvas, anchor);
                ReleasePointer(window, canvas, pointer, anchor + new Vector(1, 1));
                var text = Assert.IsType<GraphicText>(Assert.Single(canvas.GraphicsList));
                var editor = Assert.Single(canvas.Children.OfType<TextBox>());
                var initialAngle = text.Angle;
                void CheckLeftAnchor()
                {
                    window.UpdateLayout();
                    EqualPoint(anchor, editor.TranslatePoint(new Point(0, editor.Bounds.Height / 2), canvas).Value);
                    EqualPoint(anchor, text.ApplyRotation(new Point(text.Left,(text.Top+text.Bottom)/2)), 1e-5);
                    if (text.Angle == 0) Assert.Equal(anchor.X,text.Left,5);
                    Assert.Equal(0, text.WrapWidth);
                    Assert.Equal(0, text.MinimumBodyHeight);
                    Assert.Equal(initialAngle, text.Angle);
                    var presenter=editor.GetVisualDescendants().OfType<TextPresenter>().Single();
                    var bodyLeft=presenter.TranslatePoint(new Point(0,presenter.Bounds.Height/2), editor).Value;
                    Assert.InRange(Math.Abs(bodyLeft.X-text.Padding),0,1e-5);
                    var hint = canvas.Children.OfType<Border>().SingleOrDefault(b => b.Name == "TextDraftHint" && b.IsVisible);
                    if (hint != null)
                    {
                        var hintCenter = hint.TranslatePoint(new Point(hint.Bounds.Width / 2, 0), canvas).Value;
                        var fieldCenter = editor.TranslatePoint(new Point(editor.Bounds.Width / 2,editor.Bounds.Height / 2), canvas).Value;
                        Assert.InRange(Math.Abs(fieldCenter.X - hintCenter.X), 0, 1);
                    }
                }
                CheckLeftAnchor();
                Assert.True(editor.Bounds.Width >= text.FontSize * 9);
                window.KeyTextInput("Ж");
                Dispatcher.UIThread.RunJobs();
                CheckLeftAnchor();
                Assert.InRange(editor.Bounds.Width - 2 * text.Padding, 1, text.FontSize * 3);
                window.KeyTextInput(" строка becomes much wider without wrapping");
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(1, VisibleLines(window, editor));
                CheckLeftAnchor();
                Press(window, Key.Enter, RawInputModifiers.Shift, PhysicalKey.Enter, "\r");
                window.KeyTextInput("Вторая строка");
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(2, VisibleLines(window, editor));
                CheckLeftAnchor();
                Press(window, Key.A, RawInputModifiers.Control, PhysicalKey.A, "a");
                Press(window, Key.Back, RawInputModifiers.None, PhysicalKey.Backspace, "");
                CheckLeftAnchor();
                Assert.True(editor.Bounds.Width >= text.FontSize * 9);
                window.KeyTextInput("сохраняем");
                Press(window, Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
                Assert.False(canvas.IsTextEditing);
                EqualPoint(anchor, text.ApplyRotation(new Point(text.Left,(text.Top+text.Bottom)/2)), 1e-5);
                Assert.Equal("сохраняем", text.Body);
                var saved = Assert.IsType<GraphicText>(Assert.Single(GraphicsSerializer.DeserializeFromUtf8Bytes(
                    GraphicsSerializer.SerializeToUtf8Bytes(new GraphicBase[] { text }))));
                EqualPoint(anchor, saved.ApplyRotation(new Point(saved.Left,(saved.Top+saved.Bottom)/2)), 1e-5);
            }
            finally
            {
                window.Close();
                SettingsRoot.Current = previous;
            }
        }

        [AvaloniaTheory]
        [InlineData(160, 140)]
        [InlineData(-160, 140)]
        [InlineData(160, -140)]
        [InlineData(-160, -140)]
        [InlineData(42, 170)]
        [InlineData(-2, -160)] // vertical drag clamped to a minimum width, original corner stays fixed
        public void DragDefinesWrappingFrame_MinimumHeightAndFontStayOnOverflow(int dx, int dy)
        {
            var previous = SettingsRoot.Current;
            SettingsRoot.Current = new SettingsRoot();
            SettingsRoot.Current.Editor.TextDraftHintPlacement = TextDraftHintPlacement.Off;
            var canvas = new DrawingCanvas { Tool = ToolType.Text, KeepDrawingToolSelected = true };
            var window = new Window { Width = 900, Height = 580, Content = canvas };
            window.Show();
            try
            {
                canvas.ObjectFillAuto = false;
                var start = new Point(400, 250);
                var target = start + new Vector(dx, dy);
                var pointer = BeginPointer(window, canvas, start);
                // Check the actual in-progress preview, then release at a different location.
                var previewEnd = start + new Vector(dx * 0.8, dy * 0.7);
                MovePointer(window, canvas, pointer, previewEnd);
                var text = Assert.IsType<GraphicText>(Assert.Single(canvas.GraphicsList));
                Assert.True(canvas.IsToolDragActive);
                Assert.False(canvas.IsTextEditing);
                Assert.True(text.WrapWidth > 0);
                Assert.True(text.MinimumBodyHeight > 0);
                Assert.Equal(Math.Min(start.Y, previewEnd.Y), text.Top, 5);
                ReleasePointer(window, canvas, pointer, target);
                Assert.False(canvas.IsToolDragActive);
                Assert.True(canvas.IsTextEditing);
                var editor = Assert.Single(canvas.Children.OfType<TextBox>());
                var minimumWidth = Math.Max(Math.Max(24, text.FontSize), Math.Abs(dx) - text.Padding * 2);
                var minimumHeight = Math.Abs(dy) - text.Padding * 2;
                var expectedLeft = dx < 0 ? start.X - minimumWidth - text.Padding * 2 : start.X;
                Assert.Equal(minimumWidth, text.WrapWidth, 5);
                Assert.Equal(minimumHeight, text.MinimumBodyHeight, 5);
                Assert.Equal(expectedLeft, text.Left, 5);
                Assert.Equal(Math.Min(start.Y, target.Y), text.Top, 5);
                Assert.Equal(0, text.Angle);
                var font = text.FontSize;
                Assert.Equal(1, VisibleLines(window, editor));
                Assert.InRange(Math.Abs(editor.Bounds.Width - minimumWidth), 0, 1);
                Assert.InRange(Math.Abs(editor.Bounds.Height - minimumHeight), 0, 1);

                window.KeyTextInput("i");
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(1, VisibleLines(window, editor));
                Assert.InRange(Math.Abs(editor.Bounds.Height - minimumHeight), 0, 1);
                Assert.Equal(font, editor.FontSize);
                Assert.Equal(Math.Min(start.Y, target.Y), text.Top, 5);
                const string chunk = "Длинный текст narrow wrapping width ";
                var longText = string.Concat(Enumerable.Repeat(chunk, 18));
                window.KeyTextInput(longText);
                Dispatcher.UIThread.RunJobs();
                Assert.True(VisibleLines(window, editor) > 4);
                Assert.InRange(Math.Abs(editor.Bounds.Width - minimumWidth), 0, 1);
                Assert.True(editor.Bounds.Height > minimumHeight);
                Assert.Equal(expectedLeft, text.Left, 5);
                Assert.Equal(Math.Min(start.Y, target.Y), text.Top, 5);
                Assert.True(text.Bottom - text.Top > minimumHeight + text.Padding * 2);
                Assert.Equal(font, editor.FontSize);
                Press(window, Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
                Assert.Equal("i" + longText, text.Body);
                var saved = Assert.IsType<GraphicText>(Assert.Single(GraphicsSerializer.DeserializeFromUtf8Bytes(
                    GraphicsSerializer.SerializeToUtf8Bytes(new GraphicBase[] { text }))));
                Assert.Equal(text.MinimumBodyHeight, saved.MinimumBodyHeight);
                Assert.Equal(text.WrapWidth, saved.WrapWidth);
                Assert.Equal(text.Body, saved.Body);
                Assert.Equal(text.FontSize, saved.FontSize);
                saved.Normalize();
                Assert.Equal(text.Left, saved.Left, 5);
                Assert.Equal(text.Top, saved.Top, 5);
                canvas.Undo();
                Assert.Empty(canvas.GraphicsList);
                canvas.Redo();
                text = Assert.IsType<GraphicText>(Assert.Single(canvas.GraphicsList));
                Assert.Equal(minimumHeight, text.MinimumBodyHeight, 5);

                // Reopen the drawn box: replacing all the text with one glyph must restore
                // the chosen height and width, not the old click starter or the overflow height.
                text.Activate(canvas);
                Dispatcher.UIThread.RunJobs();
                editor = Assert.Single(canvas.Children.OfType<TextBox>());
                window.KeyTextInput("я");
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(1, VisibleLines(window, editor));
                Assert.InRange(Math.Abs(editor.Bounds.Height - minimumHeight), 0, 1);
                Assert.InRange(Math.Abs(editor.Bounds.Width - minimumWidth), 0, 1);
                Press(window, Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
                Assert.Equal(minimumHeight + text.Padding * 2, text.Bottom - text.Top, 5);
                Assert.Equal("я", text.Body);
            }
            finally
            {
                window.Close();
                SettingsRoot.Current = previous;
            }
        }

        [AvaloniaFact]
        public void MouseDrawnBox_VerticalHandlesResizeFloorWithoutChangingFontOrBlockingSpacing()
        {
            var canvas = new DrawingCanvas { Tool = ToolType.Text, KeepDrawingToolSelected = true };
            var window = new Window { Width = 900, Height = 500, Content = canvas };
            window.Show();
            try
            {
                canvas.ObjectFillAuto = false;
                var start = new Point(200, 200);
                var end = new Point(400, 350);
                ReleasePointer(window, canvas, BeginPointer(window, canvas, start), end);
                window.KeyTextInput("одна");
                Press(window, Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
                var text = Assert.IsType<GraphicText>(Assert.Single(canvas.GraphicsList));
                var font = text.FontSize;
                var top = text.Top;
                var originalFloor = text.MinimumBodyHeight;
                canvas.Tool = ToolType.Pointer;
                text.IsSelected = true;
                var dpi = new DpiScale(1, 1);
                var grab = text.GetHandle(GraphicText.BottomSpacingHandle, dpi);
                var p = BeginPointer(window, canvas, grab);
                MovePointer(window, canvas, p, grab + new Vector(0, -35));
                ReleasePointer(window, canvas, p, grab + new Vector(0, -35));
                Assert.Equal(originalFloor - 35, text.MinimumBodyHeight, 5);
                Assert.Equal(font, text.FontSize);
                Assert.Equal(top, text.Top, 5);
                Assert.Equal(0, text.LineHeightFactor);

                // Re-edit multiple lines and exercise the same handle: existing line-spacing
                // semantics remain active; the explicit floor also follows an inward drag.
                text.Activate(canvas);
                Dispatcher.UIThread.RunJobs();
                window.KeyTextInput("строка 1");
                Press(window, Key.Enter, RawInputModifiers.Shift, PhysicalKey.Enter, "\r");
                window.KeyTextInput("строка 2");
                Press(window, Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
                text.IsSelected = true;
                var floor = text.MinimumBodyHeight;
                grab = text.GetHandle(GraphicText.BottomSpacingHandle, dpi);
                p = BeginPointer(window, canvas, grab);
                MovePointer(window, canvas, p, grab + new Vector(0, -15));
                ReleasePointer(window, canvas, p, grab + new Vector(0, -15));
                Assert.Equal(floor - 15, text.MinimumBodyHeight, 5);
                Assert.True(text.LineHeightFactor > 0);
                Assert.Equal(font, text.FontSize);
                Assert.Equal(top, text.Top, 5);
            }
            finally { window.Close(); }
        }

        [AvaloniaFact]
        public void DragCaptureLossAndEmptyEscapeDiscardUncommittedBox_ThenNewClickWorks()
        {
            var canvas = new DrawingCanvas { Tool = ToolType.Text, KeepDrawingToolSelected = true };
            var window = new Window { Width = 900, Height = 500, Content = canvas };
            window.Show();
            try
            {
                var start = new Point(200, 200);
                var end = new Point(370, 340);
                var pointer = BeginPointer(window, canvas, start);
                MovePointer(window, canvas, pointer, end);
                Assert.Single(canvas.GraphicsList);
                pointer.Capture(null);
                Dispatcher.UIThread.RunJobs();
                Assert.Empty(canvas.GraphicsList);
                ReleasePointer(window, canvas, pointer, end);
                Assert.False(canvas.IsTextEditing);
                Assert.Empty(canvas.GraphicsList);
                pointer = BeginPointer(window, canvas, start);
                ReleasePointer(window, canvas, pointer, end); // no preceding move event
                Assert.True(canvas.IsTextEditing);
                Assert.True(Assert.IsType<GraphicText>(Assert.Single(canvas.GraphicsList)).WrapWidth > 0);
                Press(window, Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, "");
                Assert.Empty(canvas.GraphicsList);
                ClickCanvas(window, canvas, start);
                Assert.True(canvas.IsTextEditing);
                var next = Assert.IsType<GraphicText>(Assert.Single(canvas.GraphicsList));
                Assert.Equal(0, next.WrapWidth);
                Assert.Equal(0, next.MinimumBodyHeight);
                EqualPoint(start, next.ApplyRotation(new Point(next.Left,(next.Top+next.Bottom)/2)), 1e-5);
            }
            finally { window.Close(); }
        }

        [AvaloniaTheory]
        [InlineData(TextDraftHintPlacement.Above)]
        [InlineData(TextDraftHintPlacement.Inside)]
        [InlineData(TextDraftHintPlacement.Off)]
        public async Task OrdinaryDraftGrowsForTypingAndPaste_OnlyHardBreaksMakeLines(TextDraftHintPlacement placement)
        {
            var previous = SettingsRoot.Current;
            SettingsRoot.Current = new SettingsRoot();
            SettingsRoot.Current.Editor.TextDraftHintPlacement = placement;
            var canvas = new DrawingCanvas { Tool = ToolType.Text };
            var window = new Window { Width = 900, Height = 450, Content = canvas };
            window.Show();
            try
            {
                canvas.ObjectFillAuto = false;
                ClickCanvas(window, canvas, new Point(50, 80));
                var graphic = Assert.IsType<GraphicText>(Assert.Single(canvas.GraphicsList));
                var box = Assert.Single(canvas.Children.OfType<TextBox>());
                Assert.Equal(1, VisibleLines(window, box));
                var startingWidth = box.Bounds.Width;
                var startingHeight = box.Bounds.Height;
                Assert.True(startingWidth >= graphic.FontSize * 9);
                Assert.True(startingHeight >= graphic.FontSize * 2);
                Assert.Equal(0, graphic.WrapWidth);

                // Test actual live dimensions, not only the model's zero WrapWidth:
                // the one-letter edit must no longer occupy the large empty frame.
                window.KeyTextInput("Ж");
                Dispatcher.UIThread.RunJobs();
                Assert.Equal("Ж", box.Text);
                Assert.Equal(1, VisibleLines(window, box));
                Assert.InRange(box.Bounds.Width, 1, graphic.FontSize * 3);
                Assert.True(box.Bounds.Width < startingWidth / 2);
                Assert.True(box.Bounds.Height < startingHeight);
                Assert.Equal(0, graphic.WrapWidth);
                Assert.DoesNotContain(canvas.Children.OfType<Border>(),
                    b => b.Name == "TextDraftHint" && b.IsVisible);

                Press(window, Key.A, RawInputModifiers.Control, PhysicalKey.A, "a");
                Press(window, Key.Back, RawInputModifiers.None, PhysicalKey.Backspace, "");
                Assert.Equal("", box.Text);
                Assert.Equal(1, VisibleLines(window, box));
                Assert.InRange(Math.Abs(box.Bounds.Width - startingWidth), 0, 1);
                Assert.InRange(Math.Abs(box.Bounds.Height - startingHeight), 0, 1);
                var restoredHint = canvas.Children.OfType<Border>().SingleOrDefault(b => b.Name == "TextDraftHint");
                if (placement == TextDraftHintPlacement.Off)
                    Assert.Null(restoredHint);
                else
                {
                    Assert.NotNull(restoredHint);
                    Assert.True(restoredHint.IsVisible);
                    var fieldMid = box.TranslatePoint(new Point(box.Bounds.Width / 2, box.Bounds.Height / 2), window).Value;
                    var hintMid = restoredHint.TranslatePoint(new Point(restoredHint.Bounds.Width / 2, 0), window).Value;
                    Assert.InRange(Math.Abs(fieldMid.X - hintMid.X), 0, 1);
                }

                const string first = "  Эта длинная строка mixed English не должна автоматически переноситься по краю начальной рамки";
                foreach (var word in first.Split(' ').SkipLast(1))
                    window.KeyTextInput(word + " ");
                window.KeyTextInput(first.Split(' ')[^1]);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(first, box.Text);
                Assert.Equal(1, VisibleLines(window, box));
                Assert.True(box.Bounds.Width > startingWidth + graphic.FontSize * 3);
                Assert.True(graphic.Right - graphic.Left > startingWidth);
                var hint = canvas.Children.OfType<Border>().SingleOrDefault(b => b.Name == "TextDraftHint");
                Assert.True(hint == null || !hint.IsVisible);

                Press(window, Key.Enter, RawInputModifiers.Shift, PhysicalKey.Enter, "\r");
                await Paste(window, first + "\nПоследняя   ", "м").ConfigureAwait(true);
                Assert.Equal(3, VisibleLines(window, box));
                Assert.Equal(first + "\n" + first + "\nПоследняя   ", box.Text.Replace("\r\n", "\n"));
                Press(window, Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
                Assert.False(canvas.IsTextEditing);
                Assert.Equal(0, graphic.WrapWidth);
                Assert.True(graphic.Right - graphic.Left > startingWidth);
                var saved = Assert.IsType<GraphicText>(Assert.Single(GraphicsSerializer.DeserializeFromUtf8Bytes(
                    GraphicsSerializer.SerializeToUtf8Bytes(new GraphicBase[] { graphic }))));
                Assert.Equal(graphic.Body, saved.Body);
                Assert.Equal(0, saved.WrapWidth);

                graphic.Activate(canvas); // no manual resize: the next edit stays free as well
                Dispatcher.UIThread.RunJobs();
                var reopened = Assert.Single(canvas.Children.OfType<TextBox>());
                var longWord = new string('Ж', 120);
                window.KeyTextInput(longWord);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(1, VisibleLines(window, reopened));
                Assert.Equal(longWord, graphic.Body);
                Assert.True(reopened.Bounds.Width > startingWidth * 2);
                Press(window, Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, "");
                Assert.Equal(saved.Body, graphic.Body);
                Assert.Equal(0, graphic.WrapWidth);
            }
            finally
            {
                window.Close();
                SettingsRoot.Current = previous;
            }
        }

        [AvaloniaFact]
        public void RotatedAutoWidthText_ReeditAndClearCentersHintWithoutPersistingStarterWidth()
        {
            var previous = SettingsRoot.Current;
            SettingsRoot.Current = new SettingsRoot();
            SettingsRoot.Current.Editor.TextDraftHintPlacement = TextDraftHintPlacement.Inside;
            var canvas = new DrawingCanvas { Tool = ToolType.Text };
            var window = new Window { Width = 900, Height = 450, Content = canvas };
            window.Show();
            try
            {
                canvas.ObjectFillAuto = false;
                ClickCanvas(window, canvas, new Point(100, 100));
                var graphic = Assert.IsType<GraphicText>(Assert.Single(canvas.GraphicsList));
                const string original = "Сохранённая ранее строка";
                window.KeyTextInput(original);
                Press(window, Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
                graphic.Angle = 32;
                graphic.Normalize();
                graphic.Activate(canvas);
                Dispatcher.UIThread.RunJobs();
                var box = Assert.Single(canvas.Children.OfType<TextBox>());
                window.KeyTextInput("я");
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(1, VisibleLines(window, box));
                Assert.InRange(box.Bounds.Width, 1, graphic.FontSize * 3);
                Press(window, Key.A, RawInputModifiers.Control, PhysicalKey.A, "a");
                Press(window, Key.Back, RawInputModifiers.None, PhysicalKey.Backspace, "");
                Assert.Equal("", box.Text);
                Assert.Equal(1, VisibleLines(window, box));
                var hint = Assert.Single(canvas.Children.OfType<Border>(), b => b.Name == "TextDraftHint");
                Assert.True(hint.IsVisible);
                Assert.True(box.Bounds.Width >= graphic.FontSize * 9);
                var fieldCenter = box.TranslatePoint(new Point(box.Bounds.Width / 2, box.Bounds.Height / 2), window).Value;
                var hintCenter = hint.TranslatePoint(new Point(hint.Bounds.Width / 2, 0), window).Value;
                Assert.InRange(Math.Abs(fieldCenter.X - hintCenter.X), 0, 1);
                Assert.Equal(0, graphic.WrapWidth);
                Press(window, Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, "");
                Assert.Equal(original, graphic.Body);
                Assert.Equal(0, graphic.WrapWidth);
                Assert.Equal(32, graphic.Angle);
            }
            finally
            {
                window.Close();
                SettingsRoot.Current = previous;
            }
        }

        [AvaloniaFact]
        public void ManualSideResize_ReeditKeepsWidth_CancelAndUndoKeepOriginal()
        {
            var canvas = new DrawingCanvas { Tool = ToolType.Text };
            var window = new Window { Width = 720, Height = 500, Content = canvas };
            window.Show();
            try
            {
                canvas.ObjectFillAuto = false;
                ClickCanvas(window, canvas, new Point(90, 90));
                const string original = "Первый текст: строка сохранена для ручного изменения ширины";
                window.KeyTextInput(original);
                Press(window, Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
                var graphic = Assert.IsType<GraphicText>(Assert.Single(canvas.GraphicsList));
                Assert.Equal(0, graphic.WrapWidth);
                canvas.Tool = ToolType.Pointer;
                graphic.IsSelected = true;
                var grab = graphic.GetHandle(2, new DpiScale(1, 1));
                var target = new Point(graphic.Left + 120, grab.Y);
                var mouse = new Pointer(42, PointerType.Mouse, true);
                PointerState At(Point p, bool down = true) => new(p, KeyModifiers.None, down, false, false, mouse, 0, null);
                canvas.ToolPointer.OnMouseDown(canvas, At(grab), 1);
                canvas.ToolPointer.OnMouseMove(canvas, At(target));
                canvas.ToolPointer.OnMouseUp(canvas, At(target, false));
                var fixedWidth = graphic.WrapWidth;
                Assert.InRange(fixedWidth, 100, 120);
                graphic.Angle = 18;
                graphic.Normalize();
                canvas.AddCommandToHistory(false);
                var oldLeft = graphic.Left;
                var oldTop = graphic.Top;
                var appends = 0;
                canvas.HistoryAppended += (_, _) => ++appends;
                TextBox Open()
                {
                    graphic.Activate(canvas);
                    Dispatcher.UIThread.RunJobs();
                    var box = Assert.Single(canvas.Children.OfType<TextBox>());
                    Assert.Equal(fixedWidth, box.Width, 6);
                    Assert.True(VisibleLines(window, box) > 1);
                    return box;
                }
                Open(); // unchanged Enter must not alter geometry or history
                Press(window, Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
                Assert.Equal(0, appends);
                var shortEdit = Open();
                window.KeyTextInput("Отмена");
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.Equal(fixedWidth, shortEdit.Bounds.Width, 0);
                Press(window, Key.A, RawInputModifiers.Control, PhysicalKey.A, "a");
                Press(window, Key.Back, RawInputModifiers.None, PhysicalKey.Backspace, "");
                Assert.Equal("", shortEdit.Text);
                window.UpdateLayout();
                Assert.Equal(fixedWidth, shortEdit.Bounds.Width, 0);
                Press(window, Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, "");
                Assert.Equal(original, graphic.Body);
                Assert.Equal(fixedWidth, graphic.WrapWidth);
                Assert.Equal(oldLeft, graphic.Left, 5);
                Assert.Equal(oldTop, graphic.Top, 5);
                Assert.Equal(0, appends);

                var again = Open();
                const string replacement = "Другая строка replacement wider than one line";
                window.KeyTextInput(replacement);
                Dispatcher.UIThread.RunJobs();
                Assert.True(VisibleLines(window, again) > 1);
                Press(window, Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
                Assert.Equal(replacement, graphic.Body);
                Assert.Equal(fixedWidth, graphic.WrapWidth);
                Assert.Equal(1, appends);
                canvas.Undo();
                var undone = Assert.IsType<GraphicText>(Assert.Single(canvas.GraphicsList));
                Assert.Equal(original, undone.Body);
                Assert.Equal(fixedWidth, undone.WrapWidth);
                canvas.Redo();
                var redone = Assert.IsType<GraphicText>(Assert.Single(canvas.GraphicsList));
                Assert.Equal(replacement, redone.Body);
                Assert.Equal(fixedWidth, redone.WrapWidth);
            }
            finally { window.Close(); }
        }

        [AvaloniaTheory]
        [InlineData("v")]
        [InlineData("м")]
        public async Task ClickPasteNewlineCommitSerializeAndExportActualText(string keyboardSymbol)
        {
            var previous = SettingsRoot.Current;
            SettingsRoot.Current = new SettingsRoot();
            SettingsRoot.Current.Editor.TextDraftHintPlacement = TextDraftHintPlacement.Above;
            var canvas = new DrawingCanvas { Tool = ToolType.Text };
            var window = new Window { Width = 700, Height = 450, Content = canvas };
            window.Show();
            try
            {
                canvas.ObjectFillAuto = false;
                canvas.ObjectFill = Colors.Transparent;
                canvas.ObjectColor = Colors.Red;
                ClickCanvas(window, canvas, new Point(100, 120));
                var graphic = Assert.IsType<GraphicText>(Assert.Single(canvas.GraphicsList));
                var box = Assert.Single(canvas.Children.OfType<TextBox>());
                var hint = Assert.Single(canvas.Children.OfType<Border>(), b => b.Name == "TextDraftHint");
                Assert.True(box.IsFocused);
                Assert.Equal("", graphic.Body);
                Assert.Equal("", box.Text);
                Assert.True(box.MinWidth > graphic.FontSize * 8);
                Assert.True(box.MinHeight >= graphic.FontSize * 2);
                Assert.True(hint.IsVisible);
                Assert.False(hint.IsHitTestVisible);

                const string first = "  Первая строка\nВторая строка  ";
                await Paste(window, first, keyboardSymbol).ConfigureAwait(true);
                Assert.True(canvas.IsTextEditing);
                Assert.Equal(first, box.Text);
                Assert.Equal(first, graphic.Body);
                Assert.False(hint.IsVisible);
                Press(window, Key.Enter, RawInputModifiers.Shift, PhysicalKey.Enter, "\r");
                Assert.True(canvas.IsTextEditing);
                Assert.EndsWith("\n", box.Text.Replace("\r\n", "\n"));
                const string last = "Третья строка";
                await Paste(window, last, keyboardSymbol).ConfigureAwait(true);
                string expected = first + "\n" + last;
                Assert.Equal(expected, box.Text.Replace("\r\n", "\n"));

                Press(window, Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
                Assert.False(canvas.IsTextEditing);
                Assert.Empty(canvas.Children.OfType<TextBox>());
                Assert.DoesNotContain(canvas.Children.OfType<Border>(), b => b.Name == "TextDraftHint");
                Assert.Equal(expected, graphic.Body.Replace("\r\n", "\n"));
                Assert.Same(graphic, Assert.Single(canvas.GraphicsList));

                var data = GraphicsSerializer.SerializeToUtf8Bytes(new GraphicBase[] { graphic });
                var saved = Assert.IsType<GraphicText>(Assert.Single(GraphicsSerializer.DeserializeFromUtf8Bytes(data)));
                Assert.Equal(graphic.Body, saved.Body);
                Assert.False(saved.Editing);
                Assert.Equal(graphic.WrapWidth, saved.WrapWidth);
                Assert.Equal(graphic.FontSize, saved.FontSize);

                // Save/Copy share this renderer. Rendering a serialized annotation on its own
                // must match the just-committed document; neither includes draft hint or handles.
                using var rendered = canvas.GraphicsList.DrawGraphicsToBitmap(null);
                Assert.NotNull(rendered);
                var pixels = GetPixels(rendered);
                int covered = 0;
                for (int i = 3; i < pixels.Length; i += 4)
                    if (pixels[i] > 0) covered++;
                Assert.True(covered > 100, "The pasted text drew no visible ink.");
                var reopened = new DrawingCanvas { Tool = ToolType.None };
                reopened.GraphicsList.Add(saved);
                using var reRendered = reopened.GraphicsList.DrawGraphicsToBitmap(null);
                Assert.NotNull(reRendered);
                Assert.Equal(rendered.PixelSize, reRendered.PixelSize);
                Assert.Equal(pixels, GetPixels(reRendered));
            }
            finally
            {
                window.Close();
                SettingsRoot.Current = previous;
            }
        }
    }
}
