using System;
using Avalonia;
using Avalonia.VisualTree;
using Prisc.Localization;
using Prisc.UI.Controls;

namespace Prisc.UI.VideoEditor
{
    /// <summary>
    /// The rich tip behind each add-track button on the video editor's tool strip: a
    /// <see cref="ToolTipCard"/> whose demo is named by its file stem under Assets/TrackTips, so
    /// the markup in VideoEditorWindow.axaml can say <c>DemoName="video"</c>. The window's
    /// code-behind drives <see cref="ToolTipCard.DisabledReason"/> from the same places it raises
    /// the commands' CanExecute.
    /// </summary>
    public class TrackTip : ToolTipCard
    {
        /// <summary>The demo's file stem under Assets/TrackTips: "video" shows track-video.gif.</summary>
        public static readonly StyledProperty<string> DemoNameProperty =
            AvaloniaProperty.Register<TrackTip, string>(nameof(DemoName));

        public string DemoName
        {
            get => GetValue(DemoNameProperty);
            set => SetValue(DemoNameProperty, value);
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == DemoNameProperty)
            {
                // tools/track-tips/generate.py renders them; tools/track-tips/README.md documents
                // the storyboard, the style rules and how to add a demo for a new tool.
                UpdateDemo();
            }
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            Loc.CultureChanged += OnCultureChanged;
            UpdateDemo();
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            Loc.CultureChanged -= OnCultureChanged;
            base.OnDetachedFromVisualTree(e);
        }

        private void OnCultureChanged(object sender, EventArgs e) => UpdateDemo();

        private void UpdateDemo()
        {
            var name = DemoName;
            var folder = Loc.CurrentUICulture.TwoLetterISOLanguageName == "ru" ? "TrackTips/ru" : "TrackTips";
            DemoSource = String.IsNullOrEmpty(name) ? null : DemoUri(folder, "track-" + name);
        }
    }
}
