using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Prisc.Config;
using Prisc.Drawing;
using Prisc.Localization;
using Prisc.UI.Controls;

namespace Prisc.UI;

public partial class EditorWindow
{
    private sealed record RegionFormChoice(bool Polygon)
    {
        public override string ToString() => EditorText.T(Polygon ? "Extra_RegionFormPolygon" : "Extra_RegionFormRectangle");
    }

    private Action _refreshRegionFormField;

    private void InitRegionFormField()
    {
        var row = BuildRegionFormField(drawingCanvas, _settings.Editor, TrySaveSettings, out _refreshRegionFormField);
        PropertiesBar.Children.Insert(PropertiesBar.Children.IndexOf(canvasBackgroundItem) + 1, row);
    }

    private void RefreshRegionFormField() => _refreshRegionFormField?.Invoke();

    internal static StackPanel BuildRegionFormField(DrawingCanvas canvas, SettingsEditor editor,
        Action save, out Action refresh)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var label = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        var picker = new ThemedDropDown { MinWidth = 112, Margin = new Thickness(4, 0, 0, 0) };
        row.Children.Add(label);
        row.Children.Add(picker);
        bool syncing = false;
        void SyncVisibility() => row.IsVisible = canvas.Tool is ToolType.Pixelate or ToolType.ImageRegion;
        void Sync()
        {
            syncing = true;
            try
            {
                SyncVisibility();
                label.Text = EditorText.T("Extra_RegionForm");
                ToolTip.SetTip(picker, EditorText.T("Extra_RegionFormTip"));
                var choices = new[] { new RegionFormChoice(false), new RegionFormChoice(true) };
                picker.ItemsSource = choices;
                picker.SelectedItem = choices[editor.UsePolygonRegions ? 1 : 0];
            }
            finally { syncing = false; }
        }
        picker.PropertyChanged += (_, e) =>
        {
            if (syncing || e.Property != ThemedDropDown.SelectedItemProperty ||
                picker.SelectedItem is not RegionFormChoice choice || editor.UsePolygonRegions == choice.Polygon)
                return;
            editor.UsePolygonRegions = choice.Polygon;
            canvas.UsePolygonRegions = choice.Polygon;
            save();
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
