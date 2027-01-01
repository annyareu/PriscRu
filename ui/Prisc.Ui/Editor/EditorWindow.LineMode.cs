using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Prisc.Config;
using Prisc.Drawing;
using Prisc.Localization;
using Prisc.UI.Controls;

namespace Prisc.UI;

public partial class EditorWindow
{
    private Action _refreshLineModeField;
    private sealed record LineModeChoice(bool Continuous)
    {
        public override string ToString() => EditorText.T(Continuous ? "Extra_LineModePolyline" : "Extra_LineModeSegment");
    }

    internal static StackPanel BuildLineModeField(DrawingCanvas canvas, SettingsEditor editor, Action save, out Action refresh)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Name = "LineModeField" };
        var label = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        var picker = new ThemedDropDown { MinWidth = 100, Name = "LineModePicker" };
        row.Children.Add(label);
        row.Children.Add(picker);
        bool syncing = false;
        void SyncVisibility() => row.IsVisible = canvas.Tool == ToolType.Line && !canvas.IsOverlayMode;
        void Sync()
        {
            syncing = true;
            try
            {
                SyncVisibility();
                label.Text = EditorText.T("Extra_LineMode");
                AutomationProperties.SetName(picker, label.Text);
                ToolTip.SetTip(picker, EditorText.T("Extra_LineModeTip"));
                var choices = new[] { new LineModeChoice(false), new LineModeChoice(true) };
                picker.ItemsSource = choices;
                picker.SelectedItem = choices[editor.UseContinuousLine ? 1 : 0];
            }
            finally { syncing = false; }
        }
        picker.PropertyChanged += (_, e) =>
        {
            if (syncing || e.Property != ThemedDropDown.SelectedItemProperty ||
                picker.SelectedItem is not LineModeChoice choice || editor.UseContinuousLine == choice.Continuous)
                return;
            editor.UseContinuousLine = choice.Continuous;
            canvas.UseContinuousLine = choice.Continuous;
            save?.Invoke();
            canvas.Focus();
        };
        canvas.PropertyChanged += (_, e) =>
        {
            if (e.Property == DrawingCanvas.ToolProperty) SyncVisibility();
        };
        refresh = Sync;
        Sync();
        return row;
    }
}
