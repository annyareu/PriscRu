using Prisc.Localization;
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Prisc.Config;
using Prisc.Drawing;
using Prisc.Drawing.Graphics;
using Prisc.UI.Converters;
using Prisc.UI.Helpers;

namespace Prisc.UI.Controls
{
    /// <summary>A style value a field edits, named apart from where it is stored: the canvas
    /// (whose properties proxy the current tool's settings or the selected graphic) calls the fill
    /// <c>ObjectFill</c>, a <see cref="SavedToolSettings"/> calls it <c>FillColor</c>.</summary>
    public enum StyleValue
    {
        Color,
        Fill,
        AutoFill,
        Stroke,
        FontFamily,
        FontSize,
        FontStyle,
        FontWeight,
        FontStretch,
        Scale,
        Angle,
        BlurRadius,
        BlurFeather,
        CornerRadius,
        DashStyle,
        ArrowHead,
        Shadow,
        BrushStyle,
        ObscureMode,
        FrameWidth, FrameColor, FrameGlow,
        ImageOpacity,
        FillOpacity,
        ArrowHeadSize,
        EllipseShape,
    }

    /// <summary>One field of a style: the skill that brings it on, its label, the values it edits
    /// (and a reset puts back together), and for the editor bar the value its reset dot returns
    /// to, when it has one.</summary>
    public sealed record ToolStyleField(Skill Skill, string Label, StyleValue[] Values, object BarDefault = null);

    /// <summary>
    /// The style fields of a drawing tool or graphic — which control each skill gets, its label,
    /// and what it is bound to — built once for both places that edit a style: the image editor's
    /// property bar (each field a horizontal item of the wrapping bar) and the settings window's
    /// tool defaults (each field a row of a form). The hosts only lay the fields out.
    /// </summary>
    /// <remarks>
    /// Sizes and chrome are left to the host's styles, keyed on the classes the controls carry
    /// (<c>swatchOuter</c>/<c>colorSwatch</c>/<c>colorFill</c>, <c>fieldButton</c>,
    /// <c>shortNumeric</c>/<c>unitNumeric</c>): the editor sizes them per chrome (Modern/Compact), which a local value
    /// set here would outrank.
    /// </remarks>
    public sealed class ToolStyleFields
    {
        /// <summary>Every field, in property-bar order.</summary>
        public static readonly IReadOnlyList<ToolStyleField> All = new ToolStyleField[]
        {
            new(Skill.EllipseShape, "Ellipse form", new[] { StyleValue.EllipseShape }),
            new(Skill.Stroke, "Stroke", new[] { StyleValue.Stroke }),
            new(Skill.Color, "Color", new[] { StyleValue.Color }),
            new(Skill.Fill, "Background", new[] { StyleValue.Fill, StyleValue.AutoFill }),
            new(Skill.Font, "Font", new[] { StyleValue.FontFamily, StyleValue.FontSize, StyleValue.FontStyle, StyleValue.FontWeight, StyleValue.FontStretch }),
            new(Skill.FontFamily, "Font", new[] { StyleValue.FontFamily }),
            new(Skill.Scale, "Scale", new[] { StyleValue.Scale }, BarDefault: 1d),
            new(Skill.Angle, "Angle", new[] { StyleValue.Angle }, BarDefault: 0d),
            new(Skill.FillOpacity, "Opacity", new[] { StyleValue.FillOpacity }, BarDefault: 100d),
            new(Skill.BlurRadius, "Blur", new[] { StyleValue.BlurRadius }),
            new(Skill.BlurFeather, "Edge softness", new[] { StyleValue.BlurFeather }, BarDefault: SavedToolSettings.DefaultBlurFeatherPercent),
            new(Skill.Radius, "Radius", new[] { StyleValue.CornerRadius }),
            new(Skill.ImageOpacity, "Opacity", new[] { StyleValue.ImageOpacity }, BarDefault: 100d),
            new(Skill.ImageFrame, "Frame", new[] { StyleValue.FrameWidth, StyleValue.FrameColor, StyleValue.FrameGlow }),
            new(Skill.DashStyle, "Dash", new[] { StyleValue.DashStyle }),
            new(Skill.Shadow, "Shadow", new[] { StyleValue.Shadow }),
            new(Skill.ArrowHead, "Arrow type", new[] { StyleValue.ArrowHead }),
            new(Skill.ArrowHeadSize, "Arrowhead", new[] { StyleValue.ArrowHeadSize }, BarDefault: ArrowHeadSizing.DefaultPercent),
            new(Skill.BrushStyle, "Brush type", new[] { StyleValue.BrushStyle }),
            new(Skill.ObscureMode, "Mode", new[] { StyleValue.ObscureMode }),
        };

