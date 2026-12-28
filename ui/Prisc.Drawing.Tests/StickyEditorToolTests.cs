using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Threading;
using Prisc.Config;
using Prisc.Drawing.Graphics;
using Prisc.Drawing.Tools;
using Xunit;

namespace Prisc.Drawing.Tests
{
    /// <summary>Repeat mode in the actual image canvas, independently of the overlay. Drive
    /// routed pointer events so focus, text creation, tool handoff and history are covered.</summary>
    public sealed class StickyEditorToolTests
    {
        static StickyEditorToolTests() => SettingsRoot.Current ??= new SettingsRoot();

        private static Window Host(DrawingCanvas canvas)
        {
            var window = new Window { Width = 800, Height = 600, Content = canvas };
            window.Show();
            return window;
        }

        private static IPointer Pointer() => new Pointer(42, PointerType.Mouse, true);

        private static void Press(DrawingCanvas canvas, Window window, IPointer pointer, Point point, int clicks = 1)
        {
            var source = canvas.Children[0];
            Point rootPoint = canvas.TranslatePoint(point, window) ?? point;
            source.RaiseEvent(new PointerPressedEventArgs(source, pointer, window, rootPoint, 0,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed),
                KeyModifiers.None, clicks));
        }

        private static void Release(DrawingCanvas canvas, Window window, IPointer pointer, Point point)
        {
            var source = canvas.Children[0];
            Point rootPoint = canvas.TranslatePoint(point, window) ?? point;
            source.RaiseEvent(new PointerReleasedEventArgs(source, pointer, window, rootPoint, 0,
                new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased),
                KeyModifiers.None, MouseButton.Left));
        }

        private static void Draw(DrawingCanvas canvas, Window window, Point from, Point to, int clicks = 1)
        {
            var pointer = Pointer();
            Press(canvas, window, pointer, from, clicks);
            Release(canvas, window, pointer, to);
        }

        [InlineData(ToolType.Arrow)]
        [InlineData(ToolType.Rectangle)]
        [InlineData(ToolType.Ellipse)]
        [InlineData(ToolType.Brush)]
        [AvaloniaTheory]
        public void Same_tool_draws_multiple_objects_and_undo_redo_do_not_drop_it(ToolType tool)
        {
            var canvas = new DrawingCanvas { KeepDrawingToolSelected = true, Tool = tool };
            var window = Host(canvas);
            try
            {
                Draw(canvas, window, new Point(50, 50), new Point(100, 100));
                Assert.Equal(tool, canvas.Tool);
                Assert.Single(canvas.GraphicsList);
                Assert.Equal(0, canvas.SelectedCount);

                // A fast second drawing is not interpreted as activating an unrelated graphic.
                Draw(canvas, window, new Point(200, 150), new Point(250, 210), clicks: 2);
                Assert.Equal(tool, canvas.Tool);
                Assert.Equal(2, canvas.GraphicsList.Count);
                Assert.Equal(0, canvas.SelectedCount);
                canvas.Undo();
                Assert.Single(canvas.GraphicsList);
                Assert.Equal(tool, canvas.Tool);
                canvas.Redo();
                Assert.Equal(2, canvas.GraphicsList.Count);
                Assert.Equal(tool, canvas.Tool);

                canvas.CancelCurrentOperation(); // the editor's Escape path
                Assert.Equal(ToolType.Pointer, canvas.Tool);
                Assert.Equal(2, canvas.GraphicsList.Count);
            }
            finally { window.Close(); }
        }

        [AvaloniaTheory]
        [InlineData(true)]
        [InlineData(false)]
        public void Setting_can_restore_one_shot_handoff(bool keep)
        {
            var canvas = new DrawingCanvas { KeepDrawingToolSelected = keep, Tool = ToolType.Arrow };
            var window = Host(canvas);
            try
            {
                Draw(canvas, window, new Point(50, 50), new Point(100, 90));
                var arrow = Assert.IsType<GraphicArrow>(Assert.Single(canvas.GraphicsList));
                Assert.Equal(keep ? ToolType.Arrow : ToolType.Pointer, canvas.Tool);
                Assert.Equal(!keep, arrow.IsSelected);
                // The live preference can be turned off from an already-open editor.
                canvas.KeepDrawingToolSelected = false;
                canvas.Tool = ToolType.Ellipse;
                Draw(canvas, window, new Point(200, 200), new Point(250, 260));
                Assert.Equal(ToolType.Pointer, canvas.Tool);
                Assert.Equal(2, canvas.GraphicsList.Count);
            }
            finally { window.Close(); }
        }

        [AvaloniaTheory]
        [InlineData(ToolType.Text)]
        [InlineData(ToolType.StickyNote)]
        [InlineData(ToolType.Count)]
        public void Repeated_textual_tool_commits_previous_draft_before_next_annotation(ToolType tool)
        {
            var canvas = new DrawingCanvas { KeepDrawingToolSelected = true, Tool = tool };
            var window = Host(canvas);
            try
            {
                Draw(canvas, window, new Point(100, 100), new Point(100, 100));
                Dispatcher.UIThread.RunJobs();
                var first = Assert.IsType<TextBox>(Assert.Single(canvas.Children.OfType<TextBox>()));
                Assert.True(canvas.IsTextEditing);
                first.Text = "12";
                Dispatcher.UIThread.RunJobs();

                // The next press outside commits the old edit and starts the next draft with a
                // single click, rather than losing the typed text or reactivating the first object.
                Draw(canvas, window, new Point(400, 300), new Point(400, 300));
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(tool, canvas.Tool);
                Assert.Equal(2, canvas.GraphicsList.Count);
                Assert.Equal("12", ((GraphicText)canvas.GraphicsList[0]).Body);
                var second = Assert.Single(canvas.Children.OfType<TextBox>());
                Assert.NotSame(first, second);
                second.Text = "34";
                Dispatcher.UIThread.RunJobs();
                canvas.CommitTextEdit();
                Assert.False(canvas.IsTextEditing);
                Assert.Empty(canvas.Children.OfType<TextBox>());
                Assert.Equal(tool, canvas.Tool);
                Assert.Equal("34", ((GraphicText)canvas.GraphicsList[1]).Body);
                Assert.Equal(0, canvas.SelectedCount);
                canvas.Undo();
                Assert.Single(canvas.GraphicsList);
                Assert.Equal("12", ((GraphicText)canvas.GraphicsList[0]).Body);
                Assert.Equal(tool, canvas.Tool);
            }
            finally { window.Close(); }
        }

        [AvaloniaTheory]
        [InlineData(true)]
        [InlineData(false)]
        public void Text_draft_survives_tool_handoff_and_Escape_discards_it(bool keep)
        {
            var canvas = new DrawingCanvas { KeepDrawingToolSelected = keep, Tool = ToolType.Text };
            var window = Host(canvas);
            try
            {
                Draw(canvas, window, new Point(100, 100), new Point(100, 100));
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(keep ? ToolType.Text : ToolType.Pointer, canvas.Tool);
                Assert.Equal("", Assert.IsType<GraphicText>(Assert.Single(canvas.GraphicsList)).Body);
                Assert.True(canvas.IsTextEditing);
                Assert.Single(canvas.Children.OfType<TextBox>());

                window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, "");
                window.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, "");
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(keep ? ToolType.Text : ToolType.Pointer, canvas.Tool);
                Assert.False(canvas.IsTextEditing);
                Assert.Empty(canvas.Children.OfType<TextBox>());
                Assert.Empty(canvas.GraphicsList);
                if (keep)
                {
                    canvas.CancelCurrentOperation();
                    Assert.Equal(ToolType.Pointer, canvas.Tool);
                }
            }
            finally { window.Close(); }
        }

        [AvaloniaFact]
        public void Escape_cancels_active_drag_stays_in_tool_then_idle_escape_leaves()
        {
            var canvas = new DrawingCanvas { KeepDrawingToolSelected = true, Tool = ToolType.Arrow };
            var window = Host(canvas);
            try
            {
                Draw(canvas, window, new Point(50, 50), new Point(100, 100));
                var completed = Assert.Single(canvas.GraphicsList);
                var pointer = Pointer();
                Press(canvas, window, pointer, new Point(200, 200));
                Assert.True(canvas.IsToolDragActive);
                Assert.Equal(2, canvas.GraphicsList.Count);

                canvas.CancelCurrentOperation();
                Assert.False(canvas.IsToolDragActive);
                Assert.Equal(ToolType.Arrow, canvas.Tool);
                Assert.Same(completed, Assert.Single(canvas.GraphicsList));
                Release(canvas, window, pointer, new Point(250, 250));
                Assert.Equal(ToolType.Arrow, canvas.Tool);

                canvas.CancelCurrentOperation();
                Assert.Equal(ToolType.Pointer, canvas.Tool);
                completed.IsSelected = true;
                canvas.CancelCurrentOperation();
                Assert.Equal(0, canvas.SelectedCount);
                Assert.Same(completed, Assert.Single(canvas.GraphicsList));
            }
            finally { window.Close(); }
        }

        [AvaloniaFact]
        public void Escape_before_deferred_focus_drops_draft_and_idle_escape_leaves_text_tool()
        {
            var canvas = new DrawingCanvas { KeepDrawingToolSelected = true, Tool = ToolType.StickyNote };
            var window = Host(canvas);
            try
            {
                Draw(canvas, window, new Point(100, 100), new Point(100, 100));
                Assert.True(canvas.IsTextEditing);
                Assert.Single(canvas.GraphicsList);
                canvas.CancelCurrentOperation();
                Dispatcher.UIThread.RunJobs();
                Assert.False(canvas.IsTextEditing);
                Assert.Empty(canvas.GraphicsList);
                Assert.Equal(ToolType.StickyNote, canvas.Tool);
                canvas.CancelCurrentOperation();
                Assert.Equal(ToolType.Pointer, canvas.Tool);
            }
            finally { window.Close(); }
        }

        [AvaloniaFact]
        public void Escape_cancels_region_then_leaves_tool_without_document_change()
        {
            var canvas = new DrawingCanvas { KeepDrawingToolSelected = true, Tool = ToolType.ImageRegion };
            var existing = new GraphicRectangle(Colors.Red, 2, new Rect(0, 0, 100, 100));
            canvas.GraphicsList.Add(existing);
            canvas.SetImageRegion(new Rect(10, 10, 20, 20), true);
            canvas.CancelCurrentOperation();
            Assert.False(canvas.ImageRegionReady);
            Assert.Equal(ToolType.ImageRegion, canvas.Tool);
            Assert.Same(existing, Assert.Single(canvas.GraphicsList));
            canvas.CancelCurrentOperation();
            Assert.Equal(ToolType.Pointer, canvas.Tool);
        }

        [AvaloniaFact]
        public void Pen_escape_drops_unfinished_draft_but_preserves_finished_path()
        {
            var canvas = new DrawingCanvas { KeepDrawingToolSelected = true, Tool = ToolType.Pen };
            var window = Host(canvas);
            try
            {
                Draw(canvas, window, new Point(100, 100), new Point(100, 100));
                Draw(canvas, window, new Point(220, 100), new Point(220, 100));
                Assert.True(canvas.HandleToolKey(Key.Enter));
                var completed = Assert.Single(canvas.GraphicsList);
                Draw(canvas, window, new Point(300, 300), new Point(300, 300));
                Draw(canvas, window, new Point(390, 350), new Point(390, 350));
                Assert.Equal(2, canvas.GraphicsList.Count);
                canvas.CancelCurrentOperation();
                Assert.Equal(ToolType.Pen, canvas.Tool);
                Assert.Same(completed, Assert.Single(canvas.GraphicsList));
                canvas.CancelCurrentOperation();
                Assert.Equal(ToolType.Pointer, canvas.Tool);
            }
            finally { window.Close(); }
        }

        [AvaloniaFact]
        public void Pen_Enter_finishes_path_but_keeps_pen_and_explicit_insertion_goes_to_pointer()
        {
            var canvas = new DrawingCanvas { KeepDrawingToolSelected = true, Tool = ToolType.Pen };
            var window = Host(canvas);
            try
            {
                Draw(canvas, window, new Point(100, 100), new Point(100, 100));
                Draw(canvas, window, new Point(220, 100), new Point(220, 100));
                Assert.True(canvas.HandleToolKey(Key.Enter));
                Assert.Equal(ToolType.Pen, canvas.Tool);
                Assert.IsType<GraphicPath>(Assert.Single(canvas.GraphicsList));
                Draw(canvas, window, new Point(300, 300), new Point(300, 300));
                Draw(canvas, window, new Point(390, 350), new Point(390, 350));
                Assert.True(canvas.HandleToolKey(Key.Enter));
                Assert.Equal(2, canvas.GraphicsList.Count);
                Assert.Equal(ToolType.Pen, canvas.Tool);
                var pasted = new GraphicRectangle(Colors.Red, 2, new Rect(0, 0, 40, 50));
                canvas.AddGraphic(pasted);
                Assert.Equal(ToolType.Pointer, canvas.Tool);
                Assert.True(pasted.IsSelected);
            }
            finally { window.Close(); }
        }
    }
}
