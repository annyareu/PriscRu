using System;
using System.ComponentModel;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Prisc.Config;
using Prisc.Localization;

namespace Prisc.UI.Controls
{
    /// <summary>The regular image editor's eraser parameters. The overlay's menu and its mode
    /// settings remain independent; these two fields share only the existing width and shape.</summary>
    internal sealed class ImageEditorEraserFields
    {
        internal readonly StackPanel WidthGroup = new();
        internal readonly StackPanel ShapeGroup = new();
        internal readonly ThemedSpinner WidthSpinner;
        internal readonly ThemedDropDown ShapePicker;
        internal StackPanel[] Groups { get; }

        public ImageEditorEraserFields(SettingsEditor settings, Action save)
        {
            Groups = new[] { WidthGroup, ShapeGroup };
            var widthLabel = new TextBlock
            {
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.NoWrap,
                LineHeight = 14
            };
            var shapeLabel = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
            WidthSpinner = new ThemedSpinner { Min = 1, Max = 512, SpinAmount = 1, Suffix = "px",
                SnapToWholeNumber = true };
            WidthGroup.Classes.Add("shortNumericField");
            WidthSpinner.Classes.Add("unitNumeric");
            ShapePicker = new ThemedDropDown();
            WidthGroup.Children.Add(widthLabel); WidthGroup.Children.Add(WidthSpinner);
            ShapeGroup.Children.Add(shapeLabel); ShapeGroup.Children.Add(ShapePicker);

            bool syncing = false;
            string[] choices = Array.Empty<string>();
            void Sync()
            {
                syncing = true;
                try
                {
                    WidthSpinner.Value = settings.EraserWidth;
                    ShapePicker.SelectedItem = choices[settings.EraserSquare ? 1 : 0];
                }
                finally { syncing = false; }
            }
            void Localize()
            {
                widthLabel.Text = Loc.T("Editor_Eraser_WidthBar");
                shapeLabel.Text = Loc.T("Eraser_Shape");
                AutomationProperties.SetName(WidthSpinner, Loc.T("Eraser_Width"));
                AutomationProperties.SetName(ShapePicker, shapeLabel.Text);
                syncing = true;
                try
                {
                    choices = new[] { Loc.T("Eraser_Round"), Loc.T("Eraser_Square") };
                    ShapePicker.ItemsSource = choices;
                    ShapePicker.SelectedItem = choices[settings.EraserSquare ? 1 : 0];
                }
                finally { syncing = false; }
            }
            Localize(); Sync();

            void SettingChanged(object sender, PropertyChangedEventArgs e)
            {
                if (syncing) return;
                if (e.PropertyName is null or nameof(SettingsEditor.EraserWidth) or nameof(SettingsEditor.EraserSquare))
                    Sync();
            }
            void LanguageChanged(object sender, EventArgs e) => Localize();
            WidthGroup.AttachedToVisualTree += (_, _) =>
            {
                Localize(); Sync();
                settings.PropertyChanged += SettingChanged;
                Loc.CultureChanged += LanguageChanged;
            };
            WidthGroup.DetachedFromVisualTree += (_, _) =>
            {
                settings.PropertyChanged -= SettingChanged;
                Loc.CultureChanged -= LanguageChanged;
            };

            WidthSpinner.PropertyChanged += (_, e) =>
            {
                if (syncing || e.Property != ThemedSpinner.ValueProperty) return;
                var value = double.IsFinite(WidthSpinner.Value) ?
                    Math.Clamp(Math.Round(WidthSpinner.Value), 1, 512) : settings.EraserWidth;
                bool changed = value != settings.EraserWidth;
                syncing = true;
                try
                {
                    if (changed) settings.EraserWidth = value;
                    WidthSpinner.Value = settings.EraserWidth;
                }
                finally { syncing = false; }
                if (changed) save?.Invoke();
            };
            ShapePicker.PropertyChanged += (_, e) =>
            {
                if (syncing || e.Property != ThemedDropDown.SelectedItemProperty) return;
                int index = Array.IndexOf(choices, ShapePicker.SelectedItem as string);
                if (index < 0 || settings.EraserSquare == (index == 1)) return;
                settings.EraserSquare = index == 1;
                save?.Invoke();
            };
        }
    }
}