        /// <summary>Where the values live on a <see cref="DrawingCanvas"/>.</summary>
        public static readonly IReadOnlyDictionary<StyleValue, string> CanvasPaths = new Dictionary<StyleValue, string>
        {
            [StyleValue.Color] = nameof(DrawingCanvas.ObjectColor),
            [StyleValue.Fill] = nameof(DrawingCanvas.ObjectFill),
            [StyleValue.AutoFill] = nameof(DrawingCanvas.ObjectFillAuto),
            [StyleValue.Stroke] = nameof(DrawingCanvas.LineWidth),
            [StyleValue.FontFamily] = nameof(DrawingCanvas.TextFontFamilyName),
            [StyleValue.FontSize] = nameof(DrawingCanvas.TextFontSize),
            [StyleValue.FontStyle] = nameof(DrawingCanvas.TextFontStyle),
            [StyleValue.FontWeight] = nameof(DrawingCanvas.TextFontWeight),
            [StyleValue.FontStretch] = nameof(DrawingCanvas.TextFontStretch),
            [StyleValue.Scale] = nameof(DrawingCanvas.ObjectScale),
            [StyleValue.EllipseShape] = nameof(DrawingCanvas.ObjectEllipseForm),
            [StyleValue.Angle] = nameof(DrawingCanvas.ObjectAngle),
            [StyleValue.FrameWidth] = nameof(DrawingCanvas.ObjectFrameWidth),
            [StyleValue.FrameGlow] = nameof(DrawingCanvas.ObjectFrameGlow),
            [StyleValue.FrameColor] = nameof(DrawingCanvas.ObjectFrameColor),
            [StyleValue.ImageOpacity] = nameof(DrawingCanvas.ObjectImageOpacity),
            [StyleValue.FillOpacity] = nameof(DrawingCanvas.ObjectFillOpacity),
            [StyleValue.BlurRadius] = nameof(DrawingCanvas.BlurRadius),
            [StyleValue.BlurFeather] = nameof(DrawingCanvas.BlurFeatherPercent),
            [StyleValue.CornerRadius] = nameof(DrawingCanvas.CornerRadius),
            [StyleValue.DashStyle] = nameof(DrawingCanvas.DashStyle),
            [StyleValue.ArrowHead] = nameof(DrawingCanvas.ObjectArrowHeadStyle),
            [StyleValue.ArrowHeadSize] = nameof(DrawingCanvas.ObjectArrowHeadSizePercent),
            [StyleValue.Shadow] = nameof(DrawingCanvas.ShapeShadowRadius),
            [StyleValue.ObscureMode] = nameof(DrawingCanvas.ObscureMode),
        };

