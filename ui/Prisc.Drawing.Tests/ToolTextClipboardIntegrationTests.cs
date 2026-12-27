using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Prisc.Config;
using Prisc.Drawing.Graphics;
using Xunit;

namespace Prisc.Drawing.Tests
{
    // Do not substitute TextBox.Text assignment, Paste() calls or stand-alone text controls.
    // The test starts from the actual canvas hit surface, exercises the routed keyboard/clipboard
    // input on the ToolText-created editor, commits via Enter, and renders the resulting annotation.
    public class ToolTextClipboardIntegrationTests
    {
        private static void ClickCanvas(Window window, DrawingCanvas canvas, Point point)
        {
            var surface = canvas.Children[0];
            Point rootPoint = canvas.TranslatePoint(point, window) ?? point;
            var pointer = new Pointer(42, PointerType.Mouse, true);
            surface.RaiseEvent(new PointerPressedEventArgs(surface, pointer, window, rootPoint, 0,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed),
                KeyModifiers.None, 1));
            surface.RaiseEvent(new PointerReleasedEventArgs(surface, pointer, window, rootPoint, 0,
                new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased),
                KeyModifiers.None, MouseButton.Left));
            Dispatcher.UIThread.RunJobs();
        }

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
