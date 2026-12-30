using System;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Prisc.Config;
using Prisc.Drawing;
using Prisc.Drawing.Graphics;
using Prisc.Localization;
using Prisc.UI;
using Prisc.UI.Controls;
using Xunit;

namespace Prisc.Ui.Tests;

[Collection(HeadlessApp.Collection)]
public class ToolbarLockAndAlphaTests
{
    private static void Pump() => Dispatcher.UIThread.RunJobs();
    private static void IncludeControls()
    {
        PriscRuAcceptanceLocalizationTests.IncludeApplicationResources();
        Application.Current.Styles.Add(new Ursa.Themes.Semi.UrsaSemiTheme());
        foreach (var name in new[] { "CompactDropDown", "ThemedDropDown", "CompactSpinner", "ThemedSpinner" })
        {
            var uri = new Uri("avares://Prisc.Ui/Controls/" + name + ".axaml");
            Application.Current.Resources.MergedDictionaries.Add(
                new Avalonia.Markup.Xaml.Styling.ResourceInclude(uri) { Source = uri });
        }
    }

    [Fact]
    public void OriginalLockSettingDefaultsOnAndHasLocalizedSettingsText()
    {
        var settings = new SettingsEditor();
        Assert.True(settings.LockOriginalImage);
        settings.LockOriginalImage = false;
        Assert.False(settings.LockOriginalImage);
        var property = TypeDescriptor.GetProperties(settings)[nameof(SettingsEditor.LockOriginalImage)];
        Assert.Equal("Image Editor", property.Category);
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("ru-RU");
            Assert.Equal("Закреплять исходное изображение", Loc.Translate(property.DisplayName));
            Assert.Contains("запоминается", Loc.Translate(property.Description));
        }
        finally { CultureInfo.CurrentUICulture = previous; }
    }

    [AvaloniaFact]
    public void OriginalLockIsExternalAndOnlyTheRememberedIdentityUsesIt()
    {
        var old = SettingsRoot.Current;
        SettingsRoot.Current = new SettingsRoot();
        var canvas = new DrawingCanvas { Tool = ToolType.Pointer };
        var settings = SettingsRoot.Current.Editor;
        var panel = new StackPanel();
        var lockButton = new Button { Content = "Lock" };
        panel.Children.Add(lockButton);
        var clipped = new Border { Child = canvas, ClipToBounds = true, Height = 250 };
        panel.Children.Add(clipped);
        var window = new Window { Width = 400, Height = 340, Content = panel };
        var dir = Directory.CreateTempSubdirectory();
        var path = Path.Combine(dir.FullName, "desktop.png");
        File.WriteAllBytes(path, Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4z8DwHwAFAAH/iZk9HQAAAABJRU5ErkJggg=="));
        var original = new GraphicImage(path, new Rect(0, 0, 100, 100), default);
        var copied = new GraphicImage(path, new Rect(20, 20, 100, 100), default);
        string originalId = original.Id;
        canvas.GraphicLockChangedByUser += (g, value) =>
            OriginalImageLockPolicy.RememberPreference(settings, originalId, g, value);
        canvas.StateUpdated += (_, _) =>
        {
            var source = OriginalImageLockPolicy.Find(canvas.GraphicsList, originalId);
            if (source != null)
                canvas.ApplyOriginalImageLock(source, settings.LockOriginalImage);
        };
        lockButton.Click += (_, _) =>
            OriginalImageLockPolicy.ToggleSelectionOrOriginal(canvas, OriginalImageLockPolicy.Find(canvas.GraphicsList, originalId));
        try
        {
            window.Show(); Pump();
            canvas.AddGraphics([original, copied]); Pump();
            Assert.Same(original, OriginalImageLockPolicy.FindLegacy(canvas.GraphicsList, path));
            Assert.Same(original, OriginalImageLockPolicy.Find(canvas.GraphicsList, originalId));
            var before = GraphicsSerializer.SerializeToUtf8Bytes([original]);
            canvas.ApplyOriginalImageLock(original, true);
            Assert.True(original.Locked);
            Assert.False(copied.Locked);
            Assert.Equal(before, GraphicsSerializer.SerializeToUtf8Bytes([original]));
            Assert.False(Assert.IsType<GraphicImage>(Assert.Single(GraphicsSerializer.DeserializeFromUtf8Bytes(before))).Locked);
            void ClickLock()
            {
                var point = lockButton.TranslatePoint(new Point(lockButton.Bounds.Width / 2, lockButton.Bounds.Height / 2), window).Value;
                window.MouseMove(point);
                Assert.True(window.InputHitTest(point) is Visual v && v.GetSelfAndVisualAncestors().Contains(lockButton));
                window.MouseDown(point, MouseButton.Left);
                window.MouseUp(point, MouseButton.Left);
                Pump();
            }

            // No selection: a direct route to the first image, even while locked.
            canvas.UnselectAll(); Pump();
            ClickLock();
            Assert.False(original.Locked);
            Assert.False(settings.LockOriginalImage);
            Assert.False(copied.Locked);
            canvas.SetPanelSelection(copied, false); Pump();
            ClickLock();
            Assert.True(copied.Locked);
            Assert.False(original.Locked);
            Assert.False(settings.LockOriginalImage); // another image cannot change the remembered preference
            canvas.SetPanelSelection(original, false); Pump();
            ClickLock();
            Assert.True(original.Locked);
            Assert.True(settings.LockOriginalImage);
            Assert.True(copied.Locked);

            // Delete/undo reintroduces the same reserved ID; clipboard clones cannot steal it.
            Assert.True(canvas.DeleteGraphics([original])); Pump();
            var pasted = new GraphicImage(path, new Rect(3, 3, 20, 20), default) { Id = originalId };
            OriginalImageLockPolicy.ReserveIdentityForPaste([pasted], originalId);
            Assert.NotEqual(originalId, pasted.Id);
            Assert.Null(OriginalImageLockPolicy.Find(canvas.GraphicsList, originalId));
            canvas.Undo(); Pump();
            var restored = OriginalImageLockPolicy.Find(canvas.GraphicsList, originalId);
            Assert.NotNull(restored);
            Assert.True(restored.Locked);
            Assert.True(settings.LockOriginalImage);

            var sessionPath = Path.Combine(dir.FullName, "session.json");
            using (var session = new SessionInfo(sessionPath))
                session.OriginalImageGraphicId = originalId;
            using (var session = new SessionInfo(sessionPath))
                Assert.Equal(originalId, session.OriginalImageGraphicId);
        }
        finally
        {
            window.Close();
            SettingsRoot.Current = old;
            dir.Delete(true);
        }
    }

    [AvaloniaFact]
    public void SelectingAndLockingRedactionDoesNotToggleTheOriginalPreference()
    {
        var old = SettingsRoot.Current;
        SettingsRoot.Current = new SettingsRoot();
        var settings = SettingsRoot.Current.Editor;
        var dir = Directory.CreateTempSubdirectory();
        var path = Path.Combine(dir.FullName, "desktop.png");
        try
        {
            using (var raster = new SkiaSharp.SKBitmap(100, 100))
            {
                raster.Erase(SkiaSharp.SKColors.White);
                using var im = SkiaSharp.SKImage.FromBitmap(raster);
                using var encoded = im.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
                using var stream = File.Create(path);
                encoded.SaveTo(stream);
            }
            var canvas = new DrawingCanvas { Tool = ToolType.Pointer };
            var original = new GraphicImage(path, new Rect(10, 10, 100, 100), default);
            var originalId = original.Id;
            canvas.GraphicLockChangedByUser += (g, value) =>
                OriginalImageLockPolicy.RememberPreference(settings, originalId, g, value);
            var button = new Button { Content = "Lock" };
            button.Click += (_, _) => OriginalImageLockPolicy.ToggleSelectionOrOriginal(canvas, original);
            var panel = new StackPanel(); panel.Children.Add(button);
            panel.Children.Add(new Border { Child = canvas, ClipToBounds = true, Height = 250 });
            var window = new Window { Width = 400, Height = 340, Content = panel };
            try
            {
                window.Show(); Pump();
                canvas.GraphicsList.Add(original);
                canvas.ApplyOriginalImageLock(original, true);
                canvas.ContentScale = 1; canvas.ContentOffset = default; Pump();
                canvas.UnselectAll();
                void Drag(Point a, Point b)
                {
                    var pointer = new Pointer(42, PointerType.Mouse, true);
                    var source = canvas.Children[0];
                    Point Root(Point p) => canvas.TranslatePoint(p, window) ?? p;
                    source.RaiseEvent(new PointerPressedEventArgs(source, pointer, window, Root(a), 0,
                        new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None, 1));
                    source.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, source, pointer, window, Root(b), 1,
                        new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other), KeyModifiers.None));
                    source.RaiseEvent(new PointerReleasedEventArgs(source, pointer, window, Root(b), 2,
                        new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left));
                    Pump();
                }
                canvas.Tool = ToolType.Pixelate;
                canvas.ObscureMode = ObscureMode.Blur;
                Drag(new Point(25, 25), new Point(95, 95));
                Assert.Single(original.ObscuredShapes);
                canvas.Tool = ToolType.Pointer;
                Drag(new Point(60, 60), new Point(60, 60));
                var selected = Assert.Single(canvas.GraphicsList.SelectedItems);
                Assert.IsNotType<GraphicImage>(selected);
                Assert.False(selected.Locked);
                var click = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window).Value;
                window.MouseMove(click); window.MouseDown(click, MouseButton.Left); window.MouseUp(click, MouseButton.Left); Pump();
                Assert.True(Assert.Single(original.ObscuredShapes).Locked);
                Assert.True(original.Locked);
                Assert.True(settings.LockOriginalImage);
                window.MouseDown(click, MouseButton.Left); window.MouseUp(click, MouseButton.Left); Pump();
                Assert.False(Assert.Single(original.ObscuredShapes).Locked);
                Assert.True(original.Locked);
                Assert.True(settings.LockOriginalImage);
            }
            finally { window.Close(); }
        }
        finally { SettingsRoot.Current = old; dir.Delete(true); }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void RadiusAndAngleAreCompactAndLegacyRadiusIsNotRewritten(bool modern)
    {
        var old = SettingsRoot.Current;
        SettingsRoot.Current = new SettingsRoot();
        IncludeControls();
        var canvas = new DrawingCanvas { Tool = ToolType.Pointer };
        var shape = new GraphicRectangle(Colors.Black, 1, new Rect(10, 10, 700, 700)) { CornerRadius = 450, Angle = -140 };
        canvas.GraphicsList.Add(shape);
        var fields = EditorWindow.BuildPropertyBarFields(canvas, SettingsRoot.Current.Editor, (_, _, _) => { }).ToArray();
        var bar = new StackPanel { Width = 180, Spacing = 5 };
        foreach (var row in fields) bar.Children.Add(row);
        var layout = new DockPanel();
        DockPanel.SetDock(bar, Dock.Left);
        layout.Children.Add(bar);
        layout.Children.Add(new Border { Child = canvas, ClipToBounds = true });
        var window = new Window { Width = 800, Height = 600, Content = layout };
        var angle = fields[Array.FindIndex(ToolStyleFields.All.ToArray(), f => f.Skill == Skill.Angle)].Children.OfType<ThemedSpinner>().Single();
        var radius = fields[Array.FindIndex(ToolStyleFields.All.ToArray(), f => f.Skill == Skill.Radius)].Children.OfType<ThemedSpinner>().Single();
        angle.IsModern = radius.IsModern = modern;
        try
        {
            window.Show(); Pump();
            canvas.SetPanelSelection(shape, false); Pump();
            Assert.Equal("", angle.Suffix);
            Assert.Equal("", radius.Suffix);
            Assert.Contains("shortNumeric", radius.Classes);
            Assert.Equal(360d, radius.Max);
            Assert.Equal(450d, shape.CornerRadius);
            Assert.Equal(450d, radius.Value);
            var entry = radius.GetVisualDescendants().OfType<TextBox>()
                .Single(c => c.Name == "PART_TextBox" && c.IsEffectivelyVisible);
            Assert.Equal("450", entry.Text);
            Assert.True(entry.Focus()); Pump();
            entry.SelectAll();
            window.KeyTextInput("999");
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "");
            window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "");
            Pump();
            // The new explicit entry is capped even though the untouched original was over 360.
            Assert.Equal(360d, shape.CornerRadius);
            Assert.Equal(-140d, shape.Angle);
        }
        finally { window.Close(); SettingsRoot.Current = old; }
    }

    [AvaloniaFact]
    public void FilledRectangleDirectOpacityEditsTheSameAlphaInToolDefaultsAndSelection()
    {
        var old = SettingsRoot.Current;
        SettingsRoot.Current = new SettingsRoot();
        IncludeControls();
        var canvas = new DrawingCanvas { Tool = ToolType.FilledRectangle };
        var settings = SettingsRoot.Current.Editor.GetToolSettings(ToolType.FilledRectangle);
        settings.ObjectColor = Colors.Black;
        var rect = new GraphicFilledRectangle(Color.FromArgb(153, 10, 20, 30), new Rect(10, 10, 30, 30));
        var notRect = new GraphicRectangle(Colors.Green, 2, new Rect(60, 10, 30, 30));
        var fields = EditorWindow.BuildPropertyBarFields(canvas, SettingsRoot.Current.Editor, (_, _, _) => { }).ToArray();
        var item = fields[Array.FindIndex(ToolStyleFields.All.ToArray(), f => f.Skill == Skill.FillOpacity)];
        var spinner = item.Children.OfType<ThemedSpinner>().Single();
        var bar = new StackPanel { Width = 180 };
        foreach (var row in fields) bar.Children.Add(row);
        var layout = new DockPanel();
        DockPanel.SetDock(bar, Dock.Left);
        layout.Children.Add(bar);
        layout.Children.Add(new Border { Child = canvas, ClipToBounds = true });
        var window = new Window { Width = 800, Height = 600, Content = layout };
        try
        {
            window.Show(); Pump();
            Assert.True(item.IsVisible);
            spinner.SetCurrentValue(ThemedSpinner.ValueProperty, 50d); Pump();
            Assert.Equal((byte)128, settings.ObjectColor.A);
            settings.ObjectColor = Colors.Black; Pump();
            Assert.Equal(100d, spinner.Value);
            canvas.GraphicsList.Add(rect);
            canvas.GraphicsList.Add(notRect);
            canvas.Tool = ToolType.Pointer;
            canvas.SetPanelSelection(rect, false); Pump();
            Assert.True(item.IsVisible);
            Assert.Equal(60d, spinner.Value);
            spinner.SetCurrentValue(ThemedSpinner.ValueProperty, 40d); Pump();
            Assert.Equal(Color.FromArgb(102, 10, 20, 30), rect.ObjectColor);
            Assert.Equal(Colors.Green, notRect.ObjectColor);
            Assert.Equal(Colors.Black, settings.ObjectColor);
            canvas.ObjectColor = Color.FromArgb(51, 10, 20, 30); Pump();
            Assert.Equal(20d, spinner.Value);
            canvas.SetPanelSelection(notRect, false); Pump();
            Assert.False(item.IsVisible);
        }
        finally { window.Close(); SettingsRoot.Current = old; }
    }
}
