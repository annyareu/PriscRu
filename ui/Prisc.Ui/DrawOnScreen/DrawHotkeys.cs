using System;
using System.Collections.Generic;
using Avalonia.Input;
using Prisc.UI.Controls;

namespace Prisc.UI.DrawOnScreen
{
    /// <summary>
    /// The draw-on-screen hotkeys (issue #110), live while the session has the keyboard. Every
    /// tile on the toolbar has one: the primary lane's are single keys hinted on the tiles (and named
    /// in their tooltips), matching the image editor's tool letters where the tools are shared; the
    /// secondary lane's are named in the tooltips only. Delete removes the select tool's selection,
    /// which has no tile.
    /// <para>
    /// The gestures are written the Windows way; on macOS Control is read as ⌘ (<see cref="SimpleKeyGesture.ForApp"/>).
    /// An instance routes one window's key edges onto an <see cref="IDrawOnScreenController"/>; it
    /// tracks the keys held so an auto-repeat only repeats what is safe to (Undo), never a toggle.
    /// </para>
    /// </summary>
    public sealed class DrawHotkeys
    {
        /// <summary>Stops drawing: the ink stays up and the mouse goes to the desktop, while the keys stay ours.
        /// A frozen session has no desktop to go to, so there it closes.</summary>
        public static SimpleKeyGesture ClickThrough { get; } = new(Key.Escape);
        public static SimpleKeyGesture Hide { get; } = new(Key.H);
        public static SimpleKeyGesture ToggleKeys { get; } = new(Key.K, KeyModifiers.Control);
        public static SimpleKeyGesture Undo { get; } = new(Key.Z, KeyModifiers.Control);
        public static SimpleKeyGesture ClearAll { get; } = new(Key.Delete, KeyModifiers.Control);
        public static SimpleKeyGesture DeleteSelection { get; } = new(Key.Delete);
        public static SimpleKeyGesture SelectAll { get; } = new(Key.A, KeyModifiers.Control);
        public static SimpleKeyGesture Close { get; } = new(Key.W, KeyModifiers.Control);

        /// <summary>The tool letters. Shared tools take the image editor's (its ToolRegistry); the select
        /// tool is S, since Escape is click-through's here, and the eraser, which the editor lacks, is X.</summary>
        public static SimpleKeyGesture Tool(ToolType tool) => new(tool switch
        {
            ToolType.Pointer => Key.S,
            ToolType.Brush => Key.B,
            ToolType.Arrow => Key.A,
            ToolType.Line => Key.L,
            ToolType.Rectangle => Key.R,
            ToolType.Ellipse => Key.E,
            ToolType.Text => Key.T,
            ToolType.Count => Key.C,
            ToolType.Eraser => Key.X,
            _ => throw new ArgumentOutOfRangeException(nameof(tool), tool, "Not a draw-on-screen tool."),
        });

        /// <summary>1–4, thinnest first.</summary>
        public static SimpleKeyGesture Size(int index) => new(Key.D1 + index);

        /// <summary>Shift+1–8, in palette order.</summary>
        public static SimpleKeyGesture Color(int index) => new(Key.D1 + index, KeyModifiers.Shift);

        /// <summary>Every binding, aliases included: Delete and Backspace both delete the selection (a Mac's
        /// delete key is Backspace), and on macOS ⌘Backspace also clears all, as ⌘Delete is a key few
        /// Mac keyboards have.</summary>
        public static IReadOnlyList<(SimpleKeyGesture Gesture, Action<IDrawOnScreenController> Run)> Bindings { get; } = BuildBindings();

        private readonly IDrawOnScreenController _controller;
        private readonly HashSet<Key> _held = new();
        private bool _selectionKeyBound;
        private readonly Action<bool> _inkShift;
        private readonly Func<Key, KeyModifiers, bool> _stepStroke;

        // Physical S works independently of the active keyboard layout. Other hotkeys retain their
        // existing mapping. TextBox input is filtered by the host, never by this mapping.
        public static Key SelectionKey(Key key, PhysicalKey physical) => physical == PhysicalKey.S ? Key.S : key;

        // Ctrl shortcuts must also work in a Russian layout; bare tool letters keep their
        // existing mapping. A release must clear the held key even after Ctrl was released.
        internal static Key CommandKey(KeyEventArgs e, bool releasing = false)
        {
            if (releasing || e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta))
                foreach (var key in new[] { Key.A, Key.Z, Key.K, Key.W })
                    if (AcceleratedButton.MatchesAccelerator(e, key))
                        return key;
            return SelectionKey(e.Key, e.PhysicalKey);
        }

        public DrawHotkeys(IDrawOnScreenController controller, Action<bool> inkShift = null, Func<Key, KeyModifiers, bool> stepStroke = null)
        {
            _inkShift = inkShift;
            _stepStroke = stepStroke;
            _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        }

