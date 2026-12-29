using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Prisc.Config;
using Prisc.Drawing;
using Prisc.Drawing.Graphics;
using Prisc.UI.Controls.Tray;
using Prisc.UI.Dialogs.ColorPicker;
using Prisc.UI.DrawOnScreen;
using Prisc.UI.Helpers;
using Xunit;

namespace Prisc.Ui.Tests;

[Collection(HeadlessApp.Collection)]
public class OverlayPaletteSelectionTests
{
    // Use real overlay windows, the production session's grouped history, and actual
    // toolbar click events. Only the monitor enumeration/startup shell is replaced:
    // two explicit synthetic monitor rectangles work on a headless test runner.
    private sealed class Fixture : IDisposable
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private readonly SettingsRoot _oldSettings;
        // A headless window has no native HWND foreground ownership. Simulate only
        // whether this drawing session owns the keyboard; actual controls still
        // receive focus and key events through Avalonia's headless input.
        private bool _hasSessionForeground = true;
        public readonly DrawOnScreenSession Session;
        public readonly DrawOnScreenToolbar Toolbar;
        public readonly DrawOnScreenWindow[] Windows;
        public Fixture(bool two = false)
        {
            _oldSettings = SettingsRoot.Current;
            SettingsRoot.Current = new SettingsRoot();
            PriscRuAcceptanceLocalizationTests.IncludeApplicationResources();
            // HeadlessApp instantiates a fresh resource scope per test; production's static
            // ControlThemes registration belongs to the single application lifetime. Load
            // the actual tray control templates here so its buttons are on the visual tree.
            foreach (var name in new[] { "FloatingTray", "TrayButton", "TrayGrip", "TraySwatch", "TrayDotButton" })
            {
                var uri = new Uri($"avares://Prisc.Ui/Controls/Tray/{name}.axaml");
                Application.Current!.Resources.MergedDictionaries.Add(
                    new Avalonia.Markup.Xaml.Styling.ResourceInclude(uri) { Source = uri });
            }
            Session = new DrawOnScreenSession(false, () => _hasSessionForeground, _ => { });
            var sharedKeys = Field<DrawHotkeys>(Session, "_canvasHotkeys");
            Toolbar = new DrawOnScreenToolbar(Session, sharedKeys);
            typeof(DrawOnScreenSession).GetField("_toolbar", Private)!.SetValue(Session, Toolbar);
            // DrawingCanvas constructs its initial editor tool before the overlay resolver
            // is assigned. Keep the temporary SettingsRoot through window construction.
            var add = typeof(DrawOnScreenSession).GetMethod("AddOverlay", Private)!;
            Windows = Enumerable.Range(0, two ? 2 : 1).Select(i =>
            {
                var bounds = new PixelRect(i * 500, 0, 500, 380);
                var overlay = add.Invoke(Session, new object[] {
                    new DesktopScreen { Bounds = bounds, WorkingArea = bounds, IsPrimary = i == 0 }, null });
                return (DrawOnScreenWindow)overlay!.GetType().GetProperty("Window")!.GetValue(overlay)!;
            }).ToArray();
            Toolbar.Show();
            Pump();
            // Runtime styles now come from the session-local resolver. Suppress file/MRU writes.
            SettingsRoot.Current = null;
        }
        private static T Field<T>(object instance, string name) =>
            (T)instance.GetType().GetField(name, Private)!.GetValue(instance)!;
        public static void Pump()
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
            Dispatcher.UIThread.RunJobs();
        }
        private static void Click(Button b)
        {
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, b));
            Pump();
        }
        public void Color(int i) => Click(Field<List<TraySwatch>>(Toolbar, "_swatches")[i]);
        public void Size(int i) => Click(Field<List<TrayDotButton>>(Toolbar, "_sizes")[i]);
        public void Custom() => Click(Field<TraySwatch>(Toolbar, "_customColor"));
        public TrayButton Tile(ToolType tool) => Field<List<(ToolType Tool, TrayButton Button)>>(Toolbar, "_tools")
            .Single(x => x.Tool == tool).Button;
        public void PickTool(ToolType tool) => Click(Tile(tool));
        public void SettleFocus() => typeof(DrawOnScreenSession).GetMethod("OnFocusSettled", Private)!.Invoke(Session, null);
        public void LoseKeyboard()
        {
            _hasSessionForeground = false;
            SettleFocus();
        }
        public void RightClickSelectionTile()
        {
            var button = Tile(ToolType.Pointer);
            var pointer = new Avalonia.Input.Pointer(51, PointerType.Mouse, true);
            var position = button.TranslatePoint(new Point(5, 5), Toolbar)!.Value;
            button.RaiseEvent(new PointerPressedEventArgs(button, pointer, Toolbar, position, 0,
                new PointerPointProperties(RawInputModifiers.RightMouseButton, PointerUpdateKind.RightButtonPressed),
                KeyModifiers.None, 1));
            button.RaiseEvent(new PointerReleasedEventArgs(button, pointer, Toolbar, position, 16,
                new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.RightButtonReleased),
                KeyModifiers.None, MouseButton.Right));
            Pump();
        }
        public ColorDialog Picker => Field<ColorDialog>(Session, "_colorDialog");
        public DrawingCanvas Canvas(int i = 0) => Windows[i].Canvas;

        public IPointer Press(int i, Point p, KeyModifiers modifiers = KeyModifiers.None, int clicks = 1)
        {
            var canvas = Canvas(i);
            var source = canvas.Children[0];
            var pointer = new Avalonia.Input.Pointer(42, PointerType.Mouse, true);
            var root = canvas.TranslatePoint(p, Windows[i])!.Value;
            source.RaiseEvent(new PointerPressedEventArgs(source, pointer, Windows[i], root, 0,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed),
                modifiers, clicks));
            return pointer;
        }
        public void Move(int i, IPointer pointer, Point p, KeyModifiers modifiers = KeyModifiers.None)
        {
            var canvas = Canvas(i);
            var source = canvas.Children[0];
            source.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, source, pointer, Windows[i],
                canvas.TranslatePoint(p, Windows[i])!.Value, 16,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other), modifiers));
        }
        public void Release(int i, IPointer pointer, Point p, KeyModifiers modifiers = KeyModifiers.None, bool pump = true)
        {
            var canvas = Canvas(i);
            var source = canvas.Children[0];
            source.RaiseEvent(new PointerReleasedEventArgs(source, pointer, Windows[i],
                canvas.TranslatePoint(p, Windows[i])!.Value, 32,
                new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased),
                modifiers, MouseButton.Left));
            if (pump) Pump();
        }
        public void Draw(int i, Point from, Point to, KeyModifiers modifiers = KeyModifiers.None)
        {
            var pointer = Press(i, from, modifiers);
            Move(i, pointer, to, modifiers);
            Release(i, pointer, to, modifiers);
        }
        public void CtrlClick(int i, Point p, int clicks = 1) =>
            Release(i, Press(i, p, KeyModifiers.Control, clicks), p, KeyModifiers.None);
        public void Key(Key key, RawInputModifiers mods, PhysicalKey physical, string text)
        {
            Toolbar.KeyPress(key, mods, physical, text);
            Toolbar.KeyRelease(key, mods, physical, text);
            Pump();
        }
        public GraphicBase Select(int i, Point p)
        {
            Release(i, Press(i, p), p);
            return Assert.Single(Canvas(i).GraphicsList.SelectedItems);
        }
        public void Dispose()
        {
            Session.ShutdownAsync().GetAwaiter().GetResult();
            Pump();
            SettingsRoot.Current = _oldSettings;
        }
    }

    [AvaloniaFact]
    public void ActualSwatchesAndSizesRestyleExplicitSelectionsAcrossMonitors_OneUndoPerAction()
    {
        using var f = new Fixture(two: true);
        f.Session.PickTool(ToolType.Rectangle);
        f.Draw(0, new Point(24, 24), new Point(125, 100));
        f.Draw(1, new Point(35, 38), new Point(140, 110));
        var a = Assert.IsType<GraphicRectangle>(Assert.Single(f.Canvas(0).GraphicsList));
        var b = Assert.IsType<GraphicRectangle>(Assert.Single(f.Canvas(1).GraphicsList));
        Assert.False(a.IsSelected); Assert.False(b.IsSelected); // no new automatic selection
        var defaultColor = a.ObjectColor;
        var defaultWidth = a.LineWidth;
        // No selection: picking presets changes only the future drawing defaults.
        f.Color(4); f.Size(2);
        Assert.Equal(defaultColor, a.ObjectColor); Assert.Equal(defaultColor, b.ObjectColor);
        Assert.Equal(defaultWidth, a.LineWidth); Assert.Equal(defaultWidth, b.LineWidth);
        f.Session.PickTool(ToolType.Pointer);
        Assert.Same(a, f.Select(0, new Point(50, 40)));
        Assert.Same(b, f.Select(1, new Point(60, 55)));

        int appendsA = 0, appendsB = 0;
        f.Canvas(0).HistoryAppended += (_, _) => appendsA++;
        f.Canvas(1).HistoryAppended += (_, _) => appendsB++;
        // The indices are already lit: they still act on the two explicit selections.
        f.Color(4);
        Assert.Equal(1, appendsA); Assert.Equal(1, appendsB);
        Assert.Equal(DrawPalette.Colors[4], a.ObjectColor); Assert.Equal(a.ObjectColor, b.ObjectColor);
        f.Size(2);
        Assert.Equal(2, appendsA); Assert.Equal(2, appendsB);
        Assert.Equal(DrawPalette.Sizes[2].Stroke, a.LineWidth); Assert.Equal(a.LineWidth, b.LineWidth);
        Assert.Equal(ToolType.Pointer, f.Session.State.EffectiveTool);
        Assert.True(a.IsSelected); Assert.True(b.IsSelected);
        f.Color(4); f.Size(2);
        Assert.Equal(2, appendsA); Assert.Equal(2, appendsB); // no-op adds no history
        f.Session.Undo();
        Assert.Equal(defaultWidth, a.LineWidth); Assert.Equal(defaultWidth, b.LineWidth);
        Assert.Equal(DrawPalette.Colors[4], a.ObjectColor); Assert.Equal(a.ObjectColor, b.ObjectColor);
        f.Session.Undo();
        Assert.Equal(defaultColor, a.ObjectColor); Assert.Equal(defaultColor, b.ObjectColor);
    }

    [AvaloniaFact]
    public async Task ActualCustomPickerPreservesSelectionOnAcceptAndCancel()
    {
        using var f = new Fixture();
        f.Session.PickTool(ToolType.Ellipse);
        f.Draw(0, new Point(30, 40), new Point(180, 160));
        var shape = Assert.IsType<GraphicEllipse>(Assert.Single(f.Canvas().GraphicsList));
        var old = shape.ObjectColor;
        f.Session.PickTool(ToolType.Pointer);
        Assert.Same(shape, f.Select(0, new Point(105, 100)));
        var color = Color.FromRgb(22, 111, 201);
        f.Custom();
        Assert.NotNull(f.Picker);
        Assert.True(f.Windows[0].ClickThrough); // modal borrows input
        Assert.True(shape.IsSelected); // does not cancel the selection
        f.Picker.ShowInSimple(color);
        f.Picker.Accept();
        await Task.Yield();
        Fixture.Pump();
        Assert.Null(f.Picker);
        Assert.Equal(color, shape.ObjectColor);
        Assert.Equal(color, f.Session.State.ActiveColor);
        Assert.True(shape.IsSelected);
        Assert.False(f.Windows[0].ClickThrough);
        Assert.Equal(ToolType.Pointer, f.Session.State.EffectiveTool);
        f.Custom();
        Assert.NotNull(f.Picker);
        f.Picker.ShowInSimple(Colors.Pink);
        f.Picker.Close(false); // actual dialog cancellation result
        await Task.Yield();
        Fixture.Pump();
        Assert.Null(f.Picker);
        Assert.Equal(color, shape.ObjectColor);
        Assert.True(shape.IsSelected);
        f.Session.Undo();
        Assert.Equal(old, shape.ObjectColor);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ModalColorActsBeforeResettingTemporarySelection(bool accept)
    {
        using var f = new Fixture();
        f.Session.PickTool(ToolType.Rectangle);
        f.Draw(0, new Point(30, 40), new Point(190, 160));
        var shape = Assert.IsType<GraphicRectangle>(Assert.Single(f.Canvas().GraphicsList));
        var original = shape.ObjectColor;
        // The real key handler, not a direct state assignment, sets the temporary S latch.
        f.Toolbar.KeyPress(Key.S, RawInputModifiers.None, PhysicalKey.S, "s");
        Fixture.Pump();
        Assert.True(f.Session.State.SelectionHeld);
        Assert.Same(shape, f.Select(0, new Point(100, 100)));
        f.Custom();
        Assert.NotNull(f.Picker);
        Assert.True(shape.IsSelected);
        f.Picker.ShowInSimple(Colors.Purple);
        if (accept) f.Picker.Accept();
        else f.Picker.Close(false);
        await Task.Yield();
        Fixture.Pump();
        Assert.Null(f.Picker);
        Assert.Equal(accept ? Colors.Purple : original, shape.ObjectColor);
        // Modal may have swallowed the physical S-up; reset only now, never before applying.
        Assert.False(f.Session.State.SelectionHeld);
        Assert.Equal(ToolType.Rectangle, f.Session.State.EffectiveTool);
        Assert.False(shape.IsSelected);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void SelectionOverrideAndOldGestureCancelStayIntact(bool locked)
    {
        using var f = new Fixture();
        f.Session.PickTool(ToolType.Rectangle);
        f.Draw(0, new Point(25, 30), new Point(210, 110));
        var a = Assert.IsType<GraphicRectangle>(Assert.Single(f.Canvas().GraphicsList));
        Assert.False(a.IsSelected);
        if (locked) f.Session.ToggleSelectionLock(); else f.Session.BeginTemporarySelection();
        Assert.Same(a, f.Select(0, new Point(105, 70)));
        f.Size(0); f.Color(3);
        Assert.Equal(DrawPalette.Colors[3], a.ObjectColor);
        Assert.Equal(DrawPalette.Sizes[0].Stroke, a.LineWidth);
        Assert.Equal(ToolType.Rectangle, f.Session.State.Tool);
        Assert.Equal(locked ? ToolType.Rectangle : ToolType.Pointer, f.Session.State.EffectiveTool);
        Assert.True(a.IsSelected);
        Assert.Equal(locked, f.Session.State.SelectionLocked);
        Assert.Equal(!locked, f.Session.State.SelectionHeld);
        if (locked) Assert.True(f.Session.TryHandleEscapeLayer());
        else f.Session.EndTemporarySelection();
        Assert.Equal(ToolType.Rectangle, f.Session.State.EffectiveTool);
        Assert.False(a.IsSelected);
        f.Draw(0, new Point(28, 200), new Point(210, 270));
        var newer = Assert.IsType<GraphicRectangle>(f.Canvas().GraphicsList.Last());
        Assert.NotSame(a, newer);
        Assert.False(newer.IsSelected);
        Assert.Equal(DrawPalette.Colors[3], newer.ObjectColor);
        Assert.Equal(DrawPalette.Sizes[0].Stroke, newer.LineWidth);
    }

    [AvaloniaFact]
    public void RightClickLockedSelectionTile_MarqueeSelectsFourArrowsAndStaysLockedThroughStyleChanges()
    {
        using var f = new Fixture();
        f.Session.PickTool(ToolType.Arrow);
        for (int i = 0; i < 4; i++)
            f.Draw(0, new Point(45, 50 + 45 * i), new Point(215, 50 + 45 * i));
        Assert.Equal(4, f.Canvas().GraphicsList.Count);
        Assert.Empty(f.Canvas().GraphicsList.SelectedItems);
        f.RightClickSelectionTile();
        Assert.True(f.Session.State.SelectionLocked);
        Assert.Equal(ToolType.Arrow, f.Session.State.EffectiveTool);
        // Releasing the physical S key is irrelevant to a locked selection.
        f.Toolbar.KeyPress(Key.S, RawInputModifiers.None, PhysicalKey.S, "s");
        f.Toolbar.KeyRelease(Key.S, RawInputModifiers.None, PhysicalKey.S, "s");
        Fixture.Pump();
        Assert.True(f.Session.State.SelectionLocked);
        var pointer = f.Press(0, new Point(15, 15), KeyModifiers.Control);
        Assert.True(f.Session.State.ControlSelectionGesture);
        f.Move(0, pointer, new Point(260, 240)); // Ctrl released early: still a marquee
        f.Release(0, pointer, new Point(260, 240));
        Assert.False(f.Session.State.ControlSelectionGesture);
        Assert.Equal(ToolType.Arrow, f.Session.State.EffectiveTool);
        Assert.Equal(4, f.Canvas().GraphicsList.SelectedItems.Length);
        Assert.True(f.Session.State.SelectionLocked);
        f.Color(3); f.Size(0);
        Assert.True(f.Session.State.SelectionLocked);
        Assert.Equal(4, f.Canvas().GraphicsList.SelectedItems.Length);
        Assert.All(f.Canvas().GraphicsList, item =>
        {
            Assert.Equal(DrawPalette.Colors[3], item.ObjectColor);
            Assert.Equal(DrawPalette.Sizes[0].Stroke, item.LineWidth);
        });
        f.RightClickSelectionTile();
        Assert.False(f.Session.State.SelectionLocked);
        Assert.Equal(ToolType.Arrow, f.Session.State.EffectiveTool);
        Assert.Empty(f.Canvas().GraphicsList.SelectedItems);
    }

    [AvaloniaFact]
    public async Task LockedArrowSubsetStylesOnlyThoseTwo_AndUnlockLeavesCleanNextStrokeDefaults()
    {
        using var f = new Fixture();
        f.PickTool(ToolType.Arrow);
        for (int i = 0; i < 4; i++)
            f.Draw(0, new Point(45, 50 + 45 * i), new Point(215, 50 + 45 * i));
        var arrows = f.Canvas().GraphicsList.Cast<GraphicArrow>().ToArray();
        Assert.Equal(4, arrows.Length);
        Assert.Empty(f.Canvas().GraphicsList.SelectedItems);
        var originalColor = arrows[0].ObjectColor;
        var originalWidth = arrows[0].LineWidth;
        int appends = 0;
        f.Canvas().HistoryAppended += (_, _) => appends++;

        void AssertSubset(Color color, double width)
        {
            Assert.All(arrows.Take(2), a =>
            {
                Assert.Equal(color, a.ObjectColor);
                Assert.Equal(width, a.LineWidth);
            });
            Assert.All(arrows.Skip(2), a =>
            {
                Assert.Equal(originalColor, a.ObjectColor);
                Assert.Equal(originalWidth, a.LineWidth);
            });
        }

        f.RightClickSelectionTile();
        // Ctrl takes precedence over Shift only for this actual selection press. The
        // marquee contains the top two arrows; the lower two must remain out of it.
        var pointer = f.Press(0, new Point(15, 15), KeyModifiers.Control | KeyModifiers.Shift);
        f.Move(0, pointer, new Point(260, 120), KeyModifiers.None);
        f.Release(0, pointer, new Point(260, 135), KeyModifiers.None);
        Assert.Equal(arrows.Take(2).Cast<GraphicBase>(), f.Canvas().GraphicsList.SelectedItems);
        Assert.Equal(0, appends);
        Assert.True(f.Session.State.SelectionLocked);
        Assert.False(f.Session.State.ControlSelectionGesture);
        Assert.Equal(ToolType.Arrow, f.Session.State.EffectiveTool);

        f.Color(4);
        f.Size(2);
        var chosenWidth = DrawPalette.Sizes[2].Stroke;
        AssertSubset(DrawPalette.Colors[4], chosenWidth);
        Assert.Equal(2, appends);

        var custom = Color.FromRgb(24, 119, 207);
        f.Custom();
        Assert.NotNull(f.Picker);
        f.Picker.ShowInSimple(custom);
        f.Picker.Accept();
        await Task.Yield();
        Fixture.Pump();
        AssertSubset(custom, chosenWidth);
        Assert.Equal(3, appends);
        Assert.Equal(arrows.Take(2).Cast<GraphicBase>(), f.Canvas().GraphicsList.SelectedItems);
        Assert.True(f.Session.State.SelectionLocked);
        Assert.Equal(ToolType.Arrow, f.Session.State.EffectiveTool);

        f.Custom();
        Assert.NotNull(f.Picker);
        f.Picker.ShowInSimple(Colors.Pink);
        f.Picker.Close(false);
        await Task.Yield();
        Fixture.Pump();
        AssertSubset(custom, chosenWidth);
        Assert.Equal(3, appends);
        Assert.Equal(arrows.Take(2).Cast<GraphicBase>(), f.Canvas().GraphicsList.SelectedItems);

        // Unlocking must clear the old style targets. The next palette choice changes
        // only the future drawing defaults, not either pair of existing arrows.
        f.RightClickSelectionTile();
        Assert.False(f.Session.State.SelectionLocked);
        Assert.Empty(f.Canvas().GraphicsList.SelectedItems);
        f.Color(5);
        f.Size(0);
        AssertSubset(custom, chosenWidth);
        Assert.Equal(3, appends);
        f.Draw(0, new Point(45, 270), new Point(215, 270));
        var next = Assert.IsType<GraphicArrow>(f.Canvas().GraphicsList.Last());
        Assert.Equal(DrawPalette.Colors[5], next.ObjectColor);
        Assert.Equal(DrawPalette.Sizes[0].Stroke, next.LineWidth);
        Assert.Equal(4, appends);
        Assert.Empty(f.Canvas().GraphicsList.SelectedItems);

        f.Session.Undo(); // the fifth arrow only
        Assert.Equal(4, f.Canvas().GraphicsList.Count);
        AssertSubset(custom, chosenWidth);
        f.Session.Undo(); // one grouped custom-color edit, both selected arrows
        AssertSubset(DrawPalette.Colors[4], chosenWidth);
        f.Session.Undo(); // one grouped thickness edit
        AssertSubset(DrawPalette.Colors[4], originalWidth);
        f.Session.Undo(); // one grouped preset-color edit
        AssertSubset(originalColor, originalWidth);
        Assert.Equal(4, f.Canvas().GraphicsList.Count);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void TemporaryS_MarqueeSelectionEndsOnlyOnReleaseOfBothSAndPointer(bool releaseSFirst)
    {
        using var f = new Fixture();
        f.Session.PickTool(ToolType.Arrow);
        for (int i = 0; i < 4; i++)
            f.Draw(0, new Point(45, 50 + 45 * i), new Point(215, 50 + 45 * i));
        f.Toolbar.KeyPress(Key.S, RawInputModifiers.None, PhysicalKey.S, "s");
        var pointer = f.Press(0, new Point(15, 15));
        f.Move(0, pointer, new Point(260, 240));
        if (releaseSFirst)
        {
            f.Toolbar.KeyRelease(Key.S, RawInputModifiers.None, PhysicalKey.S, "s");
            Assert.True(f.Session.State.SelectionHeld);
            Assert.Equal(ToolType.Pointer, f.Session.State.EffectiveTool);
        }
        f.Release(0, pointer, new Point(260, 240));
        if (!releaseSFirst)
        {
            Assert.Equal(4, f.Canvas().GraphicsList.SelectedItems.Length);
            Assert.True(f.Session.State.SelectionHeld);
            f.Toolbar.KeyRelease(Key.S, RawInputModifiers.None, PhysicalKey.S, "s");
        }
        Fixture.Pump();
        Assert.False(f.Session.State.SelectionHeld);
        Assert.Equal(ToolType.Arrow, f.Session.State.EffectiveTool);
        Assert.Empty(f.Canvas().GraphicsList.SelectedItems);
        Assert.Equal(4, f.Canvas().GraphicsList.Count);
    }

    [AvaloniaFact]
    public void HybridLockSurvivesActualToolPicksAndExplicitGeometrySelection_ThenBlankDraws()
    {
        using var f = new Fixture();
        f.PickTool(ToolType.Rectangle);
        f.Draw(0, new Point(35, 40), new Point(155, 140));
        var previous = Assert.IsType<GraphicRectangle>(Assert.Single(f.Canvas().GraphicsList));
        f.RightClickSelectionTile();
        Assert.Contains("selection-locked", f.Tile(ToolType.Pointer).Classes);
        Assert.True(f.Tile(ToolType.Pointer).IsActive);
        Assert.True(f.Tile(ToolType.Rectangle).IsActive);
        Assert.Same(previous, f.Select(0, new Point(80, 80)));
        f.PickTool(ToolType.Ellipse);
        Assert.True(f.Session.State.SelectionLocked);
        Assert.Contains("selection-locked", f.Tile(ToolType.Pointer).Classes);
        Assert.True(f.Tile(ToolType.Ellipse).IsActive);
        Assert.True(previous.IsSelected);
        f.Color(4); f.Size(2);
        Assert.Equal(DrawPalette.Colors[4], previous.ObjectColor);
        Assert.Equal(DrawPalette.Sizes[2].Stroke, previous.LineWidth);
        var press = f.Press(0, new Point(260, 190));
        f.Release(0, press, new Point(390, 285)); // no final move event: still creates the full ellipse
        var ellipse = Assert.IsType<GraphicEllipse>(f.Canvas().GraphicsList.Last());
        Assert.Equal(new Rect(260, 190, 130, 95), ellipse.UnrotatedBounds);
        Assert.Equal(DrawPalette.Colors[4], ellipse.ObjectColor);
        Assert.Equal(DrawPalette.Sizes[2].Stroke, ellipse.LineWidth);
        Assert.Empty(f.Canvas().GraphicsList.SelectedItems);
        Assert.Equal(2, f.Canvas().GraphicsList.Count);
        Assert.True(f.Session.State.SelectionLocked);
        // Existing geometry can be selected by another eligible geometry tool as before.
        Assert.Same(previous, f.Select(0, new Point(80, 80)));
        f.RightClickSelectionTile();
        Assert.False(f.Session.State.SelectionLocked);
        Assert.Equal(ToolType.Ellipse, f.Session.State.EffectiveTool);
        Assert.Empty(f.Canvas().GraphicsList.SelectedItems);
    }

    [AvaloniaFact]
    public void CtrlClickAndMarqueeAddWithoutResizeAndStayLatchedUntilRelease()
    {
        using var f = new Fixture(two: true);
        f.PickTool(ToolType.Rectangle);
        f.Draw(0, new Point(25, 30), new Point(100, 100));
        f.Draw(0, new Point(145, 30), new Point(215, 100));
        f.Draw(0, new Point(260, 30), new Point(330, 100));
        f.Draw(1, new Point(25, 160), new Point(100, 230));
        var a = f.Canvas().GraphicsList.ElementAt(0);
        var b = (GraphicRectangle)f.Canvas().GraphicsList.ElementAt(1);
        var c = f.Canvas().GraphicsList.ElementAt(2);
        var across = Assert.Single(f.Canvas(1).GraphicsList);
        f.RightClickSelectionTile();
        Assert.Same(a, f.Select(0, new Point(65, 60)));
        // In the hybrid drawing mode Shift is reserved for snap; it is not additive.
        f.Draw(0, new Point(180, 60), new Point(180, 60), KeyModifiers.Shift);
        Assert.Same(b, Assert.Single(f.Canvas().GraphicsList.SelectedItems));
        Assert.Same(a, f.Select(0, new Point(65, 60)));
        f.CtrlClick(0, new Point(180, 60), clicks: 2);
        Assert.Equal(2, f.Canvas().SelectedCount); // Ctrl double-click is not editor activation
        f.CtrlClick(1, new Point(60, 190));
        Assert.True(across.IsSelected);
        var bounds = b.Bounds;
        // A Ctrl press on a selected tracker is additive selection only, not a resize.
        var trackerPress = f.Press(0, b.UnrotatedBounds.BottomRight, KeyModifiers.Control | KeyModifiers.Shift);
        f.Move(0, trackerPress, new Point(240, 125), KeyModifiers.None);
        f.Release(0, trackerPress, new Point(240, 125));
        Assert.Equal(bounds, b.Bounds);
        Assert.Equal(2, f.Canvas().SelectedCount);
        var marquee = f.Press(0, new Point(240, 12), KeyModifiers.Control);
        Assert.True(f.Session.State.ControlSelectionGesture);
        f.Move(0, marquee, new Point(300, 85)); // Ctrl up first, still additive rectangle
        f.Release(0, marquee, new Point(360, 140));
        Assert.Equal(3, f.Canvas().SelectedCount);
        Assert.True(c.IsSelected);
        Assert.True(across.IsSelected);
        Assert.Equal(ToolType.Rectangle, f.Session.State.EffectiveTool);
        Assert.False(f.Session.State.ControlSelectionGesture);
        // The next plain new drawing clears stale selections on ALL monitors.
        f.Draw(0, new Point(250, 210), new Point(380, 300));
        Assert.Empty(f.Canvas().GraphicsList.SelectedItems);
        Assert.Empty(f.Canvas(1).GraphicsList.SelectedItems);
        Assert.Equal(4, f.Canvas().GraphicsList.Count);
        Assert.True(f.Session.State.SelectionLocked);
    }

    [AvaloniaFact]
    public void LockedHybridPaletteStylesTheMultiMonitorCtrlGroupInOneUndoPerAction()
    {
        using var f = new Fixture(two: true);
        f.PickTool(ToolType.Rectangle);
        f.Draw(0, new Point(35, 40), new Point(145, 130));
        f.Draw(1, new Point(50, 55), new Point(170, 140));
        var a = Assert.IsType<GraphicRectangle>(Assert.Single(f.Canvas(0).GraphicsList));
        var b = Assert.IsType<GraphicRectangle>(Assert.Single(f.Canvas(1).GraphicsList));
        var originalColor = a.ObjectColor; var originalWidth = a.LineWidth;
        f.RightClickSelectionTile();
        f.CtrlClick(0, new Point(80, 80));
        f.CtrlClick(1, new Point(100, 100));
        Assert.True(a.IsSelected); Assert.True(b.IsSelected);
        Assert.Equal(ToolType.Rectangle, f.Session.State.EffectiveTool);
        f.Color(4); f.Size(2);
        Assert.True(a.IsSelected); Assert.True(b.IsSelected);
        Assert.True(f.Session.State.SelectionLocked);
        Assert.Equal(DrawPalette.Colors[4], a.ObjectColor); Assert.Equal(a.ObjectColor, b.ObjectColor);
        Assert.Equal(DrawPalette.Sizes[2].Stroke, a.LineWidth); Assert.Equal(a.LineWidth, b.LineWidth);
        f.Session.Undo();
        Assert.Equal(originalWidth, a.LineWidth); Assert.Equal(originalWidth, b.LineWidth);
        Assert.Equal(DrawPalette.Colors[4], a.ObjectColor); Assert.Equal(a.ObjectColor, b.ObjectColor);
        f.Session.Undo();
        Assert.Equal(originalColor, a.ObjectColor); Assert.Equal(originalColor, b.ObjectColor);
        Assert.Single(f.Canvas(0).GraphicsList); Assert.Single(f.Canvas(1).GraphicsList);
    }

    [AvaloniaTheory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void SAndCtrlGesturesHaveIndependentReleaseOrder(bool sFirst, bool sUpAfterMouse)
    {
        using var f = new Fixture();
        f.PickTool(ToolType.Rectangle);
        f.Draw(0, new Point(45, 50), new Point(200, 150));
        f.RightClickSelectionTile();
        if (sFirst) f.Toolbar.KeyPress(Key.S, RawInputModifiers.None, PhysicalKey.S, "s");
        var p = f.Press(0, new Point(15, 15), KeyModifiers.Control);
        if (!sFirst) f.Toolbar.KeyPress(Key.S, RawInputModifiers.None, PhysicalKey.S, "s");
        Assert.True(f.Session.State.ControlSelectionGesture);
        f.Move(0, p, new Point(240, 180));
        if (!sUpAfterMouse)
            f.Toolbar.KeyRelease(Key.S, RawInputModifiers.None, PhysicalKey.S, "s");
        Assert.True(f.Session.State.ControlSelectionGesture);
        Assert.Equal(ToolType.Pointer, f.Session.State.EffectiveTool);
        f.Release(0, p, new Point(240, 180));
        Assert.False(f.Session.State.ControlSelectionGesture);
        if (sUpAfterMouse)
        {
            Assert.True(f.Session.State.SelectionHeld);
            Assert.Equal(ToolType.Pointer, f.Session.State.EffectiveTool);
            f.Toolbar.KeyRelease(Key.S, RawInputModifiers.None, PhysicalKey.S, "s");
            Fixture.Pump();
        }
        Assert.False(f.Session.State.SelectionHeld);
        Assert.True(f.Session.State.SelectionLocked);
        Assert.Equal(ToolType.Rectangle, f.Session.State.EffectiveTool);
        Assert.Single(f.Canvas().GraphicsList.SelectedItems);
    }

    [AvaloniaFact]
    public void CapturedCtrlMarqueeBlocksDestructiveHotkeysAndToolSwitchUntilRelease()
    {
        using var f = new Fixture();
        f.PickTool(ToolType.Rectangle);
        f.Draw(0, new Point(35, 35), new Point(155, 140));
        f.RightClickSelectionTile();
        var p = f.Press(0, new Point(12, 12), KeyModifiers.Control);
        f.Move(0, p, new Point(180, 170), KeyModifiers.Control);
        Assert.True(f.Canvas().IsToolDragActive);
        Assert.Equal(2, f.Canvas().GraphicsList.Count); // actual temporary marquee
        f.Key(Key.Z, RawInputModifiers.Control, PhysicalKey.Z, "z");
        f.Key(Key.Delete, RawInputModifiers.Control, PhysicalKey.Delete, "");
        f.Key(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, "");
        f.Key(Key.A, RawInputModifiers.None, PhysicalKey.A, "a");
        Assert.True(f.Canvas().IsToolDragActive);
        Assert.Equal(ToolType.Rectangle, f.Session.State.Tool);
        Assert.Equal(2, f.Canvas().GraphicsList.Count);
        f.Release(0, p, new Point(180, 170));
        Assert.Single(f.Canvas().GraphicsList);
        Assert.Single(f.Canvas().GraphicsList.SelectedItems);
        // Idle Ctrl+Z still undoes the original creation, exits drawing and clears the lock.
        f.Key(Key.Z, RawInputModifiers.Control, PhysicalKey.Z, "z");
        Assert.Empty(f.Canvas().GraphicsList);
        Assert.False(f.Session.State.SelectionLocked);
        Assert.True(f.Session.State.ClickThrough);
    }

    [AvaloniaFact]
    public void LostCaptureAndEscapeDoNotLeaveStaleCtrlGestureOrDraft()
    {
        using var f = new Fixture();
        f.PickTool(ToolType.Rectangle);
        f.Draw(0, new Point(40, 40), new Point(120, 110));
        f.RightClickSelectionTile();
        var p = f.Press(0, new Point(15, 15), KeyModifiers.Control);
        f.Move(0, p, new Point(140, 130));
        p.Capture(null);
        // The old release can arrive before background capture-loss cleanup. It cannot
        // create a new drawing or clear a newly active tool.
        f.Release(0, p, new Point(140, 130), pump: false);
        var next = f.Press(0, new Point(230, 160)); // no Pump before this new physical press
        Assert.False(f.Session.State.ControlSelectionGesture);
        Assert.Equal(ToolType.Rectangle, f.Session.State.EffectiveTool);
        f.Release(0, next, new Point(350, 250));
        Assert.Equal(2, f.Canvas().GraphicsList.Count);
        Assert.All(f.Canvas().GraphicsList, item => Assert.IsType<GraphicRectangle>(item));
        var cancel = f.Press(0, new Point(12, 12), KeyModifiers.Control);
        f.Move(0, cancel, new Point(370, 270));
        Assert.True(f.Session.TryHandleEscapeLayer());
        Assert.True(f.Session.State.SelectionLocked);
        Assert.False(f.Session.State.ControlSelectionGesture);
        f.Release(0, cancel, new Point(370, 270));
        Assert.Equal(2, f.Canvas().GraphicsList.Count);
        Assert.True(f.Session.TryHandleEscapeLayer());
        Assert.False(f.Session.State.SelectionLocked);
        Assert.Equal(ToolType.Rectangle, f.Session.State.EffectiveTool);
    }

    [AvaloniaFact]
    public void BareCtrlDoesNotSwitchTool_AndCaptureLossCleanupCannotMisrouteNextPress()
    {
        using var f = new Fixture();
        f.PickTool(ToolType.Rectangle);
        f.Draw(0, new Point(40, 35), new Point(130, 110));
        f.RightClickSelectionTile();
        // Bare Ctrl and the existing Ctrl chord routing are not gesture-mode switches.
        var before = f.Session.State;
        f.Toolbar.KeyPress(Key.LeftCtrl, RawInputModifiers.Control, PhysicalKey.ControlLeft, "");
        Assert.Equal(before, f.Session.State);
        f.Toolbar.KeyRelease(Key.LeftCtrl, RawInputModifiers.None, PhysicalKey.ControlLeft, "");
        Assert.Equal(before, f.Session.State);
        var lost = f.Press(0, new Point(12, 12), KeyModifiers.Control);
        f.Move(0, lost, new Point(160, 140));
        lost.Capture(null);
        // No old release on this canvas, and the Background capture-loss callback isn't
        // pumped yet. A new plain press must settle that stale Ctrl latch synchronously.
        var next = f.Press(0, new Point(240, 170));
        Assert.False(f.Session.State.ControlSelectionGesture);
        Assert.Equal(ToolType.Rectangle, f.Session.State.EffectiveTool);
        f.Release(0, next, new Point(360, 280));
        Assert.Equal(2, f.Canvas().GraphicsList.Count);
        Assert.All(f.Canvas().GraphicsList, item => Assert.IsType<GraphicRectangle>(item));
        Assert.True(f.Session.State.SelectionLocked);
    }

    [AvaloniaFact]
    public void FocusDepartureCancelsLockedMarqueeAndLateReleaseCannotCreateInk()
    {
        using var f = new Fixture();
        f.PickTool(ToolType.Rectangle);
        f.Draw(0, new Point(45, 50), new Point(150, 140));
        f.RightClickSelectionTile();
        var p = f.Press(0, new Point(15, 15), KeyModifiers.Control);
        f.Move(0, p, new Point(180, 170));
        // Invoke the same settled-focus callback in a headless host (no native foreground).
        f.LoseKeyboard();
        Assert.True(f.Session.State.ClickThrough);
        Assert.False(f.Session.State.SelectionLocked);
        Assert.False(f.Session.State.ControlSelectionGesture);
        f.Release(0, p, new Point(180, 170));
        Assert.IsType<GraphicRectangle>(Assert.Single(f.Canvas().GraphicsList));
    }

    [AvaloniaFact]
    public void CtrlPressedMidDrawNeverBecomesSelectionAndShiftSnapStillWorks()
    {
        using var f = new Fixture();
        f.PickTool(ToolType.Arrow);
        f.RightClickSelectionTile();
        var a = new Point(20, 40);
        var p = f.Press(0, a);
        f.Move(0, p, new Point(110, 63), KeyModifiers.Control | KeyModifiers.Shift);
        Assert.False(f.Session.State.ControlSelectionGesture);
        Assert.Equal(ToolType.Arrow, f.Session.State.EffectiveTool);
        f.Release(0, p, new Point(170, 77), KeyModifiers.Control | KeyModifiers.Shift);
        var arrow = Assert.IsType<GraphicArrow>(Assert.Single(f.Canvas().GraphicsList));
        var d = arrow.LineEnd - arrow.LineStart;
        Assert.Equal(15, Math.Atan2(d.Y, d.X) * 180 / Math.PI, 3);

        f.PickTool(ToolType.Brush);
        var start = new Point(240, 170);
        var line = f.Press(0, start, KeyModifiers.Shift);
        f.Move(0, line, new Point(350, 200), KeyModifiers.Shift);
        f.Release(0, line, new Point(400, 215), KeyModifiers.Shift);
        var brush = Assert.IsType<GraphicBrush>(f.Canvas().GraphicsList.Last());
        Assert.Equal(2, brush.Samples.Length);
        Assert.True(brush.Samples[^1].StraightEnd);
        Assert.Equal(15, Math.Atan2(brush.Samples[^1].P.Y, brush.Samples[^1].P.X) * 180 / Math.PI, 3);
        Assert.True(f.Session.State.SelectionLocked);
        // Shift+number remains the palette's original shortcut, not a selection switch.
        f.Key(Key.D5, RawInputModifiers.Shift, PhysicalKey.Digit5, "5");
        Assert.Equal(4, f.Session.State.ColorIndex);
        Assert.Equal(ToolType.Brush, f.Session.State.EffectiveTool);
        Assert.Empty(f.Canvas().GraphicsList.SelectedItems);
    }

    [AvaloniaFact]
    public async Task HybridCustomPickerRetainsSelectedGeometryAndTextEditingKeepsLocalCtrlClipboard()
    {
        using var f = new Fixture();
        f.PickTool(ToolType.Rectangle);
        f.Draw(0, new Point(35, 35), new Point(155, 140));
        var r = Assert.IsType<GraphicRectangle>(Assert.Single(f.Canvas().GraphicsList));
        f.RightClickSelectionTile();
        Assert.Same(r, f.Select(0, new Point(80, 80)));
        f.Custom();
        Assert.True(r.IsSelected);
        f.Picker.ShowInSimple(Colors.Purple);
        f.Picker.Accept();
        await Task.Yield();
        Fixture.Pump();
        Assert.Equal(Colors.Purple, r.ObjectColor);
        Assert.True(r.IsSelected);
        Assert.True(f.Session.State.SelectionLocked);
        f.Custom();
        f.Picker.ShowInSimple(Colors.Green);
        f.Picker.Close(false);
        await Task.Yield();
        Fixture.Pump();
        Assert.Equal(Colors.Purple, r.ObjectColor);
        Assert.True(r.IsSelected);
        Assert.True(f.Session.State.SelectionLocked);
        f.PickTool(ToolType.Text);
        Assert.Equal(ToolType.Text, f.Session.State.EffectiveTool);
        Assert.True(f.Session.State.IsDrawing);
        Assert.False(f.Windows[0].ClickThrough);
        var point = new Point(270, 180);
        var press = f.Press(0, point);
        f.Move(0, press, point);
        f.Release(0, press, point, pump: false);
        Assert.True(f.Canvas().IsTextEditing);
        var editor = Assert.Single(f.Canvas().Children.OfType<TextBox>());
        // Settle a pending focus notification deterministically, even when the
        // native runner took longer than the 150ms focus-loss interval.
        f.SettleFocus();
        Fixture.Pump();
        Assert.True(f.Canvas().IsTextEditing);
        Assert.Same(editor, Assert.Single(f.Canvas().Children.OfType<TextBox>()));
        editor.Focus();
        editor.Text = "replace this";
        await f.Windows[0].Clipboard!.SetTextAsync("Привет Ctrl");
        f.Windows[0].KeyPress(Key.A, RawInputModifiers.Control, PhysicalKey.A, "a");
        f.Windows[0].KeyRelease(Key.A, RawInputModifiers.Control, PhysicalKey.A, "a");
        f.Windows[0].KeyPress(Key.V, RawInputModifiers.Control, PhysicalKey.V, "v");
        f.Windows[0].KeyRelease(Key.V, RawInputModifiers.Control, PhysicalKey.V, "v");
        await Task.Yield();
        Fixture.Pump();
        Assert.Equal("Привет Ctrl", editor.Text);
        Assert.True(f.Canvas().IsTextEditing);
        Assert.True(f.Session.State.SelectionLocked);
        Assert.False(f.Session.State.ControlSelectionGesture);
        f.Canvas().CommitTextEdit();
        Assert.Equal("Привет Ctrl", Assert.IsType<GraphicText>(f.Canvas().GraphicsList.Last()).Body);
    }

    [AvaloniaFact]
    public void SettledForegroundLossStillClosesEmptyTextDraftAndStopsDrawing()
    {
        using var f = new Fixture();
        f.PickTool(ToolType.Text);
        f.RightClickSelectionTile();
        f.Draw(0, new Point(220, 180), new Point(220, 180));
        Assert.True(f.Canvas().IsTextEditing);
        Assert.Single(f.Canvas().Children.OfType<TextBox>());
        f.LoseKeyboard();
        Fixture.Pump();
        Assert.False(f.Canvas().IsTextEditing);
        Assert.Empty(f.Canvas().Children.OfType<TextBox>());
        Assert.Empty(f.Canvas().GraphicsList);
        Assert.True(f.Session.State.ClickThrough);
        Assert.False(f.Session.State.SelectionLocked);
    }

    [AvaloniaFact]
    public void PaletteCannotCommitHalfDrawnGestureAndPointerWithoutSelectionKeepsOriginalResume()
    {
        using var f = new Fixture();
        f.Session.PickTool(ToolType.Rectangle);
        var before = f.Session.State;
        var pointer = f.Press(0, new Point(40, 50));
        f.Move(0, pointer, new Point(170, 140));
        Assert.True(f.Canvas().IsToolDragActive);
        Assert.False(f.Session.CanUndo);
        f.Color(4); f.Size(2); f.Custom();
        Assert.Equal(before, f.Session.State);
        Assert.Null(f.Picker);
        Assert.False(f.Session.CanUndo);
        f.Release(0, pointer, new Point(170, 140));
        var r = Assert.IsType<GraphicRectangle>(Assert.Single(f.Canvas().GraphicsList));
        Assert.Equal(before.ActiveColor, r.ObjectColor);
        Assert.Equal(DrawPalette.Sizes[before.SizeIndex].Stroke, r.LineWidth);
        f.Session.PickTool(ToolType.Pointer); // no explicit selection
        f.Color(5);
        Assert.Equal(ToolType.Brush, f.Session.State.Tool); // historical no-selection behavior
        Assert.Equal(before.ActiveColor, r.ObjectColor);
    }
}