        /// <summary>Where the values live on a <see cref="SavedToolSettings"/> (angle and image
        /// opacity are per-object only, never creation defaults).</summary>
        public static readonly IReadOnlyDictionary<StyleValue, string> SettingsPaths = new Dictionary<StyleValue, string>
        {
            [StyleValue.EllipseShape] = nameof(SavedToolSettings.EllipseShape),
            [StyleValue.Color] = nameof(SavedToolSettings.ObjectColor),
            [StyleValue.Fill] = nameof(SavedToolSettings.FillColor),
            [StyleValue.AutoFill] = nameof(SavedToolSettings.AutoFill),
            [StyleValue.Stroke] = nameof(SavedToolSettings.LineWidth),
            [StyleValue.FontFamily] = nameof(SavedToolSettings.FontFamily),
            [StyleValue.FontSize] = nameof(SavedToolSettings.FontSize),
            [StyleValue.FontStyle] = nameof(SavedToolSettings.FontStyle),
            [StyleValue.FontWeight] = nameof(SavedToolSettings.FontWeight),
            [StyleValue.FontStretch] = nameof(SavedToolSettings.FontStretch),
            [StyleValue.Scale] = nameof(SavedToolSettings.Scale),
            [StyleValue.FillOpacity] = nameof(SavedToolSettings.FillOpacityPercent),
            [StyleValue.BlurRadius] = nameof(SavedToolSettings.BlurRadius),
            [StyleValue.BlurFeather] = nameof(SavedToolSettings.BlurFeatherPercent),
            [StyleValue.CornerRadius] = nameof(SavedToolSettings.CornerRadius),
            [StyleValue.DashStyle] = nameof(SavedToolSettings.DashStyle),
            [StyleValue.ArrowHead] = nameof(SavedToolSettings.ArrowHeadStyle),
            [StyleValue.ArrowHeadSize] = nameof(SavedToolSettings.ArrowHeadSizePercent),
            [StyleValue.Shadow] = nameof(SavedToolSettings.ShadowRadius),
            [StyleValue.ObscureMode] = nameof(SavedToolSettings.ObscureMode),
        };

        private readonly SettingsEditor _brushSettings;
        private readonly object _source;
        private readonly IReadOnlyDictionary<StyleValue, string> _paths;
        private readonly Func<Skill, BindingBase> _hasSkill;
        private readonly Action<Control, Color, Action<Color>> _openColorPicker;

        /// <param name="source">The object the fields bind to.</param>
        /// <param name="paths">Where each value lives on <paramref name="source"/>.</param>
        /// <param name="hasSkill">A binding to whether a skill is on, for what shows within a
        /// field (the fill's Auto box) and, in the bar, for the field as a whole.</param>
        /// <param name="openColorPicker">Opens the host's mini color picker at a swatch, seeded
        /// with the current color, writing every change through the callback.</param>
        public ToolStyleFields(object source, SettingsEditor brushSettings, IReadOnlyDictionary<StyleValue, string> paths,
            Func<Skill, BindingBase> hasSkill, Action<Control, Color, Action<Color>> openColorPicker)
        {
            _source = source;
            _brushSettings = brushSettings;
            _paths = paths;
            _hasSkill = hasSkill;
            _openColorPicker = openColorPicker;
        }

        // The brush type predates this field and is shared with the brush flyout and draw-on-screen.
        // Never create a second per-tool preference or bind it to a finished stroke.
        private object Source(StyleValue value) => value == StyleValue.BrushStyle ? _brushSettings : _source;
        private string Path(StyleValue value) => value == StyleValue.BrushStyle ? nameof(SettingsEditor.BrushStyle) : _paths[value];

        public object Get(StyleValue value) => Source(value).GetType().GetProperty(Path(value))!.GetValue(Source(value));

        public void Set(StyleValue value, object v) => Source(value).GetType().GetProperty(Path(value))!.SetValue(Source(value), v);

        private Binding Bind(StyleValue value, BindingMode mode = BindingMode.TwoWay, IValueConverter converter = null)
            => new(Path(value)) { Source = Source(value), Mode = mode, Converter = converter };