        /// <summary>A key went down. Returns whether a hotkey took it. An auto-repeat of a hotkey is
        /// taken (and swallowed) without running again, except for Undo.</summary>
        public bool KeyDown(Key key, KeyModifiers modifiers)
        {
            var repeat = !_held.Add(key);
            if (!repeat && key is Key.LeftShift or Key.RightShift)
                _inkShift?.Invoke(true);
            if (modifiers == KeyModifiers.Shift && key is (Key.Left or Key.Up or Key.Right or Key.Down)
                && _stepStroke?.Invoke(key, modifiers) == true) return true;
            if (Find(key, modifiers) is not { } run)
                return false;

            if (!repeat || Matches(Undo, key, modifiers))
            {
                if (key == Key.S)
                    _selectionKeyBound = true;
                run(_controller);
            }
            return true;
        }

        internal void KeyUp(KeyEventArgs e)
        {
            var logical = SelectionKey(e.Key, e.PhysicalKey);
            var mapped = CommandKey(e, releasing: true);
            KeyUp(logical, e.KeyModifiers);
            if (mapped != logical)
                KeyUp(mapped, e.KeyModifiers);
        }

        public void KeyUp(Key key, KeyModifiers modifiers = KeyModifiers.None)
        {
            _held.Remove(key);
            if ((key is Key.LeftShift or Key.RightShift) && (modifiers & KeyModifiers.Shift) == 0)
                _inkShift?.Invoke(false);
            if (key == Key.S && _selectionKeyBound)
            {
                _selectionKeyBound = false;
                _controller.EndTemporarySelection();
            }
        }

        /// <summary>Forget held keys only after the session loses the keyboard, not on internal focus changes.</summary>
        public void Reset()
        {
            if (_selectionKeyBound)
                KeyUp(Key.S);
            _held.Clear();
        }

        /// <summary>The command bound to <paramref name="key"/> with exactly <paramref name="modifiers"/>, or null.</summary>
        public static Action<IDrawOnScreenController> Find(Key key, KeyModifiers modifiers)
        {
            foreach (var (gesture, run) in Bindings)
            {
                if (Matches(gesture, key, modifiers))
                    return run;
            }

            return null;
        }

        /// <summary>A gesture as a tooltip names it: "Ctrl+Z" (⌘ as "Cmd" on macOS), "Shift+1".</summary>
        public static string Label(SimpleKeyGesture gesture) => gesture.ForApp().ToString();

        /// <summary>A gesture's key alone, as a tile's hint shows it: "B", "Esc".</summary>
        public static string Hint(SimpleKeyGesture gesture) => Label(new SimpleKeyGesture(gesture.Key));

        private static bool Matches(SimpleKeyGesture gesture, Key key, KeyModifiers modifiers)
        {
            var app = gesture.ForApp();
            const KeyModifiers relevant = KeyModifiers.Control | KeyModifiers.Shift | KeyModifiers.Alt | KeyModifiers.Meta;
            return app.Key == key && app.Modifiers == (modifiers & relevant);
        }

        private static List<(SimpleKeyGesture, Action<IDrawOnScreenController>)> BuildBindings()
        {
            var bindings = new List<(SimpleKeyGesture, Action<IDrawOnScreenController>)>
            {
                (ClickThrough, c =>
                {
                    if (c.TryHandleEscapeLayer())
                        return;
                    if (c.State.Frozen)
                        c.Close();
                    else
                        c.StopDrawing();
                }),
                (Hide, c => c.ToggleHide()),
                (ToggleKeys, c => c.ToggleKeys()),
                (Undo, c => c.Undo()),
                (ClearAll, c => c.ClearAll()),
                (Close, c => c.Close()),
                (DeleteSelection, c => c.DeleteSelection()),
                (SelectAll, c => c.SelectAll()),
                (new SimpleKeyGesture(Key.Back), c => c.DeleteSelection()),
            };

            if (OperatingSystem.IsMacOS())
                bindings.Add((new SimpleKeyGesture(Key.Back, KeyModifiers.Control), c => c.ClearAll()));

            foreach (var tool in DrawPalette.Tools)
                bindings.Add((Tool(tool), tool == ToolType.Pointer
                    ? c => c.BeginTemporarySelection() : c => c.PickTool(tool)));

            for (var i = 0; i < DrawPalette.Sizes.Count; i++)
            {
                var index = i;
                bindings.Add((Size(index), c => c.SelectSize(index)));
            }

            for (var i = 0; i < DrawPalette.Colors.Count; i++)
            {
                var index = i;
                bindings.Add((Color(index), c => c.SelectColor(index)));
            }

            return bindings;
        }
    }
}
