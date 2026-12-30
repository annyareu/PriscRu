using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Prisc.Config;
using Prisc.Config.Presets;
using Prisc.UI.Controls.Presets;
using Prisc.UI.Dialogs.ColorPicker;
using Prisc.UI.Dialogs;
using Xunit;

namespace Prisc.Ui.Tests;

[Collection(HeadlessApp.Collection)]
public class PresetColorKeyboardTests
{
    private static void Pump() => Dispatcher.UIThread.RunJobs();

    [AvaloniaFact]
    public void ActualPresetMenu_DeleteOnlyFocusedCustomOnRelease_EvenOnRepeat()
    {
        PriscRuAcceptanceLocalizationTests.IncludeApplicationResources();
        var builtins = ImageSavePreset.BuiltIns.Select(p => p.Id).ToArray();
        var mine = new ImageSavePreset { Name = "Mine" };
        var other = new ImageSavePreset { Name = "Other" };
        var editor = new SettingsEditor { CustomImageSavePresets = new() { mine, other } };
        var kind = new ImagePresetKind(editor);
        var writes = 0;
        var source = new PresetMenuSource<ImageSavePreset>(kind, null, () => kind.IdOf(mine),
            _ => throw new Exception("Delete selected a preset"), () => throw new Exception("Delete opened options"), () => writes++);
        var menu = new PresetMenu();
        var anchor = new Button { Content = "Save" };
        var win = new Window { Content = new StackPanel { Children = { anchor, menu } } };
        win.AddHandler(InputElement.KeyDownEvent, (_,e) => { if (!e.Handled) menu.HandleKey(e); }, RoutingStrategies.Tunnel);
        win.Show();
        try
        {
            menu.Open(anchor, source); Pump();
            Button Row(string title) => menu.FindControl<StackPanel>("rowsPanel")!.GetVisualDescendants()
                .OfType<Button>().Single(b => AutomationProperties.GetName(b) == title);
            void Send(Button b, bool down, KeyModifiers mods = KeyModifiers.None)
            {
                b.RaiseEvent(new KeyEventArgs { RoutedEvent = down ? InputElement.KeyDownEvent : InputElement.KeyUpEvent,
                    Source = b, Key = Key.Delete, PhysicalKey = PhysicalKey.Delete, KeyModifiers = mods });
                Pump();
            }
            var builtin = Row(source.GetItems().First(i => i.IsBuiltIn).Title);
            builtin.Focus(); Send(builtin, true); Send(builtin, false);
            var custom = Row("Mine"); custom.Focus(); Assert.True(custom.IsFocused);
            Send(custom, true, KeyModifiers.Shift); Send(custom, false, KeyModifiers.Shift);
            Send(custom, true); builtin.Focus(); custom.Focus(); Send(custom, false);
            Assert.Equal(0, writes);
            Send(custom, true); Send(custom, true); Assert.Equal(0, writes);
            Send(custom, false); Assert.Equal(1, writes);
            Assert.DoesNotContain("Mine", menu.RowTitles); Assert.Contains("Other", menu.RowTitles);
            Assert.Equal(builtins, ImageSavePreset.BuiltIns.Select(p => p.Id));
            Assert.True(menu.IsOpen);
        }
        finally { menu.Close(); win.Close(); }
    }

