using System;
using Avalonia.Controls;
using Avalonia.Input;

namespace Prisc.UI.Controls.Presets
{
    // One release on the same row = one deletion. Repeats, a stale key-up after
    // a focus change and Delete inside the preset name editor cannot delete more.
    internal static class PresetDeleteGesture
    {
        public static void Bind(Control target, Action delete)
        {
            bool armed = false;
            target.LostFocus += (_, _) => armed = false;
            target.KeyDown += (_, e) =>
            {
                if (e.Handled || !target.IsFocused || e.Key != Key.Delete)
                    return;
                armed = e.KeyModifiers == KeyModifiers.None;
                if (armed) e.Handled = true;
            };
            target.KeyUp += (_, e) =>
            {
                if (e.Key != Key.Delete) return;
                bool invoke = armed && !e.Handled && target.IsFocused && e.KeyModifiers == KeyModifiers.None;
                armed = false;
                if (!invoke) return;
                e.Handled = true;
                delete();
            };
        }
    }
}