        /// <summary>A field as an item of the editor's property bar: label, control and (for the
        /// fields that have one) reset dot side by side, shown while its skill is.</summary>
        public StackPanel BuildBarItem(ToolStyleField field)
        {
            var item = new StackPanel();
            if (field.Skill == Skill.BlurFeather)
                item.Bind(Visual.IsVisibleProperty, new MultiBinding
                {
                    Converter = new FuncMultiValueConverter<object, bool>(values => values.All(v => v is true)),
                    Bindings = { _hasSkill(field.Skill), BlurModeVisibility() },
                });
            else
                item.Bind(Visual.IsVisibleProperty, _hasSkill(field.Skill));
            var control = BuildEditor(field);
            // Only the top property bar gets dense numeric controls; the settings form keeps
            // the normal field layout. Units still need room beside three-digit values.
            if (control is ThemedSpinner numeric)
            {
                item.Classes.Add("shortNumericField");
                if (field.Skill == Skill.Stroke)
                {
                    numeric.Suffix = "";
                    ToolTip.SetTip(numeric, Loc.T("Stroke_ImagePixelsTip"));
                    Avalonia.Automation.AutomationProperties.SetName(numeric, Loc.T("Stroke_ImagePixelsTip"));
                }
                if (field.Skill is Skill.FillOpacity or Skill.ImageOpacity)
                {
                    numeric.Suffix = "";
                    numeric.Classes.Add("editorOpacity");
                }
                numeric.Classes.Add((String.IsNullOrEmpty(numeric.Suffix) || field.Skill == Skill.BlurFeather) ? "shortNumeric" : "unitNumeric");
            }
            if (field.Skill == Skill.ImageOpacity)
            {
                // In the selected-image bar, the label belongs above its own slider,
                // with the editable number at the right like the user's reference.
                // Keep the existing reset action and per-object binding; the filled
                // rectangle's separate opacity group is intentionally unaffected.
                // A nested panel is already laid out; InitStyleFields must not restack it.
                var caption = new TextBlock { Text = Loc.Translate(field.Label),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center };
                var slider = new FillOpacitySlider(useNeutralTrack: true) { Width = 120, Margin = new Thickness(0) };
                Avalonia.Automation.AutomationProperties.SetName(slider, Loc.Translate(field.Label));
                slider.Bind(Slider.ValueProperty, Bind(StyleValue.ImageOpacity));
                item.Orientation = Orientation.Horizontal;
                item.Height = 60;
                item.VerticalAlignment = VerticalAlignment.Center;
                var track = new StackPanel { Orientation = Orientation.Vertical,
                    Height = 60, Spacing = 0, VerticalAlignment = VerticalAlignment.Center };
                track.Children.Add(new Border { Height = 28, Child = caption });
                track.Children.Add(new Border { Height = 32, Child = slider });
                item.Children.Add(track);
                control.VerticalAlignment = VerticalAlignment.Center;
            }
            else if (control is CheckBox check)
                check.Content = Loc.Translate(field.Label); // the whole caption toggles the setting
            else if (field.Skill == Skill.Stroke)
                // Only this long upper-bar label gets the deliberate two-line caption. Keep the
                // normal font/number control; units move to its tooltip. Leave the settings
                // form and other labels alone.
                item.Children.Add(new TextBlock { Text = EditorText.T("Extra_BarStrokeLabel"),
                    VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center,
                    TextWrapping = TextWrapping.NoWrap, LineHeight = 14 });
            else if (field.Skill == Skill.ImageFrame) { } // the button carries its own caption
            else if (field.Skill == Skill.BrushStyle)
                // The selected option already reads "Solid brush"/"Artistic brush".
                Avalonia.Automation.AutomationProperties.SetName(control, Loc.Translate(field.Label));
            else
                item.Children.Add(new TextBlock {
                    Text = field.Skill == Skill.ArrowHead ? EditorText.T("Extra_BarArrowType") : Loc.Translate(field.Label),
                    VerticalAlignment = VerticalAlignment.Center });
            if (field.Skill == Skill.Shadow) item.Classes.Add("editorShadowField");
            if (field.Skill == Skill.FillOpacity)
            {
                // Only the filled rectangle's upper-bar row gains this compact scrubber.
                // The numeric editor alongside it keeps both controls linked to the single alpha.
                var slider = new FillOpacitySlider();
                Avalonia.Automation.AutomationProperties.SetName(slider, Loc.Translate(field.Label));
                slider.Bind(Slider.ValueProperty, Bind(StyleValue.FillOpacity));
                item.Children.Add(slider);
            }
            item.Children.Add(control);

            if (field.BarDefault != null)
            {
                var dot = new ResetDefaultButton { DefaultValue = field.BarDefault, Margin = new Thickness(4, 0, 0, 0) };
                dot.Bind(ResetDefaultButton.CurrentValueProperty, Bind(field.Values[0]));
                item.Children.Add(dot);
            }

            return item;
        }

