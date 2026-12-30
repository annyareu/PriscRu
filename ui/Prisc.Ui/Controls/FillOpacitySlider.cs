using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.VisualTree;

namespace Prisc.UI.Controls;

/// <summary>Compact direct-alpha slider for the image editor's filled rectangle. The existing
/// numeric editor stays beside it; both bind to the same canvas FillOpacityPercent.
/// The standard Slider theme/keyboard behavior remain in place.</summary>
internal sealed class FillOpacitySlider : Slider
{
    private WheelNotchAccumulator _notches;
    protected override Type StyleKeyOverride => typeof(Slider);

    public FillOpacitySlider()
    {
        Width = 109;
        Height = 24;
        Margin = new Thickness(4, 0, 0, 0);
        VerticalAlignment = VerticalAlignment.Center;
        Orientation = Orientation.Horizontal;
        Minimum = 0;
        Maximum = 100;
        TickFrequency = 1;
        IsSnapToTickEnabled = true;
        SmallChange = 1;
        LargeChange = 10;
        Focusable = true;
        IsTabStop = true;
        AddHandler(PointerWheelChangedEvent, OnWheel, RoutingStrategies.Tunnel);
        LostFocus += (_, _) => _notches = default;
    }

    private void OnWheel(object sender, PointerWheelEventArgs e)
    {
        // A wheel passing over the toolbar must not silently change a selected object; click or
        // tab to this slider first. Vertical whole notches match the existing numeric controls.
        if (e.KeyModifiers != KeyModifiers.None)
            return;
        e.Handled = true;
        if (!IsKeyboardFocusWithin)
        {
            _notches = default;
            return;
        }
        var notches = _notches.Accumulate(e.Delta.Y);
        if (notches != 0)
            SetCurrentValue(ValueProperty, Math.Clamp(Math.Round(Value) + notches, Minimum, Maximum));
    }

    /// <summary>Only these focused control navigation keys bypass the editor's bare nudge/layer
    /// shortcuts. Document Ctrl+Z/Y and all canvas-focus keys retain their original routes.</summary>
    internal static bool OwnsNavigationKey(KeyEventArgs e, IInputElement focused) =>
        e.KeyModifiers == KeyModifiers.None && e.Key is (Key.Left or Key.Right or Key.Up or Key.Down
            or Key.Home or Key.End or Key.PageUp or Key.PageDown)
        && (IsOnSlider(e.Source) || IsOnSlider(focused));

    private static bool IsOnSlider(object source) => source is FillOpacitySlider ||
        (source is Visual visual && visual.GetVisualAncestors().OfType<FillOpacitySlider>().Any());
}
