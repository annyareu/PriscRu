using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace Prisc.UI.Controls
{
    /// <summary>
    /// A Button whose string Content declares an accelerator with a leading underscore (WPF
    /// menu convention, e.g. "Copy HE_X" or "_Cancel"). The marked letter renders with an
    /// always-visible underline, and pressing that key anywhere in the owning window clicks
    /// the button. The bare key is suppressed while a TextBox has focus (the letter is being
    /// typed); Alt+key works regardless. Set Content the same way from XAML or code-behind.
    /// An explicit <see cref="Accelerator"/> fixes the Latin shortcut independently of a translated
    /// caption. A non-Latin caption renders the Latin key separately, never a false underline.
    /// </summary>
    public class AcceleratedButton : Button
    {
        public static readonly StyledProperty<Key> AcceleratorProperty =
            AvaloniaProperty.Register<AcceleratedButton, Key>(nameof(Accelerator));

        /// <summary>The physical shortcut independent of the localized caption. When not set,
        /// a Latin mnemonic in string Content is used, as before.</summary>
        public Key Accelerator
        {
            get => GetValue(AcceleratorProperty);
            set => SetValue(AcceleratorProperty, value);
        }

        private Key? _key;
        private TopLevel _topLevel;

        // keep the plain Button style key so theme styles ("Button.copy", SolidButton) apply
        protected override Type StyleKeyOverride => typeof(Button);

        private FuncDataTemplate<string> _labelTemplate;

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);

            if (change.Property == ContentProperty || change.Property == AcceleratorProperty)
            {
                _key = Accelerator != Key.None ? Accelerator : ParseKey(Content as string);
                // Recreate the template as the explicit accelerator changes; a localized string
                // and its key need to be rendered from the same state regardless of XAML order.
                if (Content is string)
                {
                    var key = _key;
                    _labelTemplate = new FuncDataTemplate<string>((text, _) => BuildLabel(text, key));
                    ContentTemplate = _labelTemplate;
                }
                else if (ContentTemplate == _labelTemplate)
                {
                    ClearValue(ContentTemplateProperty);
                    _labelTemplate = null;
                }
            }
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            _topLevel = TopLevel.GetTopLevel(this);
            _topLevel?.AddHandler(KeyDownEvent, OnTopLevelKeyDown);
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            _topLevel?.RemoveHandler(KeyDownEvent, OnTopLevelKeyDown);
            _topLevel = null;
        }

        private void OnTopLevelKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Handled || _key == null || !MatchesAccelerator(e, _key.Value))
                return;

            if (!IsEffectivelyEnabled || !IsEffectivelyVisible)
                return;

            var typing = (_topLevel?.FocusManager?.GetFocusedElement() as Visual)?.FindAncestorOfType<TextBox>(true) != null;
            if (e.KeyModifiers != KeyModifiers.Alt && (e.KeyModifiers != KeyModifiers.None || typing))
                return;

            e.Handled = true;
            OnClick();
        }

        internal static bool MatchesAccelerator(KeyEventArgs e, Key key)
        {
            if (e.Key == key)
                return true;
            // Some layouts return the typed Cyrillic symbol rather than a Latin logical key.
            // Keep the historical logical key on Latin layouts, and use the physical position
            // only for a Cyrillic symbol so AZERTY etc are not remapped.
            var symbol = e.KeySymbol;
            return key >= Key.A && key <= Key.Z && !String.IsNullOrEmpty(symbol)
                && symbol[0] is >= '\u0400' and <= '\u052f'
                && e.PhysicalKey.ToString() == key.ToString();
        }

        private static Key? ParseKey(string text)
        {
            var idx = text?.IndexOf('_') ?? -1;
            if (idx < 0 || idx >= text.Length - 1)
                return null;

            var c = char.ToUpperInvariant(text[idx + 1]);
            if (c >= 'A' && c <= 'Z')
                return Key.A + (c - 'A');
            if (c >= '0' && c <= '9')
                return Key.D0 + (c - '0');
            return null;
        }

        internal static TextBlock BuildLabel(string text, Key? key)
        {
            var tb = new TextBlock();
            var idx = text?.IndexOf('_') ?? -1;
            if (idx >= 0 && idx < text.Length - 1 && key != null && ParseKey(text) == key)
            {
                if (idx > 0)
                    tb.Inlines.Add(new Run(text.Substring(0, idx)));
                tb.Inlines.Add(new Run(text[idx + 1].ToString()) { TextDecorations = TextDecorations.Underline });
                if (idx + 2 < text.Length)
                    tb.Inlines.Add(new Run(text.Substring(idx + 2)));
                return tb;
            }

            // The underscore is a markup marker, not a local letter shortcut. With an explicit
            // key render it after the translated caption (all key symbols are Latin).
            var caption = idx >= 0 && idx < text.Length - 1 ? text.Remove(idx, 1) : text;
            if (key == null)
            {
                tb.Text = caption;
                return tb;
            }
            tb.Inlines.Add(new Run(caption + " ("));
            var label = key >= Key.D0 && key <= Key.D9 ? ((int)(key.Value - Key.D0)).ToString() : key.ToString();
            tb.Inlines.Add(new Run(label) { TextDecorations = TextDecorations.Underline });
            tb.Inlines.Add(new Run(")"));
            return tb;
        }
    }
}