        // The same condition is used by the tool-defaults form; no Mosaic/Solid softness
        // controls appear and the last Blur value remains stored when switching mode.
        internal Binding BlurModeVisibility() => Bind(StyleValue.ObscureMode, BindingMode.OneWay,
            new FuncValueConverter<ObscureMode, bool>(mode => mode == ObscureMode.Blur));

        /// <summary>The control that edits <paramref name="field"/>, without a label.</summary>
        public Control BuildEditor(ToolStyleField field)
        {
            switch (field.Skill)
            {
                case Skill.Stroke:
                    return Spinner(StyleValue.Stroke, min: 0, max: null, step: 1, suffix: "px");
                case Skill.Color:
                    return Swatch(StyleValue.Color);
                case Skill.Fill:
                    return FillEditor();
                case Skill.Font:
                    return FontButton(familyOnly: false);
                case Skill.FontFamily:
                    return FontButton(familyOnly: true);
                case Skill.Scale:
                    return Spinner(StyleValue.Scale, GraphicStickyNote.MinScale, GraphicStickyNote.MaxScale, 0.1, "×", snap: false);
                case Skill.Angle:
                {
                    var spinner = Spinner(StyleValue.Angle, min: -180, max: 180, step: 10, suffix: "");
                    ToolTip.SetTip(spinner,Loc.T("ImgAngleTip"));
                    return spinner;
                }
                case Skill.ImageFrame:
                {
                    var panel = new StackPanel { Spacing = 6 };
                    foreach (var (key, value) in new[] { ("ImgFrameBorder", StyleValue.FrameWidth), ("ImgFrameGlow", StyleValue.FrameGlow) })
                    {
                        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                        row.Children.Add(new TextBlock { Text=Loc.T(key), VerticalAlignment=VerticalAlignment.Center, Width=86 });
                        var n = Spinner(value,0,128,1,""); n.Width=64;
                        Avalonia.Automation.AutomationProperties.SetName(n, Loc.T(key));
                        row.Children.Add(n);
                        if (value==StyleValue.FrameWidth) row.Children.Add(Swatch(StyleValue.FrameColor));
                        panel.Children.Add(row);
                    }
                    return new Button { Content=Loc.T("ImgFrameMenu"), Flyout=new Flyout { Content=panel } };
                }
                case Skill.ImageOpacity:
                {
                    var spinner = Spinner(StyleValue.ImageOpacity, min: 0, max: 100, step: 1, suffix: "%");
                    Avalonia.Automation.AutomationProperties.SetName(spinner, Loc.Translate(field.Label));
                    return spinner;
                }
                case Skill.FillOpacity:
                {
                    var spinner = Spinner(StyleValue.FillOpacity, min: 0, max: 100, step: 1, suffix: "%");
                    Avalonia.Automation.AutomationProperties.SetName(spinner, Loc.Translate(field.Label));
                    return spinner;
                }
                case Skill.BlurRadius:
                    return Spinner(StyleValue.BlurRadius, min: 1, max: null, step: 1, suffix: "px");
                case Skill.BlurFeather:
                {
                    var spinner = Spinner(StyleValue.BlurFeather, min: 0, max: SavedToolSettings.MaxBlurFeatherPercent, step: 1, suffix: "%");
                    Avalonia.Automation.AutomationProperties.SetName(spinner, Loc.Translate(field.Label));
                    ToolTip.SetTip(spinner, Loc.T("BlurFeather_Tooltip"));
                    return spinner;
                }
                case Skill.Radius:
                {
                    // Radius is still pixels. A new edit is limited to 0..360; do not silently
                    // change an older source file merely because it contains a larger value.
                    var spinner = Spinner(StyleValue.CornerRadius, min: 0, max: 360, step: 1, suffix: "");
                    spinner.PreserveLegacyValue = true;
                    ToolTip.SetTip(spinner,Loc.T("ImgRadiusTip"));
                    return spinner;
                }
                case Skill.EllipseShape:
                    return DropDown(StyleValue.EllipseShape, Enum.GetValues<EllipseForm>(), Loc.T("EllipseForm_Tip"));
                case Skill.DashStyle:
                    return DropDown(StyleValue.DashStyle, DrawingCanvas.DashStyleValues, tip: null);
                case Skill.ArrowHead:
                    return DropDown(StyleValue.ArrowHead, new[] { ArrowHeadStyle.Tapered, ArrowHeadStyle.Open, ArrowHeadStyle.DoubleEnded, ArrowHeadStyle.StraightFilled }, tip: null);
                case Skill.ArrowHeadSize:
                {
                    var spinner = Spinner(StyleValue.ArrowHeadSize, ArrowHeadSizing.MinPercent, ArrowHeadSizing.MaxPercent, 1, "%");
                    Avalonia.Automation.AutomationProperties.SetName(spinner, Loc.Translate(field.Label));
                    ToolTip.SetTip(spinner, Loc.T("ArrowHeadSize_Tooltip"));
                    return spinner;
                }
                case Skill.Shadow:
                {
                    var spinner = Spinner(StyleValue.Shadow, 0, AnnotationShadow.MaxRadius, 1, "");
                    Avalonia.Automation.AutomationProperties.SetName(spinner, Loc.Translate(field.Label));
                    ToolTip.SetTip(spinner, Loc.T("Shadow_RadiusTip"));
                    return spinner;
                }
                case Skill.BrushStyle:
                    return DropDown(StyleValue.BrushStyle, new[] { BrushInkStyle.Solid, BrushInkStyle.Artistic }, tip: null);
                case Skill.ObscureMode:
                    return DropDown(StyleValue.ObscureMode, DrawingCanvas.ObscureModeValues, Loc.T("Ui_HowObscuredRegionsAreRendered_e6be7e14"));
                default:
                    throw new ArgumentOutOfRangeException(nameof(field), field.Skill, "No style field for this skill.");
            }
        }

