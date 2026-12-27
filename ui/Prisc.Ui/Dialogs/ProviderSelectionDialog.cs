using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Prisc.Config;

namespace Prisc.UI.Dialogs
{
    /// <summary>
    /// Replaces the WPF TaskDialog command-link prompt shown when an upload has no default
    /// provider for its content type: one button per enabled provider, plus an optional
    /// "set as default" checkbox. Also opened explicitly (editor upload button right-click)
    /// to send a single upload somewhere other than the default.
    /// </summary>
    internal static class ProviderSelectionDialog
    {
        public sealed class Selection
        {
            public UploadProviderInfo Info { get; init; }
            public bool SetAsDefault { get; init; }
        }

        public static async Task<Selection> ShowAsync(SupportedUploadType type, UploadProviderInfo[] providers)
        {
            var wnd = new SystemThemedWindow
            {
                Title = Prisc.Localization.Loc.T("SettingsExtra_6c478197b9a2", Prisc.Localization.Loc.Translate(type.ToString())),
                Width = 420,
                // the SystemThemedWindow default MinWidth (460) would silently win over Width
                MinWidth = 420,
                SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                CanResize = false,
            };

            UploadProviderInfo chosen = null;

            var panel = new StackPanel { Margin = new Avalonia.Thickness(24, 16), Spacing = 10 };

            panel.Children.Add(new TextBlock
            {
                Text = Prisc.Localization.Loc.T("SettingsExtra_20a8ec9fad45"),
                FontWeight = Avalonia.Media.FontWeight.Bold,
            });

            var hasDefault = providers.Any(p => p.DefaultFor.HasFlag(type));
            panel.Children.Add(new TextBlock
            {
                Text = hasDefault
                    ? Prisc.Localization.Loc.T("SettingsExtra_102ebfbbd6db")
                    : Prisc.Localization.Loc.T("SettingsExtra_58654945a82d", Prisc.Localization.Loc.Translate(type.ToString())),
                TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                Opacity = 0.8,
            });

            var setDefault = new CheckBox { Content = Prisc.Localization.Loc.T("SettingsExtra_43a7433382fa", Prisc.Localization.Loc.Translate(type.ToString())) };

            foreach (var p in providers)
            {
                var icon = new Image { Width = 24, Height = 24, Stretch = Avalonia.Media.Stretch.Uniform };
                try
                {
                    using var stream = p.Provider.Icon;
                    if (stream != null)
                        icon.Source = new Bitmap(stream);
                }
                catch {; }

                var text = new StackPanel { Margin = new Avalonia.Thickness(10, 0, 0, 0) };
                var name = p.DefaultFor.HasFlag(type) ? $"{p.Provider.Name} (default)" : p.Provider.Name;
                text.Children.Add(new TextBlock { Text = name, FontWeight = Avalonia.Media.FontWeight.Bold });
                text.Children.Add(new TextBlock { Text = p.Provider.Description, Opacity = 0.8, TextWrapping = Avalonia.Media.TextWrapping.Wrap });

                var content = new StackPanel { Orientation = Orientation.Horizontal };
                content.Children.Add(icon);
                content.Children.Add(text);

                var btn = new Button
                {
                    Content = content,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Padding = new Avalonia.Thickness(10, 8),
                };
                var captured = p;
                btn.Click += (_, _) =>
                {
                    chosen = captured;
                    wnd.Close();
                };
                panel.Children.Add(btn);
            }

            panel.Children.Add(setDefault);

            // footer strip matching MessageDialog (tinted bar, action right-aligned)
            var cancel = new Button
            {
                Content = Prisc.Localization.Loc.T("SettingsExtra_a2892bb0e98b"),
                MinWidth = 80,
                HorizontalAlignment = HorizontalAlignment.Right,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                IsCancel = true,
            };
            cancel.Click += (_, _) => wnd.Close();

            var footer = new Border
            {
                Child = cancel,
                Padding = new Avalonia.Thickness(16, 10),
            };
            footer.Bind(Border.BackgroundProperty, footer.GetResourceObservable("SemiColorFill0"));

            var root = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(footer, Dock.Bottom);
            root.Children.Add(footer);
            root.Children.Add(panel);

            wnd.Content = root;

            var owner = GetActiveWindow();
            if (owner != null && owner != wnd)
                await wnd.ShowDialog(owner);
            else
            {
                var tcs = new TaskCompletionSource();
                wnd.Closed += (_, _) => tcs.TrySetResult();
                wnd.Show();
                await tcs.Task;
            }

            if (chosen == null)
                return null;

            return new Selection { Info = chosen, SetAsDefault = setDefault.IsChecked == true };
        }

        private static Window GetActiveWindow()
        {
            if (Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                return desktop.Windows.FirstOrDefault(w => w.IsActive)
                       ?? desktop.MainWindow
                       ?? desktop.Windows.FirstOrDefault();
            }

            return null;
        }
    }
}
