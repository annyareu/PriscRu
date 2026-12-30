using System;
using System.ComponentModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Prisc.Config;
using Prisc.Localization;

namespace Prisc.UI.Controls
{
    // One edit field is shared by the two hosts. Persist on a completed focus edit or a spin;
    // no custom global/keyboard handler and no change to other drawing-tool defaults.
    internal sealed class KeyboardStrokeStepField : StackPanel
    {
        internal readonly ThemedSpinner StepSpinner;
        public KeyboardStrokeStepField(SettingsEditor settings, Action save = null)
        {
            Orientation = Orientation.Horizontal; Spacing = 3;
            Classes.Add("shortNumericField");
            var label = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
            StepSpinner = new ThemedSpinner { Min = 1, Max = int.MaxValue, SpinAmount = 1,
                SnapToWholeNumber = true, Value = settings.KeyboardStrokeStep,
                Width = 62, VerticalAlignment = VerticalAlignment.Center };
            StepSpinner.Classes.Add("shortNumeric");
            Children.Add(label); Children.Add(StepSpinner);
            void Label()
            {
                label.Text = Loc.T("Draw_KeyboardStep");
                ToolTip.SetTip(this, Loc.T("Draw_KeyboardStepTip"));
                AutomationProperties.SetName(StepSpinner, label.Text);
            }
            void Language(object sender,EventArgs e) => Label();
            void Sync(object sender,PropertyChangedEventArgs e)
            {
                if (e.PropertyName == nameof(settings.KeyboardStrokeStep)) StepSpinner.Value = settings.KeyboardStrokeStep;
            }
            Label();
            AttachedToVisualTree += (_,_) => { Label(); StepSpinner.Value = settings.KeyboardStrokeStep;
                settings.PropertyChanged += Sync; Loc.CultureChanged += Language; };
            DetachedFromVisualTree += (_,_) => { settings.PropertyChanged -= Sync; Loc.CultureChanged -= Language; };
            StepSpinner.PropertyChanged += (_, e) => {
                if (e.Property != ThemedSpinner.ValueProperty || !double.IsFinite(StepSpinner.Value)) return;
                int value = (int)Math.Clamp(Math.Round(StepSpinner.Value), 1, int.MaxValue);
                if (settings.KeyboardStrokeStep == value) return;
                settings.KeyboardStrokeStep = value;
                save?.Invoke();
            };
        }

        public static bool Applies(ToolType tool) =>
            tool is ToolType.Brush or ToolType.Highlighter or ToolType.Eraser or ToolType.Line or ToolType.Arrow
            or ToolType.Rectangle or ToolType.FilledRectangle or ToolType.Ellipse or ToolType.Measure;
    }
}