        private ThemedSpinner Spinner(StyleValue value, double? min, double? max, double step, string suffix, bool snap = true)
        {
            var spinner = new ThemedSpinner
            {
                Min = min,
                Max = max,
                SpinAmount = step,
                SnapToWholeNumber = snap,
                Suffix = suffix,
            };
            spinner.Bind(ThemedSpinner.ValueProperty, Bind(value));
            return spinner;
        }

        private ThemedDropDown DropDown(StyleValue value, System.Collections.IEnumerable items, string tip)
        {
            var dropDown = new ThemedDropDown { ItemsSource = items };
            dropDown.Bind(ThemedDropDown.SelectedItemProperty, Bind(value));
            if (tip != null)
                ToolTip.SetTip(dropDown, tip);
            return dropDown;
        }

        /// <summary>
        /// A color swatch: the color over a checkerboard (so alpha shows) inside a white then a
        /// black hairline, legible on any background. A plain Border rather than a Button (a
        /// button theme would fight the checker and the fill), so keyboard activation is wired by
        /// hand — Enter only: the editor swallows Space window-wide as the pan modifier.
        /// </summary>
        private Border Swatch(StyleValue value)
        {
            var swatch = new Border
            {
                Background = Util.CheckerBrushes.Light,
                BorderBrush = Brushes.White,
                BorderThickness = new Thickness(1),
                Cursor = new Cursor(StandardCursorType.Hand),
                Focusable = true,
                Child = new Border(),
            };
            swatch.Classes.Add("colorSwatch");
            swatch.Child.Classes.Add("colorFill");
            ((Border)swatch.Child).Bind(Border.BackgroundProperty, Bind(value, BindingMode.OneWay, new ColorToBrushConverter()));

            void Open() => _openColorPicker(swatch, (Color)Get(value), c => Set(value, c));
            swatch.PointerPressed += (_, e) =>
            {
                e.Handled = true;
                Open();
            };
            swatch.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter)
                    return;
                e.Handled = true;
                Open();
            };

