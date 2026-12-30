using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Prisc.Config;
using Prisc.Drawing;
using Prisc.Drawing.Graphics;
using Prisc.UI.Helpers;
using Xunit;

namespace Prisc.Ui.Tests;

[Collection(HeadlessApp.Collection)]
public sealed class FocusedTextClipboardTests
{
    private static void Keys(Window w, Key key, PhysicalKey physical, RawInputModifiers mods, string symbol = "")
    {
        w.KeyPress(key, mods, physical, symbol);
        w.KeyRelease(key, mods, physical, symbol);
        Dispatcher.UIThread.RunJobs();
    }

    private sealed class FocusFixture : Window
    {
        public void NotifyFocusLost() => Notify("HandleDeactivated");
        public void NotifyFocusRestored() => Notify("HandleActivated");
        private void Notify(string callback)
        {
            var method = typeof(WindowBase).GetMethod(callback,
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Assert.NotNull(method);
            method.Invoke(this, null);
        }
    }

    [AvaloniaFact]
    public void DelayedWindowCopyExpiresAfterSwitchEvenIfUserReturnsToSameWindow()
    {
        var origin = new FocusFixture();
        try {
            Assert.False(WindowNativeExtensions.ClipboardGesture(origin, w => w.IsActive && w.IsVisible)());
            origin.Show();
            origin.NotifyFocusRestored();
            var allowed = WindowNativeExtensions.ClipboardGesture(origin, w => w.IsActive && w.IsVisible);
            Assert.True(allowed());
            // The headless backend does not transfer OS focus between top-levels.
            // Deliver the same pair of Avalonia platform notifications as Windows.
            origin.NotifyFocusLost();
            Assert.False(allowed());
            origin.NotifyFocusRestored();
            Assert.True(origin.IsActive);
            Assert.False(allowed());
            Assert.True(WindowNativeExtensions.ClipboardGesture(origin, w => w.IsActive && w.IsVisible)());
        } finally { origin.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void NewDialogTextFieldGetsLocalPasteAndSpecializedWindowKeepsItsOwnRule(bool specialized)
    {
        int generalReads = 0, specialReads = 0;
        var box = new TextBox();
        var window = new Window { Content = box };
        using var defaults = FocusedTextClipboard.RegisterWindowDefaults(w =>
            FocusedTextClipboard.Attach(w, () => true,
                _ => { generalReads++; return Task.FromResult("Б №6"); },
                (_, _) => Task.FromResult(false)));
        if (specialized)
            FocusedTextClipboard.Attach(window, () => true,
                _ => { specialReads++; return Task.FromResult("Ё №6"); },
                (_, _) => Task.FromResult(false));
        try {
            window.Show();
            window.Activate();
            box.Focus();
            Dispatcher.UIThread.RunJobs();
            Keys(window, Key.V, PhysicalKey.V, RawInputModifiers.Control, "м");
            Assert.Equal(specialized ? "Ё №6" : "Б №6", box.Text);
            Assert.Equal(specialized ? 1 : 0, specialReads);
            Assert.Equal(specialized ? 0 : 1, generalReads);
        } finally { window.Close(); }
    }

    [Fact]
    public void WindowsTextConverterPreservesRussianAsciiAndSupplementaryCharacters()
    {
        // Use the very byte converter used by Clowd's CF_UNICODETEXT GetText/SetText.
        // No real OS clipboard, user data or code-page settings are accessed on any platform.
        const string input = "Ёж: Съешь ещё булку №6! 💬";
        var converter = new Clowd.Clipboard.Formats.TextUnicodeConverter();
        var type = converter.GetType();
        const System.Reflection.BindingFlags lookup = System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        var raw = (byte[])type.GetMethod("WriteToBytes", lookup).Invoke(converter, new object[] { input });
        var expected = System.Text.Encoding.Unicode.GetBytes(input);
        Assert.True(raw.Length >= expected.Length + 2 && raw.Length % 2 == 0);
        Assert.Equal(expected, raw.Take(expected.Length));
        Assert.All(raw.Skip(expected.Length), b => Assert.Equal(0, (int)b));
        Assert.Equal(input, type.GetMethod("ReadFromBytes", lookup).Invoke(converter, new object[] { raw }));
    }

    [AvaloniaTheory]
    [InlineData(ToolType.Text, false)]
    [InlineData(ToolType.StickyNote, false)]
    [InlineData(ToolType.Text, true)]
    [InlineData(ToolType.StickyNote, true)]
    public async Task RealDraftReplacesSelectionAndCutsOnlyAfterSuccessfulWrite(ToolType tool, bool overlay)
    {
        var before = SettingsRoot.Current;
        SettingsRoot.Current = new SettingsRoot();
        var canvas = new DrawingCanvas { IsOverlayMode = overlay, Tool = tool };
        var window = new Window { Width = 700, Height = 450, Content = new Border { Child = canvas } };
        string incoming = "Ёж 💬", copied = null;
        var authorize = true;
        var reads = 0;
        var writes = 0;
        var writeGate = new TaskCompletionSource<bool>();
        FocusedTextClipboard.Attach(window, () => authorize && (!overlay || canvas.IsTextEditing),
            allowed => { reads++; return Task.FromResult(allowed() ? incoming : null); },
            async (value, allowed) => {
                writes++;
                if (!await writeGate.Task || !allowed()) return false;
                copied = value;
                return true;
            });
        try {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var point = canvas.TranslatePoint(new Point(120, 120), window).Value;
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            var box = Assert.Single(canvas.Children.OfType<TextBox>());
            var graphic = Assert.IsAssignableFrom<GraphicText>(Assert.Single(canvas.GraphicsList));
            Assert.True(box.IsFocused);
            window.KeyTextInput("До старое после");
            Dispatcher.UIThread.RunJobs();
            box.SelectionStart = 3;
            box.SelectionEnd = 9;
            Assert.Equal("старое", box.SelectedText);
            Keys(window, Key.V, PhysicalKey.V, RawInputModifiers.Control, overlay ? "м" : "v");
            Assert.Equal("До Ёж 💬 после", box.Text);
            Assert.Equal(box.Text, graphic.Body);
            Assert.Equal(1, reads);
            Keys(window, Key.Z, PhysicalKey.Z, RawInputModifiers.Control, "z");
            Assert.Equal("До старое после", box.Text);

            box.SelectionStart = 3;
            box.SelectionEnd = 9;
            incoming = "Ёж\nдве строки 💬";
            Keys(window, Key.Insert, PhysicalKey.Insert, RawInputModifiers.Shift);
            Assert.Equal("До Ёж\nдве строки 💬 после", box.Text.Replace("\r\n", "\n"));
            Assert.Equal(2, reads);
            box.SelectionStart = 3;
            box.SelectionEnd = 5;
            Keys(window, Key.X, PhysicalKey.X, RawInputModifiers.Control, overlay ? "ч" : "x");
            Assert.Equal("Ёж", box.SelectedText);
            Assert.Equal(1, writes);
            writeGate.SetResult(true);
            await Task.Yield();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Ёж", copied);
            Assert.Equal("До \nдве строки 💬 после", box.Text.Replace("\r\n", "\n"));
            Keys(window, Key.Z, PhysicalKey.Z, RawInputModifiers.Control, "z");
            Assert.StartsWith("До Ёж", box.Text);

            box.SelectionStart = 3;
            box.SelectionEnd = 5;
            writeGate = new TaskCompletionSource<bool>();
            Keys(window, Key.X, PhysicalKey.X, RawInputModifiers.Control, overlay ? "ч" : "x");
            writeGate.SetResult(false);
            await Task.Yield();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Ёж", box.SelectedText);  // busy clipboard never deletes content
            box.SelectionEnd = box.SelectionStart = box.Text.Length;
            Keys(window, Key.Enter, PhysicalKey.Enter, RawInputModifiers.Shift);
            window.KeyTextInput("хвост");
            Dispatcher.UIThread.RunJobs();
            Assert.EndsWith("\nхвост", box.Text.Replace("\r\n", "\n"));
            Assert.True(canvas.IsTextEditing);
            authorize = false;
            box.Paste();
            Assert.Equal(2, reads);
        } finally {
            window.Close();
            SettingsRoot.Current = before;
        }
    }

    [AvaloniaTheory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task PendingClipboardGestureExpiresEvenWhenOriginalFocusOrCaretReturns(bool cut, bool moveCaret)
    {
        var box = new TextBox { Text = "До старое после" };
        var other = new TextBox { Text = "Другая строка" };
        var window = new Window { Content = new StackPanel { Children = { box, other } } };
        var ready = new TaskCompletionSource<bool>();
        int attempted = 0, afterWait = 0;
        FocusedTextClipboard.Attach(window, () => true,
            async permit => { attempted++; await ready.Task; if (permit()) afterWait++; return "Новый текст"; },
            async (text, permit) => { attempted++; await ready.Task; if (permit()) afterWait++; return true; });
        try {
            window.Show();
            box.Focus();
            box.SelectionStart = 3;
            box.SelectionEnd = 9;
            Keys(window, cut ? Key.X : Key.V, cut ? PhysicalKey.X : PhysicalKey.V, RawInputModifiers.Control);
            Assert.Equal(1, attempted);
            if (moveCaret) {
                box.SelectionStart = 0;
            } else {
                other.Focus();
                box.Focus();
            }
            box.SelectionStart = 3;
            box.SelectionEnd = 9;
            Assert.Equal("старое", box.SelectedText);
            ready.SetResult(true);
            await Task.Yield();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(0, afterWait); // grant expired, even though final observations match
            Assert.Equal("До старое после", box.Text);
            Assert.Equal("Другая строка", other.Text);
        } finally { window.Close(); }
    }
}