    [AvaloniaFact]
    public void ActualSettingsCustomPreset_DeleteInNameDoesNotRemovePreset_HeaderDeletesOnce()
    {
        PriscRuAcceptanceLocalizationTests.IncludeApplicationResources();
        var item = new ImageSavePreset { Name = "CustomName" };
        var untouched = new ImageSavePreset { Name = "Keep" };
        var editor = new SettingsEditor { CustomImageSavePresets = new() { item, untouched } };
        var kind = new ImagePresetKind(editor);
        var list = new CustomPresetsList<ImageSavePreset>(kind, ImagePresetFields.Instance, () => { });
        var win = new Window { Width = 850, Height = 750, Content = list };
        win.Show();
        try
        {
            Pump();
            var header = list.GetVisualDescendants().OfType<Border>().Single(x => x.Focusable &&
                AutomationProperties.GetName(x) == "CustomName");
            Assert.True(header.Focus()); Pump();
            win.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            win.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null); Pump();
            var name = list.GetVisualDescendants().OfType<TextBox>().Single(t => t.Text == "CustomName");
            Assert.True(name.Focus()); name.SelectionStart = 0; name.SelectionEnd = 1;
            win.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
            win.KeyRelease(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null); Pump();
            Assert.Equal("ustomName", name.Text); Assert.Equal(2, editor.CustomImageSavePresets.Count);
            Assert.True(header.Focus()); Pump();
            win.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
            win.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
            Assert.Equal(2, editor.CustomImageSavePresets.Count);
            win.KeyRelease(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null); Pump();
            Assert.Equal(untouched.Id, Assert.Single(editor.CustomImageSavePresets).Id);
        }
        finally { win.Close(); }
    }

    // Only the native Windows clipboard backend is replaced. Both the toolbar and the
    // input route still calculate and write their real payload, into the test clipboard.
    private sealed class TestColorDialog : ColorDialog
    {
        public TestColorDialog() : base(Color.FromRgb(0x31, 0x52, 0x73)) { ClipboardForeground = _ => true; }
        internal override bool GuardWindowsTextClipboard => false;
        public List<string> Writes { get; } = new();
        public override async Task<bool> CopyTextAsync(string text)
        {
            Writes.Add(text);
            await Clipboard!.SetTextAsync(text);
            return true;
        }
    }

    [AvaloniaFact]
    public async Task ActualColorDialog_CtrlCCopiesSelectedHexButLeavesHexSubstringAndAltGrAlone()
    {
        PriscRuAcceptanceLocalizationTests.IncludeApplicationResources();
        var dlg = new TestColorDialog();
        dlg.Show();
        try
        {
            Pump();
            var sink = dlg.FindControl<Control>("focusSink")!;
            Assert.True(sink.Focus()); Pump();
            void Press(Key key, RawInputModifiers mods, PhysicalKey physical, string text)
            {
                dlg.KeyPress(key, mods, physical, text); dlg.KeyRelease(key, mods, physical, text); Pump();
            }
            Press(Key.C, RawInputModifiers.Control, PhysicalKey.C, "c"); await Task.Yield();
            Assert.Equal("#315273", await dlg.Clipboard!.TryGetTextAsync());
            Press(Key.Oem1, RawInputModifiers.Control, PhysicalKey.C, "с"); await Task.Yield();
            Press(Key.C, RawInputModifiers.Control | RawInputModifiers.Alt, PhysicalKey.C, "c");
            Assert.Equal(new[]{ "#315273", "#315273" }, dlg.Writes);
            var hex = dlg.SimpleTab.FindControl<TextBox>("txtHex")!;
            Assert.True(hex.Focus()); hex.SelectionStart = 1; hex.SelectionEnd = 3;
            var expected = hex.SelectedText; Assert.Equal(2, expected.Length);
            Press(Key.C, RawInputModifiers.Control, PhysicalKey.C, "c"); await Task.Yield();
            Assert.Equal(expected, await dlg.Clipboard.TryGetTextAsync()); Assert.Equal(2, dlg.Writes.Count);
        }
        finally { dlg.Close(); }
    }

    [AvaloniaFact]
    public async Task ActualImageTab_PasteUsesVisibleImageTabOnlyAndPreservesTextEditing()
    {
        PriscRuAcceptanceLocalizationTests.IncludeApplicationResources();
        var dlg = new TestColorDialog();
        var reads = 0;
        dlg.ImageTab.ReadClipboardBitmapAsync = (_, allowed) => { if (allowed()) reads++; return Task.FromResult<Avalonia.Media.Imaging.Bitmap>(null!); };
        dlg.ImageTab.ReadClipboardFilesAsync = (_, allowed) => Task.FromResult<string[]>(null);
        dlg.Show();
        try
        {
            Pump();
            void Press(Key key, RawInputModifiers mods, PhysicalKey physical, string symbol)
            {
                dlg.KeyPress(key, mods, physical, symbol); dlg.KeyRelease(key, mods, physical, symbol); Pump();
            }
            var sink = dlg.FindControl<Control>("focusSink")!;
            Assert.True(sink.Focus());
            Press(Key.V, RawInputModifiers.Control, PhysicalKey.V, "v");
            Assert.Equal(0, reads);
            dlg.ActiveTab = ColorDialogTabKind.Image; Pump(); Assert.True(dlg.ImageTab.IsEffectivelyVisible);
            Assert.True(sink.Focus());
            var hint = dlg.ImageTab.FindControl<TextBlock>("pasteHint")!;
            string initialHint = hint.Text!;
            Press(Key.V, RawInputModifiers.Control | RawInputModifiers.Alt, PhysicalKey.V, "v");
            Assert.Equal(0, reads);
            Press(Key.Oem1, RawInputModifiers.Control, PhysicalKey.V, "м"); await Task.Yield();
            Assert.Equal(1, reads);
            Assert.NotEqual(initialHint, hint.Text);
            Press(Key.V, RawInputModifiers.Control, PhysicalKey.V, "v"); await Task.Yield();
            Assert.Equal(2, reads);
            dlg.ClipboardForeground = _ => false;
            Press(Key.V, RawInputModifiers.Control, PhysicalKey.V, "v"); await Task.Yield();
            Assert.Equal(2, reads); // stale routed key cannot start a background clipboard read
            dlg.ClipboardForeground = _ => true;
            dlg.ActiveTab = ColorDialogTabKind.Simple; Pump();
            var hex = dlg.SimpleTab.FindControl<TextBox>("txtHex")!;
            Assert.True(hex.Focus()); hex.SelectionStart = 0; hex.SelectionEnd = hex.Text!.Length;
            await dlg.Clipboard!.SetTextAsync("#123456");
            Press(Key.V, RawInputModifiers.Control, PhysicalKey.V, "v"); await Task.Yield();
            Assert.Equal("#123456", hex.Text); Assert.Equal(2, reads);
        }
        finally { dlg.Close(); }
    }

    [AvaloniaFact]
    public async Task ActualProviderChecklist_CtrlASelectsOnlyAvailableAndDoesNotConfirmTransfer()
    {
        PriscRuAcceptanceLocalizationTests.IncludeApplicationResources();
        var owner = new Window(); owner.Show();
        try
        {
            var task = ProviderMultiSelectDialog.ShowAsync(owner, "Test", "Test", "Accept", new[]
            {
                new ProviderMultiSelectDialog.Item { Key = "one", Name = "One" },
                new ProviderMultiSelectDialog.Item { Key = "two", Name = "Two" },
                new ProviderMultiSelectDialog.Item { Key = "other", Name = "Unavailable", IsAvailable = false }
            });
            Pump(); var wnd = Assert.Single(owner.OwnedWindows);
            var boxes = wnd.GetVisualDescendants().OfType<CheckBox>().ToList();
            Assert.Equal(4, boxes.Count);
            var row = boxes.Last(b => b.IsEnabled); Assert.True(row.Focus()); Pump();
            wnd.KeyPress(Key.A, RawInputModifiers.Control | RawInputModifiers.Alt, PhysicalKey.A, "a");
            wnd.KeyRelease(Key.A, RawInputModifiers.Control | RawInputModifiers.Alt, PhysicalKey.A, "a"); Pump();
            Assert.All(boxes, b => Assert.NotEqual(true, b.IsChecked));
            wnd.KeyPress(Key.Oem1, RawInputModifiers.Control, PhysicalKey.A, "ф");
            wnd.KeyRelease(Key.Oem1, RawInputModifiers.Control, PhysicalKey.A, "ф"); Pump();
            Assert.All(boxes.Where(b => b.IsEnabled), b => Assert.Equal(true, b.IsChecked));
            Assert.NotEqual(true, Assert.Single(boxes, b => !b.IsEnabled).IsChecked);
            Assert.False(task.IsCompleted);
            wnd.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            if (wnd.IsVisible) wnd.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); Pump();
            Assert.True(task.IsCompleted); Assert.Null(await task);
        }
        finally { foreach (var child in owner.OwnedWindows.ToArray()) child.Close(); owner.Close(); }
    }
}