            var outer = new Border
            {
                Margin = new Thickness(4, 0, 0, 0),
                BorderBrush = Brushes.Black,
                BorderThickness = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Center,
                Child = swatch,
            };
            outer.Classes.Add("swatchOuter");
            return outer;
        }

        private Control FillEditor()
        {
            var swatch = Swatch(StyleValue.Fill);
            var auto = new CaptionedCheckBox { Caption = Loc.T("Ui_Auto_02862497"), Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(auto, Loc.T("Ui_NewTextPicksItsOwnPastelNoteCardFill_d3433fc5"));
            auto.Bind(CaptionedCheckBox.IsCheckedProperty, Bind(StyleValue.AutoFill));
            auto.Bind(Visual.IsVisibleProperty, _hasSkill(Skill.AutoFill));

            // auto-fill picks the fill itself, so there is no swatch to pick (only for the tool: a
            // selected text's fill stays editable, and the box is hidden then)
            swatch.Bind(Visual.IsVisibleProperty, new MultiBinding
            {
                Converter = new FuncMultiValueConverter<object, bool>(v =>
                {
                    var values = v.ToArray();
                    return values[0] is not true || values[1] is not true;
                }),
                Bindings = { _hasSkill(Skill.AutoFill), Bind(StyleValue.AutoFill, BindingMode.OneWay) },
            });

            return new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { swatch, auto },
            };
        }

        /// <summary>The font button, its face shown in the font itself. The full font (text) picks
        /// face, size and style; family-only (sticky notes, which size their own text) the face.</summary>
        private Button FontButton(bool familyOnly)
        {
            var button = new Button();
            button.Classes.Add("fieldButton");
            button.Bind(ContentControl.ContentProperty, Bind(StyleValue.FontFamily, BindingMode.OneWay));
            button.Bind(TemplatedControl.FontFamilyProperty, Bind(StyleValue.FontFamily, BindingMode.OneWay, new StringToFontFamilyConverter()));

            if (familyOnly)
            {
                button.Click += async (_, _) =>
                {
                    var family = await NiceDialog.ShowFontFamilyDialogAsync(button, (string)Get(StyleValue.FontFamily));
                    if (family != null)
                        Set(StyleValue.FontFamily, family);
                };
                return button;
            }

            button.Bind(TemplatedControl.FontStretchProperty, Bind(StyleValue.FontStretch, BindingMode.OneWay));
            button.Bind(TemplatedControl.FontStyleProperty, Bind(StyleValue.FontStyle, BindingMode.OneWay));
            button.Click += async (_, _) =>
            {
                var result = await NiceDialog.ShowFontDialogAsync(button,
                    (string)Get(StyleValue.FontFamily),
                    (double)Get(StyleValue.FontSize),
                    (FontStyle)Get(StyleValue.FontStyle),
                    (FontWeight)Get(StyleValue.FontWeight));

                if (result != null)
                {
                    Set(StyleValue.FontFamily, result.TextFontFamilyName);
                    Set(StyleValue.FontSize, result.TextFontSize);
                    Set(StyleValue.FontStyle, result.TextFontStyle);
                    Set(StyleValue.FontWeight, result.TextFontWeight);
                }
            };
            return button;
        }
    }
}
