using System;
using System.Linq;
using System.IO;
using System.Threading.Tasks;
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
using SkiaSharp;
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

        private static void Press(DrawingCanvas canvas, Window window, IPointer pointer, Point point, int clicks = 1,
            KeyModifiers modifiers = KeyModifiers.None)
        {
            var source = canvas.Children[0];
            Point rootPoint = canvas.TranslatePoint(point, window) ?? point;
            source.RaiseEvent(new PointerPressedEventArgs(source, pointer, window, rootPoint, 0,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed),
                modifiers, clicks));
        }

        private static void Release(DrawingCanvas canvas, Window window, IPointer pointer, Point point)
        {
            var source = canvas.Children[0];
            Point rootPoint = canvas.TranslatePoint(point, window) ?? point;
            source.RaiseEvent(new PointerReleasedEventArgs(source, pointer, window, rootPoint, 0,
                new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased),
                KeyModifiers.None, MouseButton.Left));
        }

        private static void Move(DrawingCanvas canvas, Window window, IPointer pointer, Point point, bool down = true,
            KeyModifiers modifiers = KeyModifiers.None)
        {
            var source = canvas.Children[0];
            Point rootPoint = canvas.TranslatePoint(point, window) ?? point;
            source.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, source, pointer, window, rootPoint, 0,
                new PointerPointProperties(down ? RawInputModifiers.LeftMouseButton : RawInputModifiers.None, PointerUpdateKind.Other), modifiers));
        }

        private static void KeyStroke(Window window, Key key, RawInputModifiers modifiers, PhysicalKey physicalKey, string text)
        {
            window.KeyPress(key, modifiers, physicalKey, text);
            window.KeyRelease(key, modifiers, physicalKey, text);
            Dispatcher.UIThread.RunJobs();
        }

        private static async Task PasteAndCommit(Window window, string text)
        {
            Dispatcher.UIThread.RunJobs();
            await window.Clipboard.SetTextAsync(text).ConfigureAwait(true);
            KeyStroke(window, Key.V, RawInputModifiers.Control, PhysicalKey.V, "v");
            await Task.Yield();
            Dispatcher.UIThread.RunJobs();
            KeyStroke(window, Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
        }

        private static void Draw(DrawingCanvas canvas, Window window, Point from, Point to, int clicks = 1)
        {
            var pointer = Pointer();
            Press(canvas, window, pointer, from, clicks);
            Release(canvas, window, pointer, to);
        }

        [AvaloniaFact]
        public void ArrowHeadStylesFollowExplicitGroupSelectionAndChangeRealPixelsWithoutChangingDefaults()
        {
            var defaults = SavedToolSettings.CreateDefault(ToolType.Arrow);
            var canvas = new DrawingCanvas { ToolSettingsResolver = _ => defaults, KeepDrawingToolSelected = true, Tool = ToolType.Arrow };
            var window = Host(canvas);
            try
            {
                var bg = new GraphicFilledRectangle(Colors.White, new Rect(0, 0, 640, 480)) { Locked = true };
                var a = new GraphicArrow(Colors.Black, 5, new Point(50, 80), new Point(250, 80));
                var b = new GraphicArrow(Colors.Black, 5, new Point(50, 180), new Point(250, 180));
                var c = new GraphicArrow(Colors.Black, 5, new Point(50, 350), new Point(250, 350));
                foreach (var shape in new GraphicBase[] { bg, a, b, c }) canvas.GraphicsList.Add(shape);
                canvas.AddCommandToHistory(false);
                byte[] Render()
                {
                    using var bitmap = canvas.GraphicsList.DrawGraphicsToBitmap(null);
                    using var stream = new MemoryStream();
                    bitmap.Save(stream, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
                    return stream.ToArray();
                }
                var original = Render();
                Draw(canvas, window, new Point(100, 80), new Point(100, 80));
                RealDrag(canvas, window, new Point(100, 180), new Point(100, 180), KeyModifiers.Control);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(2, canvas.SelectedCount);
                Assert.True(canvas.SubjectSkill.HasFlag(Skill.ArrowHead));
                int appends = 0;
                canvas.HistoryAppended += (_, _) => appends++;
                canvas.ObjectArrowHeadStyle = ArrowHeadStyle.DoubleEnded;
                Assert.Equal(1, appends);
                Assert.Equal(ArrowHeadStyle.DoubleEnded, a.HeadStyle);
                Assert.Equal(ArrowHeadStyle.DoubleEnded, b.HeadStyle);
                Assert.Equal(ArrowHeadStyle.Tapered, c.HeadStyle);
                Assert.Equal(ArrowHeadStyle.Tapered, defaults.ArrowHeadStyle);
                Assert.Equal(LineDashStyle.Solid, a.DashStyle);
                var changed = Render();
                Assert.False(original.AsSpan().SequenceEqual(changed));
                using var originalBitmap = SKBitmap.Decode(original);
                using var changedBitmap = SKBitmap.Decode(changed);
                bool topChanged = false;
                for (int y = 0; y < 250; y++)
                for (int x = 0; x < originalBitmap.Width; x++)
                    topChanged |= originalBitmap.GetPixel(x, y) != changedBitmap.GetPixel(x, y);
                Assert.True(topChanged);
                for (int y = 280; y < originalBitmap.Height; y++)
                for (int x = 0; x < originalBitmap.Width; x++)
                    Assert.Equal(originalBitmap.GetPixel(x,y), changedBitmap.GetPixel(x,y));
                canvas.Undo(); Assert.True(original.AsSpan().SequenceEqual(Render()));
                canvas.Redo(); Assert.True(changed.AsSpan().SequenceEqual(Render()));
                Draw(canvas, window, new Point(350, 80), new Point(520, 80));
                Assert.Equal(ArrowHeadStyle.Tapered, ((GraphicArrow)canvas.GraphicsList.Last()).HeadStyle);
            }
            finally { window.Close(); }
        }

        [AvaloniaFact]
        public void ExplicitMultiGeometryStyle_UsesCommonFieldsAndOneUndo_NotCreationDefaults()
        {
            var defaults = SavedToolSettings.CreateDefault(ToolType.Arrow);
            defaults.ObjectColor = Colors.Orange;
            defaults.LineWidth = 3;
            defaults.DashStyle = LineDashStyle.Solid;
            var canvas = new DrawingCanvas { ToolSettingsResolver = _ => defaults, KeepDrawingToolSelected = true, Tool = ToolType.Arrow };
            var window = Host(canvas);
            try
            {
                var a = new GraphicArrow(Colors.Red, 2, new Point(90, 90), new Point(230, 160));
                var b = new GraphicLine(Colors.Green, 5, new Point(100, 240), new Point(230, 320));
                var untouched = new GraphicRectangle(Colors.Purple, 7, new Rect(450, 90, 140, 80));
                canvas.GraphicsList.Add(a);
                canvas.GraphicsList.Add(b);
                canvas.GraphicsList.Add(untouched);
                canvas.AddCommandToHistory(false);
                void SelectPair(GraphicBase first, GraphicBase second)
                {
                    Draw(canvas, window, BodyPoint(first), BodyPoint(first));
                    RealDrag(canvas, window, BodyPoint(second), BodyPoint(second), KeyModifiers.Control);
                    Dispatcher.UIThread.RunJobs();
                    Assert.Equal(2, canvas.SelectedCount);
                    Assert.Equal(ToolType.Arrow, canvas.Tool);
                    Assert.Equal("Selection", canvas.SubjectType);
                    Assert.Equal("Multiple", canvas.SubjectName);
                    Assert.Equal(Skill.Color | Skill.Stroke | Skill.DashStyle | Skill.Shadow, canvas.SubjectSkill);
                }
                SelectPair(a, b);
                Assert.Equal(Colors.Red, canvas.ObjectColor);
                int history = 0;
                canvas.HistoryAppended += (_, _) => ++history;
                // The picker can choose the first object's current color. Still update the
                // other selected object, even though no styled-property change would fire.
                canvas.ObjectColor = Colors.Red;
                Assert.Equal(Colors.Red, a.ObjectColor);
                Assert.Equal(Colors.Red, b.ObjectColor);
                Assert.Equal(Colors.Orange, defaults.ObjectColor);
                Assert.Equal(Colors.Purple, untouched.ObjectColor);
                Assert.Equal(1, history);
                canvas.Undo();
                a = Assert.IsType<GraphicArrow>(canvas.GraphicsList[0]);
                b = Assert.IsType<GraphicLine>(canvas.GraphicsList[1]);
                Assert.Equal(Colors.Red, a.ObjectColor);
                Assert.Equal(Colors.Green, b.ObjectColor);
                canvas.Redo();
                a = Assert.IsType<GraphicArrow>(canvas.GraphicsList[0]);
                b = Assert.IsType<GraphicLine>(canvas.GraphicsList[1]);
                Assert.Equal(Colors.Red, b.ObjectColor);

                canvas.UnselectAll();
                SelectPair(a, b);
                // The numeric spinner/drop-down writes a styled property, distinct from
                // the color picker's reflection-based CLR setter above.
                canvas.SetCurrentValue(DrawingCanvas.LineWidthProperty, 9d);
                Assert.Equal(9d, a.LineWidth);
                Assert.Equal(9d, b.LineWidth);
                canvas.SetCurrentValue(DrawingCanvas.DashStyleProperty, LineDashStyle.Dashed);
                Assert.Equal(LineDashStyle.Dashed, a.DashStyle);
                Assert.Equal(LineDashStyle.Dashed, b.DashStyle);
                Assert.Equal(7d, canvas.GraphicsList[2].LineWidth);
                Assert.Equal(3d, defaults.LineWidth);
                Assert.Equal(LineDashStyle.Solid, defaults.DashStyle);
                // A fresh creation must synchronously rebind defaults after the group
                // selection is cleared. It must not inherit the selected stroke's style.
                RealDrag(canvas, window, new Point(460, 300), new Point(620, 370));
                var fresh = Assert.IsType<GraphicArrow>(canvas.GraphicsList.Last());
                Assert.Equal(Colors.Orange, fresh.ObjectColor);
                Assert.Equal(3d, fresh.LineWidth);
                Assert.Equal(LineDashStyle.Solid, fresh.DashStyle);
                Assert.False(fresh.IsSelected);
                Assert.Equal(ToolType.Arrow, canvas.Tool);

                SelectPair(a, b);
                canvas.UnselectAll(); // selection validation is still queued
                canvas.ObjectColor = Colors.Black; // stale selection control action
                Assert.Equal(Colors.Orange, defaults.ObjectColor);
                Assert.Equal(Colors.Red, a.ObjectColor);
                Assert.Equal(Colors.Red, b.ObjectColor);
            }
            finally { window.Close(); }
        }

        [AvaloniaFact]
        public void MultiGeometryStyle_MixedOrLockedSelectionNeverFallsBackToCreationDefaults()
        {
            var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".png");
            using (var pixels = new SKBitmap(8, 8))
            {
                pixels.Erase(SKColors.White);
                using var bitmap = SKImage.FromBitmap(pixels);
                using var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 100);
                using var stream = File.Create(path);
                encoded.SaveTo(stream);
            }
            var defaults = SavedToolSettings.CreateDefault(ToolType.Rectangle);
            defaults.ObjectColor = Colors.Orange;
            var canvas = new DrawingCanvas { ToolSettingsResolver = _ => defaults, KeepDrawingToolSelected = true, Tool = ToolType.Rectangle };
            var window = Host(canvas);
            try
            {
                var outlined = new GraphicRectangle(Colors.Red, 2, new Rect(80, 80, 150, 100));
                var filled = new GraphicFilledRectangle(Colors.Green, new Rect(80, 260, 150, 100));
                var image = new GraphicImage(path, new Rect(430, 80, 80, 80), default);
                canvas.GraphicsList.Add(outlined);
                canvas.GraphicsList.Add(filled);
                canvas.GraphicsList.Add(image);
                canvas.AddCommandToHistory(false);
                Draw(canvas, window, BodyPoint(outlined), BodyPoint(outlined));
                RealDrag(canvas, window, BodyPoint(filled), BodyPoint(filled), KeyModifiers.Control);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(2, canvas.SelectedCount);
                Assert.Equal(Skill.Color | Skill.Radius, canvas.SubjectSkill);
                canvas.ObjectColor = Colors.Blue;
                Assert.Equal(Colors.Blue, outlined.ObjectColor);
                Assert.Equal(Colors.Blue, filled.ObjectColor);
                Assert.Equal(Colors.Orange, defaults.ObjectColor);

                canvas.SetPanelSelection(image, true);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(3, canvas.SelectedCount);
                Assert.Equal("Selection", canvas.SubjectType);
                Assert.Equal(Skill.None, canvas.SubjectSkill);
                Assert.Equal(Colors.Orange, defaults.ObjectColor);

                canvas.SetPanelSelection(image, true);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(Skill.Color | Skill.Radius, canvas.SubjectSkill);
                canvas.ToggleLocked(filled);
                Assert.Equal(Skill.None, canvas.SubjectSkill);
                Assert.Equal(Colors.Blue, filled.ObjectColor);
                Assert.Equal(Colors.Orange, defaults.ObjectColor);
                canvas.ToggleLocked(filled);
                Assert.Equal(Skill.Color | Skill.Radius, canvas.SubjectSkill);
            }
            finally
            {
                window.Close();
                File.Delete(path);
            }
        }

        [AvaloniaTheory]
        [InlineData(ToolType.Rectangle)]
        [InlineData(ToolType.FilledRectangle)]
        [InlineData(ToolType.Ellipse)]
        [InlineData(ToolType.Line)]
        [InlineData(ToolType.Arrow)]
        [InlineData(ToolType.Measure)]
        public void SkiaRoutedClick_OnEachGeometryType_ChangesOnlyItsSupportedStyle(ToolType tool)
        {
            var defaults = SavedToolSettings.CreateDefault(tool);
            defaults.ObjectColor = Colors.Red;
            defaults.LineWidth = 3;
            defaults.DashStyle = LineDashStyle.Solid;
            var canvas = new DrawingCanvas { ToolSettingsResolver = _ => defaults, KeepDrawingToolSelected = true, Tool = tool };
            var window = Host(canvas);
            try
            {
                RealDrag(canvas, window, new Point(100, 90), new Point(230, 180));
                RealDrag(canvas, window, new Point(400, 90), new Point(540, 180));
                Dispatcher.UIThread.RunJobs();
                var shape = canvas.GraphicsList[0];
                var other = canvas.GraphicsList[1];
                Assert.False(shape.IsSelected);
                Assert.False(other.IsSelected);
                var otherWidth = other.LineWidth;
                var otherDash = other.DashStyle;

                // This suite uses actual Skia hit-test geometry, unlike the UI-only mock.
                Draw(canvas, window, BodyPoint(shape), BodyPoint(shape));
                Assert.Same(shape, Assert.Single(canvas.GraphicsList.SelectedItems));
                Assert.Equal(tool, canvas.Tool);
                var skills = canvas.SubjectSkill;
                Assert.True(skills.HasFlag(Skill.Color));
                canvas.ObjectColor = Colors.Blue; // color picker setter
                if (skills.HasFlag(Skill.Stroke))
                {
                    canvas.SetCurrentValue(DrawingCanvas.LineWidthProperty, 8d);
                    Assert.Equal(8d, shape.LineWidth);
                }
                if (skills.HasFlag(Skill.DashStyle))
                {
                    canvas.SetCurrentValue(DrawingCanvas.DashStyleProperty, LineDashStyle.Dashed);
                    Assert.Equal(LineDashStyle.Dashed, shape.DashStyle);
                }
                Assert.Equal(Colors.Blue, shape.ObjectColor);
                Assert.Equal(Colors.Red, other.ObjectColor);
                Assert.Equal(otherWidth, other.LineWidth);
                Assert.Equal(otherDash, other.DashStyle);
                Assert.Equal(Colors.Red, defaults.ObjectColor);
                Assert.Equal(3d, defaults.LineWidth);
                Assert.Equal(LineDashStyle.Solid, defaults.DashStyle);
                RealDrag(canvas, window, new Point(400, 300), new Point(540, 410));
                var fresh = canvas.GraphicsList.Last();
                Assert.Equal(Colors.Red, fresh.ObjectColor);
                Assert.Equal(otherWidth, fresh.LineWidth);
                Assert.Equal(otherDash, fresh.DashStyle);
                Assert.False(fresh.IsSelected);
                Assert.Equal(tool, canvas.Tool);
            }
            finally { window.Close(); }
        }

        [AvaloniaTheory]
        [InlineData(ToolType.Rectangle)]
        [InlineData(ToolType.Ellipse)]
        [InlineData(ToolType.Line)]
        [InlineData(ToolType.Arrow)]
        [InlineData(ToolType.Measure)]
        public void Geometry_shadow_setting_creates_shadowless_shape_and_edits_selection_without_changing_default(ToolType tool)
        {
            var settings = SavedToolSettings.CreateDefault(tool);
            var canvas = new DrawingCanvas { ToolSettingsResolver = _ => settings, KeepDrawingToolSelected = true, Tool = tool };
            var window = Host(canvas);
            try
            {
                Assert.True(canvas.ShapeShadow);
                canvas.SetCurrentValue(DrawingCanvas.ShapeShadowProperty, false);
                Assert.False(settings.DropShadowEffect);
                RealDrag(canvas, window, new Point(90, 90), new Point(210, 170));
                var shape = Assert.Single(canvas.GraphicsList);
                Assert.False(shape.DropShadowEffect);
                var center = BodyPoint(shape);
                Draw(canvas, window, center, center);
                Assert.Same(shape, Assert.Single(canvas.GraphicsList.SelectedItems));
                Assert.Equal(tool, canvas.Tool);
                Assert.True(canvas.HasStyleSubject);
                canvas.SetCurrentValue(DrawingCanvas.ShapeShadowProperty, true);
                Assert.True(shape.DropShadowEffect);
                Assert.False(settings.DropShadowEffect);

                canvas.Undo();
                Assert.False(Assert.Single(canvas.GraphicsList).DropShadowEffect);
                canvas.Redo();
                Assert.True(Assert.Single(canvas.GraphicsList).DropShadowEffect);

                // Re-select the edited shape before drawing on empty space, without pumping
                // the render queue between mouse events.
                Draw(canvas, window, center, center);
                Dispatcher.UIThread.RunJobs(); // selection is delivered at the next render pass
                Assert.Single(canvas.GraphicsList.SelectedItems);
                Assert.True(canvas.ShapeShadow);
                canvas.KeepDrawingToolSelected = false;
                Assert.False(canvas.ShapeShadow); // the non-repeating tool edits its defaults
                canvas.KeepDrawingToolSelected = true;
                Assert.True(canvas.ShapeShadow);
                canvas.SetCurrentValue(DrawingCanvas.ObjectColorProperty, Colors.Blue);
                canvas.SetCurrentValue(DrawingCanvas.LineWidthProperty, 1d);
                RealDrag(canvas, window, new Point(320, 280), new Point(410, 340));
                Assert.Equal(new[] { true, false }, canvas.GraphicsList.Select(g => g.DropShadowEffect));
                Assert.Equal(Colors.Blue, canvas.GraphicsList[0].ObjectColor);
                Assert.Equal(1d, canvas.GraphicsList[0].LineWidth);
                Assert.Equal(settings.ObjectColor, canvas.GraphicsList[1].ObjectColor);
                Assert.Equal(settings.LineWidth, canvas.GraphicsList[1].LineWidth);
                Assert.NotEqual(Colors.Blue, settings.ObjectColor);
                Assert.NotEqual(1d, settings.LineWidth);
            }
            finally { window.Close(); }
        }

        [AvaloniaFact]
        public void Shadow_setting_does_not_change_filled_rectangle_or_overlay_defaults()
        {
            var settings = new SavedToolSettings { DropShadowEffect = false };
            var canvas = new DrawingCanvas { ToolSettingsResolver = _ => settings, IsOverlayMode = true, Tool = ToolType.Rectangle };
            var window = Host(canvas);
            try
            {
                RealDrag(canvas, window, new Point(90, 90), new Point(210, 170));
                Assert.True(Assert.Single(canvas.GraphicsList).DropShadowEffect);
                canvas.Tool = ToolType.FilledRectangle;
                settings.DropShadowEffect = true;
                RealDrag(canvas, window, new Point(320, 280), new Point(410, 340));
                Assert.False(canvas.GraphicsList.Last().DropShadowEffect);
                Assert.False(GraphicFilledRectangle.CreateRegionCover(Colors.Black, new Rect(0, 0, 10, 10)).DropShadowEffect);
            }
            finally { window.Close(); }
        }

        private static Point BodyPoint(GraphicBase graphic) => graphic switch
        {
            GraphicLine line => line.LineStart + (line.LineEnd - line.LineStart) * 0.25,
            GraphicRectangle rect => rect.UnrotatedBounds.Center,
            _ => throw new ArgumentException("not a geometric annotation", nameof(graphic)),
        };

        private static void RealDrag(DrawingCanvas canvas, Window window, Point from, Point to,
            KeyModifiers modifiers = KeyModifiers.None)
        {
            var pointer = Pointer();
            Press(canvas, window, pointer, from, modifiers: modifiers);
            Move(canvas, window, pointer, to, modifiers: modifiers);
            Release(canvas, window, pointer, to);
        }

        [AvaloniaTheory]
        [InlineData(ToolType.Rectangle, ToolType.FilledRectangle, typeof(GraphicRectangle), typeof(GraphicFilledRectangle))]
        [InlineData(ToolType.FilledRectangle, ToolType.Ellipse, typeof(GraphicFilledRectangle), typeof(GraphicEllipse))]
        [InlineData(ToolType.Ellipse, ToolType.Line, typeof(GraphicEllipse), typeof(GraphicLine))]
        [InlineData(ToolType.Line, ToolType.Arrow, typeof(GraphicLine), typeof(GraphicArrow))]
        [InlineData(ToolType.Arrow, ToolType.Measure, typeof(GraphicArrow), typeof(GraphicMeasure))]
        [InlineData(ToolType.Measure, ToolType.Rectangle, typeof(GraphicMeasure), typeof(GraphicRectangle))]
        public void Geometry_tool_creates_moves_and_resizes_existing_other_kind_with_undo_redo(
            ToolType existingTool, ToolType activeTool, Type existingType, Type activeType)
        {
            var canvas = new DrawingCanvas { KeepDrawingToolSelected = true, Tool = existingTool };
            var window = Host(canvas);
            window.KeyBindings.Add(canvas.CommandUndo.CreateKeyBinding());
            window.KeyBindings.Add(canvas.CommandRedo.CreateKeyBinding());
            try
            {
                RealDrag(canvas, window, new Point(90, 90), new Point(210, 170));
                var graphic = Assert.Single(canvas.GraphicsList);
                Assert.IsType(existingType, graphic);
                Assert.False(graphic.IsSelected);
                var id = graphic.Id;
                canvas.Tool = activeTool;
                var original = UndoManager.SerializeDocument(canvas);
                var bounds = graphic.Bounds;
                var body = BodyPoint(graphic);
                Move(canvas, window, Pointer(), body, down: false);
                Assert.Same(graphic, canvas.HoveredGraphic);
                Assert.Same(CursorResources.Move, canvas.Cursor);

                // A click selects but never creates a second object or writes a history step.
                Draw(canvas, window, body, body);
                Assert.Same(graphic, Assert.Single(canvas.GraphicsList.SelectedItems));
                Assert.Single(canvas.GraphicsList);
                Assert.Empty(UndoManager.GetChangedNodes(original, UndoManager.SerializeDocument(canvas)));
                Assert.Equal(activeTool, canvas.Tool);

                var delta = new Vector(35, 40);
                RealDrag(canvas, window, body, body + delta);
                var moved = UndoManager.SerializeDocument(canvas);
                Assert.Equal(bounds.X + delta.X, graphic.Bounds.X, 5);
                Assert.Equal(bounds.Y + delta.Y, graphic.Bounds.Y, 5);
                Assert.Equal(id, graphic.Id);
                Assert.True(graphic.IsSelected);
                Assert.Single(canvas.GraphicsList);
                KeyStroke(window, Key.Z, RawInputModifiers.Control, PhysicalKey.Z, "z");
                Assert.Empty(UndoManager.GetChangedNodes(original, UndoManager.SerializeDocument(canvas)));
                KeyStroke(window, Key.Y, RawInputModifiers.Control, PhysicalKey.Y, "y");
                Assert.Empty(UndoManager.GetChangedNodes(moved, UndoManager.SerializeDocument(canvas)));
                graphic = Assert.Single(canvas.GraphicsList);
                Assert.Equal(id, graphic.Id);
                canvas.Tool = activeTool;
                var movedBody = BodyPoint(graphic);
                Draw(canvas, window, movedBody, movedBody);
                var dpi = canvas.CanvasUiElementScale;
                var handleNumber = graphic is GraphicLine ? 2 : 5;
                var handle = graphic.GetHandle(handleNumber, dpi);
                if (graphic is GraphicRectangle rectangle)
                    handle = rectangle.ApplyRotation(handle);
                Move(canvas, window, Pointer(), handle, down: false);
                Assert.Same(graphic, canvas.HoveredGraphic);
                Assert.Same(graphic.GetHandleCursor(handleNumber), canvas.Cursor);
                RealDrag(canvas, window, handle, handle + new Vector(45, 30));
                Assert.NotEqual(bounds.Width, graphic.Bounds.Width);
                var resized = UndoManager.SerializeDocument(canvas);
                Assert.Single(canvas.GraphicsList);
                Assert.Equal(activeTool, canvas.Tool);
                KeyStroke(window, Key.Z, RawInputModifiers.Control, PhysicalKey.Z, "z");
                Assert.Empty(UndoManager.GetChangedNodes(moved, UndoManager.SerializeDocument(canvas)));
                KeyStroke(window, Key.Y, RawInputModifiers.Control, PhysicalKey.Y, "y");
                Assert.Empty(UndoManager.GetChangedNodes(resized, UndoManager.SerializeDocument(canvas)));

                // The selected toolbar tool remains the creation tool in free space and uses its
                // own shape type, not the type that the pointer just moved/resized.
                Move(canvas, window, Pointer(), new Point(480, 330), down: false);
                Assert.Null(canvas.HoveredGraphic);
                Assert.NotSame(CursorResources.Move, canvas.Cursor);
                RealDrag(canvas, window, new Point(480, 330), new Point(590, 420));
                Assert.Equal(2, canvas.Count);
                Assert.IsType(activeType, canvas.GraphicsList[1]);
                Assert.Equal(activeTool, canvas.Tool);
                Assert.False(canvas.GraphicsList[1].IsSelected);
                KeyStroke(window, Key.Z, RawInputModifiers.Control, PhysicalKey.Z, "z");
                Assert.Empty(UndoManager.GetChangedNodes(resized, UndoManager.SerializeDocument(canvas)));
                KeyStroke(window, Key.Z, RawInputModifiers.Control, PhysicalKey.Z, "z");
                Assert.Empty(UndoManager.GetChangedNodes(moved, UndoManager.SerializeDocument(canvas)));
                KeyStroke(window, Key.Z, RawInputModifiers.Control, PhysicalKey.Z, "z");
                Assert.Empty(UndoManager.GetChangedNodes(original, UndoManager.SerializeDocument(canvas)));
                KeyStroke(window, Key.Z, RawInputModifiers.Control, PhysicalKey.Z, "z");
                Assert.Empty(canvas.GraphicsList); // click selections introduced no undo step
            }
            finally { window.Close(); }
        }

        [AvaloniaFact]
        public void Geometry_delegation_never_moves_bitmap_text_and_locked_or_covered_shapes()
        {
            var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".png");
            using (var pixels = new SKBitmap(8, 8))
            {
                pixels.Erase(SKColors.White);
                using var image = SKImage.FromBitmap(pixels);
                using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
                using var stream = File.Create(path);
                encoded.SaveTo(stream);
            }
            var canvas = new DrawingCanvas { KeepDrawingToolSelected = true, Tool = ToolType.Arrow };
            var window = Host(canvas);
            try
            {
                var background = new GraphicImage(path, new Rect(0, 0, 600, 450), new PixelRect()) { IsSelected = true };
                var rect = new GraphicRectangle(Colors.Red, 2, new Rect(60, 60, 100, 80)) { IsSelected = true };
                var text = new GraphicText(canvas, new Point(250, 50)) { Body = "A" , IsSelected = true };
                var locked = new GraphicRectangle(Colors.Blue, 2, new Rect(250, 170, 80, 60)) { Locked = true, IsSelected = true };
                var underCover = new GraphicRectangle(Colors.Red, 2, new Rect(80, 300, 90, 70));
                var cover = GraphicFilledRectangle.CreateRegionCover(Colors.White, underCover.UnrotatedBounds);
                canvas.GraphicsList.Add(background);
                canvas.GraphicsList.Add(rect);
                canvas.GraphicsList.Add(text);
                canvas.GraphicsList.Add(locked);
                canvas.GraphicsList.Add(underCover);
                canvas.GraphicsList.Add(cover);
                canvas.AddCommandToHistory(false);
                var imageBefore = background.UnrotatedBounds;
                var textBefore = text.UnrotatedBounds;
                var lockedBefore = locked.UnrotatedBounds;
                var coveredBefore = underCover.UnrotatedBounds;
                var rectBefore = rect.UnrotatedBounds;
                RealDrag(canvas, window, BodyPoint(rect), BodyPoint(rect) + new Vector(25, 30), KeyModifiers.Control);
                Assert.Equal(rectBefore.X + 25, rect.Left, 5);
                Assert.Equal(rectBefore.Y + 30, rect.Top, 5);
                Assert.Equal(imageBefore, background.UnrotatedBounds);
                Assert.Equal(textBefore, text.UnrotatedBounds);
                Assert.Equal(lockedBefore, locked.UnrotatedBounds);
                Assert.Same(rect, Assert.Single(canvas.GraphicsList.SelectedItems));

                // The opaque cut cover hides the original object beneath it. Neither the cover
                // nor that hidden object is a hit/drawing-selection target.
                var point = BodyPoint(underCover);
                Move(canvas, window, Pointer(), point, down: false);
                Assert.Null(canvas.HoveredGraphic);
                RealDrag(canvas, window, point, point + new Vector(30, 20));
                Assert.IsType<GraphicArrow>(canvas.GraphicsList.Last());
                Assert.Equal(coveredBefore, underCover.UnrotatedBounds);
                Assert.Equal(coveredBefore, cover.UnrotatedBounds);
                Assert.False(cover.IsSelected);
                var count = canvas.Count;
                var lockedPoint = BodyPoint(locked);
                Move(canvas, window, Pointer(), lockedPoint, down: false);
                Assert.Null(canvas.HoveredGraphic);
                RealDrag(canvas, window, lockedPoint, lockedPoint + new Vector(30, 20));
                Assert.Equal(count + 1, canvas.Count);
                Assert.Equal(lockedBefore, locked.UnrotatedBounds);
                Assert.True(locked.Locked);
                var imagePoint = new Point(430, 300);
                Move(canvas, window, Pointer(), imagePoint, down: false);
                Assert.Null(canvas.HoveredGraphic);
                RealDrag(canvas, window, imagePoint, imagePoint + new Vector(50, 25));
                Assert.IsType<GraphicArrow>(canvas.GraphicsList.Last());
                Assert.Equal(imageBefore, background.UnrotatedBounds);
            }
            finally { window.Close(); File.Delete(path); }
        }

        [AvaloniaTheory]
        [InlineData(false, false)]
        [InlineData(true, true)]
        public void One_shot_and_overlay_keep_original_drawing_behavior(bool overlay, bool persistent)
        {
            var canvas = new DrawingCanvas { IsOverlayMode = overlay, KeepDrawingToolSelected = persistent, Tool = ToolType.Rectangle };
            var window = Host(canvas);
            try
            {
                RealDrag(canvas, window, new Point(80, 80), new Point(200, 190));
                var first = Assert.Single(canvas.GraphicsList);
                var before = first.Bounds;
                canvas.Tool = ToolType.Arrow;
                var point = BodyPoint(first);
                RealDrag(canvas, window, point, point + new Vector(40, 30));
                Assert.Equal(2, canvas.Count);
                Assert.Equal(before, first.Bounds);
                Assert.IsType<GraphicArrow>(canvas.GraphicsList[1]);
            }
            finally { window.Close(); }
        }

        [AvaloniaTheory]
        [InlineData(ToolType.Brush)]
        [InlineData(ToolType.Highlighter)]
        public void Freehand_drawing_on_geometry_does_not_select_or_move_it(ToolType tool)
        {
            var canvas = new DrawingCanvas { KeepDrawingToolSelected = true, Tool = ToolType.Rectangle };
            var window = Host(canvas);
            try
            {
                RealDrag(canvas, window, new Point(80, 80), new Point(200, 190));
                var first = Assert.Single(canvas.GraphicsList);
                var before = first.Bounds;
                canvas.Tool = tool;
                RealDrag(canvas, window, BodyPoint(first), BodyPoint(first) + new Vector(40, 20));
                Assert.Equal(2, canvas.Count);
                Assert.Equal(before, first.Bounds);
                Assert.IsAssignableFrom<GraphicBrush>(canvas.GraphicsList[1]);
                Assert.Equal(tool, canvas.Tool);
            }
            finally { window.Close(); }
        }

        [AvaloniaFact]
        public void Delegated_geometry_move_can_escape_undo_mid_drag_and_switch_tool_without_a_stale_gesture()
        {
            var canvas = new DrawingCanvas { KeepDrawingToolSelected = true, Tool = ToolType.Rectangle };
            var window = Host(canvas);
            window.KeyBindings.Add(canvas.CommandUndo.CreateKeyBinding());
            window.KeyBindings.Add(canvas.CommandRedo.CreateKeyBinding());
            try
            {
                RealDrag(canvas, window, new Point(100, 100), new Point(200, 180));
                var graphic = Assert.Single(canvas.GraphicsList);
                canvas.Tool = ToolType.Line;
                var initial = UndoManager.SerializeDocument(canvas);
                var point = BodyPoint(graphic);
                var pointer = Pointer();
                Press(canvas, window, pointer, point);
                Move(canvas, window, pointer, point + new Vector(40, 35));
                canvas.CancelCurrentOperation(); // pointer semantics: finish/record current move
                Assert.False(canvas.IsToolDragActive);
                Assert.False(canvas.IsMouseCaptured);
                Assert.Equal(ToolType.Line, canvas.Tool);
                Release(canvas, window, pointer, point + new Vector(60, 40));
                Assert.Single(canvas.GraphicsList);
                KeyStroke(window, Key.Z, RawInputModifiers.Control, PhysicalKey.Z, "z");
                Assert.Empty(UndoManager.GetChangedNodes(initial, UndoManager.SerializeDocument(canvas)));

                // The pending delegated movement is committed before Undo, then the remaining
                // physical drag/release is consumed, so it cannot change the restored object.
                graphic = Assert.Single(canvas.GraphicsList);
                point = BodyPoint(graphic);
                pointer = Pointer();
                Press(canvas, window, pointer, point);
                Move(canvas, window, pointer, point + new Vector(40, 35));
                KeyStroke(window, Key.Z, RawInputModifiers.Control, PhysicalKey.Z, "z");
                Move(canvas, window, pointer, point + new Vector(90, 80));
                Release(canvas, window, pointer, point + new Vector(90, 80));
                Assert.False(canvas.IsMouseCaptured);
                Assert.Empty(UndoManager.GetChangedNodes(initial, UndoManager.SerializeDocument(canvas)));
                KeyStroke(window, Key.Y, RawInputModifiers.Control, PhysicalKey.Y, "y");
                Assert.NotEmpty(UndoManager.GetChangedNodes(initial, UndoManager.SerializeDocument(canvas)));

                graphic = Assert.Single(canvas.GraphicsList);
                point = BodyPoint(graphic);
                pointer = Pointer();
                Press(canvas, window, pointer, point);
                Move(canvas, window, pointer, point + new Vector(25, 25));
                canvas.Tool = ToolType.Ellipse;
                Assert.False(canvas.IsToolDragActive);
                Assert.False(canvas.IsMouseCaptured);
                Release(canvas, window, pointer, point + new Vector(25, 25));
                Assert.Equal(ToolType.Ellipse, canvas.Tool);
                Assert.Single(canvas.GraphicsList);
                RealDrag(canvas, window, new Point(420, 320), new Point(500, 400));
                Assert.Equal(2, canvas.Count);
                Assert.IsType<GraphicEllipse>(canvas.GraphicsList[1]);
            }
            finally { window.Close(); }
        }

        [AvaloniaFact]
        public void Geometry_delegation_capture_loss_and_right_click_consume_the_stale_left_release()
        {
            var canvas = new DrawingCanvas { KeepDrawingToolSelected = true, Tool = ToolType.Rectangle };
            var window = Host(canvas);
            try
            {
                RealDrag(canvas, window, new Point(90, 90), new Point(210, 170));
                var graphic = Assert.Single(canvas.GraphicsList);
                var initial = UndoManager.SerializeDocument(canvas);
                canvas.Tool = ToolType.Line;
                var point = BodyPoint(graphic);
                var pointer = Pointer();
                Press(canvas, window, pointer, point);
                Move(canvas, window, pointer, point + new Vector(25, 30));
                // The actual pointer relinquishes capture (e.g. another control takes it).
                pointer.Capture(null);
                Dispatcher.UIThread.RunJobs();
                Assert.False(canvas.IsToolDragActive);
                Assert.False(canvas.IsMouseCaptured);
                var moved = UndoManager.SerializeDocument(canvas);
                Assert.NotEmpty(UndoManager.GetChangedNodes(initial, moved));
                Release(canvas, window, pointer, point + new Vector(70, 60));
                Assert.Empty(UndoManager.GetChangedNodes(moved, UndoManager.SerializeDocument(canvas)));
                Assert.Equal(ToolType.Line, canvas.Tool);
                canvas.Undo();
                Assert.Empty(UndoManager.GetChangedNodes(initial, UndoManager.SerializeDocument(canvas)));

                graphic = Assert.Single(canvas.GraphicsList);
                point = BodyPoint(graphic);
                pointer = Pointer();
                Press(canvas, window, pointer, point);
                var destination = point + new Vector(30, 25);
                Move(canvas, window, pointer, destination);
                // Open the right-click selection/menu while the physical left press is held.
                var surface = canvas.Children[0];
                Point root = canvas.TranslatePoint(destination, window) ?? destination;
                surface.RaiseEvent(new PointerPressedEventArgs(surface, pointer, window, root, 0,
                    new PointerPointProperties(RawInputModifiers.LeftMouseButton | RawInputModifiers.RightMouseButton,
                        PointerUpdateKind.RightButtonPressed), KeyModifiers.None, 1));
                Assert.False(canvas.IsToolDragActive);
                Assert.False(canvas.IsMouseCaptured);
                Assert.True(graphic.IsSelected);
                var rightClickMove = UndoManager.SerializeDocument(canvas);
                Release(canvas, window, pointer, destination);
                Assert.True(graphic.IsSelected); // stale release cannot clear the context-menu subject
                Assert.Empty(UndoManager.GetChangedNodes(rightClickMove, UndoManager.SerializeDocument(canvas)));
                Assert.Equal(ToolType.Line, canvas.Tool);
                Assert.Single(canvas.GraphicsList);
                canvas.Undo();
                Assert.Empty(UndoManager.GetChangedNodes(initial, UndoManager.SerializeDocument(canvas)));
            }
            finally { window.Close(); }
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

                // Ordinary text first exits to its frame; a separate press starts another
                // annotation. Notes and count retain their old one-click repeat workflow.
                Draw(canvas, window, new Point(400, 300), new Point(400, 300));
                Dispatcher.UIThread.RunJobs();
                if (tool == ToolType.Text)
                {
                    Assert.False(canvas.IsTextEditing);
                    Assert.True(((GraphicText)Assert.Single(canvas.GraphicsList)).IsSelected);
                    Draw(canvas, window, new Point(400, 300), new Point(400, 300));
                    Dispatcher.UIThread.RunJobs();
                }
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
                Assert.Equal(tool == ToolType.Text ? 1 : 0, canvas.SelectedCount);
                canvas.Undo();
                Assert.Single(canvas.GraphicsList);
                Assert.Equal("12", ((GraphicText)canvas.GraphicsList[0]).Body);
                Assert.Equal(tool, canvas.Tool);
            }
            finally { window.Close(); }
        }

        [AvaloniaTheory]
        [InlineData(ToolType.Text)]
        [InlineData(ToolType.StickyNote)]
        public async Task Persistent_text_tool_selects_moves_and_reedits_annotation_then_creates_another(ToolType tool)
        {
            var canvas = new DrawingCanvas { KeepDrawingToolSelected = true, Tool = tool };
            var window = Host(canvas);
            // Same canvas commands and gestures the EditorWindow binds (with its separate
            // edit-focus gate). The test invokes Ctrl+Z/Ctrl+Y through routed input after edits.
            window.KeyBindings.Add(canvas.CommandUndo.CreateKeyBinding());
            window.KeyBindings.Add(canvas.CommandRedo.CreateKeyBinding());
            try
            {
                // A background graphic mimics the screenshot: text creation over it must
                // still work rather than selecting that graphic.
                var background = new GraphicFilledRectangle(Colors.Gray, new Rect(0, 0, 700, 500));
                canvas.GraphicsList.Add(background);
                canvas.AddCommandToHistory(false);
                Draw(canvas, window, new Point(100, 100), new Point(100, 100));
                Assert.True(canvas.IsTextEditing);
                await PasteAndCommit(window, "Первый текст").ConfigureAwait(true);
                Assert.False(canvas.IsTextEditing);
                var text = Assert.IsAssignableFrom<GraphicText>(canvas.GraphicsList[1]);
                Assert.Equal("Первый текст", text.Body);
                Assert.Equal(2, canvas.Count);
                var before = text.UnrotatedBounds;
                // Centered creation can have fractional edges; UnrotatedBounds is rounded.
                var beforeLeft = text.Left;
                var beforeTop = text.Top;
                var point = before.Center;
                var target = point + new Vector(60, 40);
                var pointer = Pointer();
                var moveModifier = tool == ToolType.Text ? KeyModifiers.Control : KeyModifiers.None;
                Press(canvas, window, pointer, point, modifiers:moveModifier);
                Assert.True(text.IsSelected);
                Assert.False(canvas.IsTextEditing);
                Move(canvas, window, pointer, target, modifiers:moveModifier);
                Release(canvas, window, pointer, target);
                Assert.Equal(2, canvas.Count);
                Assert.Equal(tool, canvas.Tool);
                Assert.Equal(beforeLeft + 60, text.Left, 5);
                Assert.Equal(beforeTop + 40, text.Top, 5);
                Assert.True(text.IsSelected);
                KeyStroke(window, Key.Z, RawInputModifiers.Control, PhysicalKey.Z, "z");
                var undone = Assert.IsAssignableFrom<GraphicText>(canvas.GraphicsList[1]);
                Assert.Equal(before, undone.UnrotatedBounds);
                Assert.Equal(beforeLeft, undone.Left, 5);
                Assert.Equal(beforeTop, undone.Top, 5);
                KeyStroke(window, Key.Y, RawInputModifiers.Control, PhysicalKey.Y, "y");
                var redone = Assert.IsAssignableFrom<GraphicText>(canvas.GraphicsList[1]);
                Assert.Equal(beforeLeft + 60, redone.Left, 5);
                Assert.Equal(beforeTop + 40, redone.Top, 5);
                Assert.Equal(tool, canvas.Tool);

                // A double-click at the existing body is editing rather than producing a fresh
                // annotation. Retype by the actual clipboard and keyboard, then create another.
                Draw(canvas, window, redone.UnrotatedBounds.Center, redone.UnrotatedBounds.Center, clicks: 2);
                Dispatcher.UIThread.RunJobs();
                Assert.True(canvas.IsTextEditing);
                Assert.Equal("Первый текст", Assert.Single(canvas.Children.OfType<TextBox>()).Text);
                await PasteAndCommit(window, "Изменённый текст").ConfigureAwait(true);
                Assert.Equal(2, canvas.Count);
                Assert.Equal("Изменённый текст", ((GraphicText)canvas.GraphicsList[1]).Body);
                Draw(canvas, window, new Point(500, 300), new Point(500, 300));
                Assert.True(canvas.IsTextEditing);
                await PasteAndCommit(window, "Второй текст").ConfigureAwait(true);
                Assert.Equal(3, canvas.Count);
                Assert.Equal(tool, canvas.Tool);
                Assert.Equal("Второй текст", ((GraphicText)canvas.GraphicsList[2]).Body);
                KeyStroke(window, Key.Z, RawInputModifiers.Control, PhysicalKey.Z, "z");
                Assert.Equal(2, canvas.Count);
                Assert.Equal("Изменённый текст", ((GraphicText)canvas.GraphicsList[1]).Body);
                Assert.Equal(tool, canvas.Tool);
                using var result = canvas.GraphicsList.DrawGraphicsToBitmap(null);
                Assert.NotNull(result);
                Assert.True(result.PixelSize.Width > 0);
            }
            finally { window.Close(); }
        }

        [AvaloniaTheory]
        [InlineData(ToolType.Text, ToolType.StickyNote)]
        [InlineData(ToolType.StickyNote, ToolType.Text)]
        public async Task Persistent_textual_tool_selects_moves_and_styles_other_textual_kind(
            ToolType existingTool, ToolType activeTool)
        {
            var defaults = new System.Collections.Generic.Dictionary<ToolType, SavedToolSettings>
            {
                [ToolType.Text] = SavedToolSettings.CreateDefault(ToolType.Text),
                [ToolType.StickyNote] = SavedToolSettings.CreateDefault(ToolType.StickyNote)
            };
            defaults[ToolType.Text].ObjectColor = Colors.Red;
            defaults[ToolType.Text].AutoFill = false;
            var canvas = new DrawingCanvas
            {
                KeepDrawingToolSelected = true, ToolSettingsResolver = tool => defaults[tool],
                Tool = existingTool
            };
            var window = Host(canvas);
            window.KeyBindings.Add(canvas.CommandUndo.CreateKeyBinding());
            window.KeyBindings.Add(canvas.CommandRedo.CreateKeyBinding());
            try
            {
                Draw(canvas, window, new Point(200, 180), new Point(200, 180));
                await PasteAndCommit(window, "Первый текст").ConfigureAwait(true);
                Assert.False(canvas.IsTextEditing);
                var graphic = Assert.IsAssignableFrom<GraphicText>(Assert.Single(canvas.GraphicsList));
                Assert.Equal(existingTool == ToolType.StickyNote, graphic is GraphicStickyNote);
                var id = graphic.Id;
                var textDefault = defaults[ToolType.Text].ObjectColor;
                var noteDefault = defaults[ToolType.StickyNote].Scale;
                var oldLeft = graphic.Left;
                var oldTop = graphic.Top;
                var before = UndoManager.SerializeDocument(canvas);
                canvas.Tool = activeTool;
                Dispatcher.UIThread.RunJobs();
                var body = graphic.UnrotatedBounds.Center;

                // Cross-family hover and click select this existing annotation instead of opening
                // a new textbox. Selection itself must not create another history operation.
                Move(canvas, window, Pointer(), body, down: false);
                Assert.Same(graphic, canvas.HoveredGraphic);
                Assert.Same(CursorResources.Move, canvas.Cursor);
                Draw(canvas, window, body, body);
                Dispatcher.UIThread.RunJobs();
                Assert.Same(graphic, Assert.Single(canvas.GraphicsList.SelectedItems));
                Assert.Equal("Selection", canvas.SubjectType);
                Assert.False(canvas.IsTextEditing);
                Assert.Empty(UndoManager.GetChangedNodes(before, UndoManager.SerializeDocument(canvas)));

                var delta = new Vector(48, 36);
                RealDrag(canvas, window, body, body + delta);
                Dispatcher.UIThread.RunJobs();
                Assert.Same(graphic, Assert.Single(canvas.GraphicsList.SelectedItems));
                Assert.Equal(oldLeft + delta.X, graphic.Left, 5);
                Assert.Equal(oldTop + delta.Y, graphic.Top, 5);
                Assert.Equal(id, graphic.Id);
                Assert.Equal(activeTool, canvas.Tool);
                var moved = UndoManager.SerializeDocument(canvas);
                void AssertRestored(System.Text.Json.Nodes.JsonObject expected)
                {
                    var actual = UndoManager.SerializeDocument(canvas);
                    // The randomized note tilt may normalize an edge by a few floating-point
                    // ulps on replay (e.g. top 99.00000000000001 -> 99.00000000000003).
                    // Require all four geometric edges to agree within 1e-10 canvas units;
                    // retain exact serialized comparison of ID, pose, body, style and all else.
                    var a = actual["Graphics"].AsArray();
                    var e = expected["Graphics"].AsArray();
                    Assert.Single(a);
                    Assert.Single(e);
                    foreach (var edge in new[] { "left", "top", "right", "bottom" })
                    {
                        Assert.True(Math.Abs(a[0][edge].GetValue<double>() - e[0][edge].GetValue<double>()) <= 1e-10,
                            $"Restored edge {edge}: {a[0][edge]} != {e[0][edge]}");
                        a[0][edge] = e[0][edge].DeepClone();
                    }
                    Assert.True(UndoManager.GetChangedNodes(expected, actual).Count == 0,
                        "Expected: " + expected.ToJsonString() + "\nActual: " + actual.ToJsonString());
                }
                KeyStroke(window, Key.Z, RawInputModifiers.Control, PhysicalKey.Z, "z");
                AssertRestored(before);
                KeyStroke(window, Key.Y, RawInputModifiers.Control, PhysicalKey.Y, "y");
                AssertRestored(moved);

                graphic = Assert.IsAssignableFrom<GraphicText>(Assert.Single(canvas.GraphicsList));
                Draw(canvas, window, graphic.UnrotatedBounds.Center, graphic.UnrotatedBounds.Center);
                Dispatcher.UIThread.RunJobs();
                Assert.Same(graphic, Assert.Single(canvas.GraphicsList.SelectedItems));
                Assert.Equal("Selection", canvas.SubjectType);
                if (graphic is GraphicStickyNote note)
                {
                    Assert.True(canvas.SubjectSkill.HasFlag(Skill.Fill));
                    Assert.True(canvas.SubjectSkill.HasFlag(Skill.Scale));
                    Assert.False(canvas.SubjectSkill.HasFlag(Skill.Color));
                    canvas.ObjectFill = Colors.DarkBlue;
                    canvas.ObjectScale = 1.4;
                    Assert.Equal(Colors.DarkBlue, note.ObjectColor);
                    Assert.Equal(GraphicStickyNote.GetInk(Colors.DarkBlue), note.TextColor);
                    Assert.Equal(1.4, note.Scale);
                }
                else
                {
                    Assert.True(canvas.SubjectSkill.HasFlag(Skill.Color));
                    Assert.True(canvas.SubjectSkill.HasFlag(Skill.Font));
                    Assert.False(canvas.SubjectSkill.HasFlag(Skill.Scale));
                    canvas.ObjectColor = Colors.Blue;
                    canvas.TextFontSize = 34;
                    Assert.Equal(Colors.Blue, graphic.Foreground);
                    Assert.Equal(34d, graphic.FontSize);
                }
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(textDefault, defaults[ToolType.Text].ObjectColor);
                Assert.Equal(noteDefault, defaults[ToolType.StickyNote].Scale);
                Assert.Equal(activeTool, canvas.Tool);

                // Double-click routes edit through the current persistent tool, regardless of
                // the annotation's own type. Then a blank click creates the active tool's type.
                Draw(canvas, window, graphic.UnrotatedBounds.Center, graphic.UnrotatedBounds.Center, clicks: 2);
                Dispatcher.UIThread.RunJobs();
                Assert.True(canvas.IsTextEditing);
                Assert.Equal("Первый текст", Assert.Single(canvas.Children.OfType<TextBox>()).Text);
                await PasteAndCommit(window, "Заменили").ConfigureAwait(true);
                Assert.False(canvas.IsTextEditing);
                Assert.Equal("Заменили", Assert.IsAssignableFrom<GraphicText>(Assert.Single(canvas.GraphicsList)).Body);
                Assert.Equal(activeTool, canvas.Tool);

                Draw(canvas, window, new Point(560, 360), new Point(560, 360));
                await PasteAndCommit(window, "Второй текст").ConfigureAwait(true);
                Assert.False(canvas.IsTextEditing);
                Assert.Equal(2, canvas.Count);
                var fresh = Assert.IsAssignableFrom<GraphicText>(canvas.GraphicsList[1]);
                Assert.Equal(activeTool == ToolType.StickyNote, fresh is GraphicStickyNote);
                Assert.Equal("Второй текст", fresh.Body);
                Assert.Equal(activeTool == ToolType.Text ? 1 : 0, canvas.SelectedCount);
                Assert.Equal(activeTool, canvas.Tool);
                if (fresh is GraphicStickyNote freshNote)
                    Assert.Equal(noteDefault, freshNote.Scale);
                else
                    Assert.Equal(textDefault, fresh.Foreground);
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
