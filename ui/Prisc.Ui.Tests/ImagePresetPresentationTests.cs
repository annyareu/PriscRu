using System;
using System.IO;
using System.Linq;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Prisc.Config;
using Prisc.Config.Presets;
using Prisc.UI.Controls.Presets;
using Xunit;

namespace Prisc.Ui.Tests;

[Collection(HeadlessApp.Collection)]
public class ImagePresetPresentationTests
{
    static PresetMenuSource<ImageSavePreset> Menu(ImagePresetKind kind, Action more = null) =>
        new(kind, p => p.Description, () => kind.LastUsedKey, _ => { }, more, () => { });

    [AvaloniaFact]
    public void EyeAndPencilOnBothTypes_UseRealMenuAndRetainOriginals()
    {
        PriscRuAcceptanceLocalizationTests.IncludeApplicationResources();
        var mine = new ImageSavePreset { Name = "My copy" };
        var editor = new SettingsEditor { CustomImageSavePresets = new() { mine } };
        var kind = new ImagePresetKind(editor);
        var list = new CustomPresetsList<ImageSavePreset>(kind, ImagePresetFields.Instance, () => {});
        var window = new Window { Width = 620, Height = 670, Content = list };
        window.Show();
        void Pump() => Dispatcher.UIThread.RunJobs();
        static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        try
        {
            Pump();
            window.RequestedThemeVariant = ThemeVariant.Dark; Pump();
            var menu = Menu(kind);
            var first = menu.GetItems()[0];
            Button Btn(string key, string title) => list.GetVisualDescendants().OfType<Button>().Single(b =>
                AutomationProperties.GetName(b) == Prisc.Localization.Loc.T(key, title));
            var eye = Btn("ImagePreset_HideFromSave", first.Title);
            var pencil = Btn("ImagePreset_Rename", first.Title);
            Assert.NotNull(((PathIcon)eye.Content).Data);
            Assert.True(list.TryFindResource("IconPresetRenameText", out var renameGlyph));
            Assert.Same(renameGlyph, ((PathIcon)pencil.Content).Data);
            Assert.True(list.TryFindResource("IconEye", out var eyeGlyph));
            Assert.Same(eyeGlyph, ((PathIcon)eye.Content).Data);
            void AssertActionsAtLeft(string title, Button eyeButton, Button pencilButton)
            {
                Assert.Same(eyeButton.Parent, pencilButton.Parent);
                Assert.True(eyeButton.Bounds.Bottom <= pencilButton.Bounds.Top);
                var actions = Assert.IsType<StackPanel>(eyeButton.Parent);
                var header = Assert.IsType<Grid>(actions.Parent);
                var nameHeader = header.Children.OfType<Border>().Single(b => AutomationProperties.GetName(b) == title);
                Assert.True(actions.Bounds.Right <= nameHeader.Bounds.Left);
                Assert.Equal(0, Grid.GetColumn(header.Children[0])); // reorder grip remains first
                Assert.Equal(1, Grid.GetColumn(actions));
                Assert.Equal(2, Grid.GetColumn(nameHeader));
            }
            AssertActionsAtLeft(first.Title, eye, pencil);
            AssertActionsAtLeft("My copy", Btn("ImagePreset_HideFromSave", "My copy"), Btn("ImagePreset_Rename", "My copy"));
            Color EyeColor(Button b) => Assert.IsAssignableFrom<ISolidColorBrush>(((PathIcon)b.Content).Foreground).Color;
            Assert.Equal(Colors.White, EyeColor(eye));
            Click(eye); Pump();
            Assert.DoesNotContain(menu.GetItems(), i => i.Id == first.Id);
            Assert.Equal(Color.Parse("#909090"), EyeColor(eye));
            Assert.True(list.TryFindResource("IconEyeOff", out var hiddenEyeGlyph));
            Assert.Same(hiddenEyeGlyph, ((PathIcon)eye.Content).Data);
            window.RequestedThemeVariant = ThemeVariant.Light; Pump();
            Assert.Equal(Color.Parse("#777777"), EyeColor(eye));
            Assert.Equal(Color.Parse("#202020"), EyeColor(Btn("ImagePreset_HideFromSave", "My copy")));
            window.RequestedThemeVariant = ThemeVariant.Dark; Pump();
            Assert.Equal(Color.Parse("#909090"), EyeColor(eye));
            Click(pencil); Pump();
            var input = list.GetVisualDescendants().OfType<TextBox>().Single(b => b.IsEffectivelyVisible && b.Text == first.Title);
            input.Text = "Save as picture";
            input.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter }); Pump();
            Click(Btn("ImagePreset_ShowInSave", "Save as picture")); Pump();
            Assert.Equal(Colors.White, EyeColor(eye));
            var restored = menu.GetItems().Single(i => i.Id == first.Id);
            Assert.Equal("Save as picture", restored.Title);
            Assert.Equal(first.Caption, restored.Caption);
            Assert.Same(ImageSavePreset.MaximumQuality, CustomPresets.Find(kind, first.Id));
            Click(Btn("ImagePreset_Rename", restored.Title)); Pump();
            input.Text = "discard";
            input.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape }); Pump();
            Assert.Equal(restored, menu.GetItems().First());
            Click(Btn("ImagePreset_Rename", "My copy")); Pump();
            var customName = list.GetVisualDescendants().OfType<TextBox>().Single(b => b.IsEffectivelyVisible && b.Text == "My copy");
            customName.Text = "My edited copy";
            customName.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter }); Pump();
            Click(Btn("ImagePreset_HideFromSave", "My edited copy")); Pump();
            Assert.DoesNotContain(menu.GetItems(), i => i.Id == kind.IdOf(mine));
            Assert.Equal(mine.Id, Assert.Single(editor.CustomImageSavePresets).Id);
            list.ResetAll(); Pump();
            Assert.False(kind.IsCustomized);
            Assert.Equal(4, menu.GetItems().Count);
            Assert.Equal(first, menu.GetItems()[0]);
        }
        finally { window.Close(); }
    }

    [Fact]
    public void AllHiddenPreservesOrderCopyAndSessionAndManualSave()
    {
        var mine = new ImageSavePreset { Name = "My JPEG", Format = ImageSaveFormat.Jpeg, Quality = 63 };
        var editor = new SettingsEditor { CustomImageSavePresets = new() { mine }, DefaultCopyPresetId = mine.Id,
            LastSavePresetId = mine.Id };
        var kind = new ImagePresetKind(editor);
        var key = kind.IdOf(mine);
        CustomPresets.MoveDisplayed(kind, key, -3);
        var order = editor.ImageSavePresetOrder.ToArray();
        foreach (var p in CustomPresets.Displayed(kind)) kind.SetHidden(kind.IdOf(p), true);
        int manual = 0;
        var source = Menu(kind, () => manual++);
        Assert.Empty(source.GetItems());
        Assert.True(source.ShowMore); source.More(); Assert.Equal(1, manual);
        Assert.Equal(key, kind.LastUsedKey);
        Assert.Same(mine, editor.ResolveCopyPreset());
        Assert.Equal(63, editor.ResolveCopyPreset().Quality);
        Assert.Equal(order, editor.ImageSavePresetOrder);
        foreach (var p in CustomPresets.Displayed(kind)) kind.SetHidden(kind.IdOf(p), false);
        Assert.Equal(order, source.GetItems().Select(i => i.Id));
        kind.SetHidden(key, true);
        CustomPresets.Delete(kind, key);
        Assert.False(kind.IsHidden(key));
    }

    [Fact]
    public void DisplaySettingsRoundTripInProductionConfig()
    {
        Prisc.Interop.Testing.InteropTestGate.Require();
        string path = Path.Combine(Path.GetTempPath(), "PriscSettingsTests", Guid.NewGuid() + ".json");
        try
        {
            var settings = SettingsService.Load(path);
            var kind = new ImagePresetKind(settings.Editor);
            string id = kind.IdOf(ImageSavePreset.MaximumQuality);
            kind.SetHidden(id, true); kind.SetBuiltInLabel(id, "Сохранить как картинку");
            SettingsService.Save(settings, path);
            var reopened = new ImagePresetKind(SettingsService.Load(path).Editor);
            Assert.True(reopened.IsHidden(id));
            Assert.Equal("Сохранить как картинку", reopened.Label(id));
            Assert.Same(ImageSavePreset.MaximumQuality, CustomPresets.Find(reopened, id));
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }
}
