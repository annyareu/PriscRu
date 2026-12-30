using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Prisc.UI.Helpers;

/// <summary>Scope the standard Windows text-editing commands to this window and its exact
/// focused textbox, including retries while another process has the clipboard open. Hooking
/// the control's routed *clipboard commands* covers native shortcuts, context menu and toolbar
/// without taking over key bindings, the canvas image-paste path or other windows.</summary>
internal static class FocusedTextClipboard
{
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Window, object> Attached = new();
    private static bool _installed;

    // Application-local routed text events only. There is no system clipboard listener.
    // Specialized editors attach in their constructors before the default window-open handler.
    internal static void InstallWindowDefaults()
    {
        if (_installed || !OperatingSystem.IsWindows())
            return;
        _installed = true;
        RegisterWindowDefaults(window => Attach(window, () => WindowNativeExtensions.CanAccessClipboard(window)));
    }

    internal static IDisposable RegisterWindowDefaults(Action<Window> attach) =>
        Window.WindowOpenedEvent.AddClassHandler<Window>((window, _) => attach(window));

    // A window-local native boundary. Headless routing tests supply an in-memory clipboard
    // and a simulated OS foreground owner; the app always uses this actual native boundary.
    // The edit-context predicates and the focus-expiry mechanism remain the same.
    internal sealed record Backend(Func<Window, bool> IsForeground,
        Func<Window, Func<bool>, Task<string>> ReadText,
        Func<Window, string, Func<bool>, Task<bool>> WriteText)
    {
        internal static readonly Backend Native = new(WindowNativeExtensions.CanAccessClipboard,
            (window, allowed) => ClipboardImpl.GetClipboardText(window.Clipboard, allowed),
            (window, text, allowed) => ClipboardImpl.SetClipboardText(window.Clipboard, text, allowed));
    }

    internal static void Attach(Window window, Func<bool> context, Backend backend)
    {
        // Preserve the usual native TextBox handling outside Windows. An explicitly
        // supplied backend exercises the guarded route on every headless test runner.
        if (backend == null && !OperatingSystem.IsWindows())
            return;
        backend ??= Backend.Native;
        Attach(window, () => context() && backend.IsForeground(window),
            allowed => backend.ReadText(window, allowed),
            (text, allowed) => backend.WriteText(window, text, allowed));
    }

    internal static void Attach(Window window, Func<bool> foreground)
    {
        if (OperatingSystem.IsWindows())
            Attach(window, foreground, allowed => ClipboardImpl.GetClipboardText(window.Clipboard, allowed),
                (text, allowed) => ClipboardImpl.SetClipboardText(window.Clipboard, text, allowed));
    }

    internal static void Attach(Window window, Func<bool> foreground,
        Func<Func<bool>, Task<string>> read, Func<string, Func<bool>, Task<bool>> write)
    {
        if (Attached.TryGetValue(window, out _))
            return;
        Attached.Add(window, new object());
        window.AddHandler(TextBox.PastingFromClipboardEvent, OnEdit);
        window.AddHandler(TextBox.CopyingToClipboardEvent, OnEdit);
        window.AddHandler(TextBox.CuttingToClipboardEvent, OnEdit);

        async void OnEdit(object sender, RoutedEventArgs e)
        {
            if (e.Handled || e.Source is not TextBox box)
                return;
            e.Handled = true; // decline the framework's unconditional post-await insertion/cut
            var paste = e.RoutedEvent == TextBox.PastingFromClipboardEvent;
            var cut = e.RoutedEvent == TextBox.CuttingToClipboardEvent;
            if (!(paste ? box.CanPaste : cut ? box.CanCut : box.CanCopy))
                return;
            var revoked = false;
            bool Permitted() => !revoked && foreground() && box.IsFocused
                && ReferenceEquals(window.FocusManager?.GetFocusedElement(), box)
                && ReferenceEquals(TopLevel.GetTopLevel(box), window);
            if (!Permitted())
                return;

            // Losing then regaining focus during a busy clipboard is a new editing session.
            // A moved caret, different selection or changed text also expires this one gesture.
            void Revoke(object _, EventArgs __) => revoked = true;
            void PropertyChanged(object _, AvaloniaPropertyChangedEventArgs c)
            {
                if (c.Property == TextBox.TextProperty || c.Property == TextBox.CaretIndexProperty ||
                    c.Property == TextBox.SelectionStartProperty || c.Property == TextBox.SelectionEndProperty ||
                    c.Property == TextBox.IsReadOnlyProperty || c.Property == TextBox.PasswordCharProperty)
                    revoked = true;
            }
            window.Deactivated += Revoke;
            box.LostFocus += Revoke;
            box.PropertyChanged += PropertyChanged;
            try {
                if (paste) {
                    var value = await read(Permitted);
                    if (!String.IsNullOrEmpty(value) && Permitted())
                        box.SelectedText = value; // TextBox.HandleTextInput: selection, caret, multiline and undo.
                } else {
                    var value = box.SelectedText;
                    if (!String.IsNullOrEmpty(value) && await write(value, Permitted) && cut && Permitted())
                        box.SelectedText = String.Empty; // only after confirmed clipboard write to the same selection
                }
            } catch (Exception ex) {
                Debug.WriteLine($"Text clipboard operation failed ({ex.GetType().Name}).");
            } finally {
                box.PropertyChanged -= PropertyChanged;
                box.LostFocus -= Revoke;
                window.Deactivated -= Revoke;
            }
        }
    }
}
