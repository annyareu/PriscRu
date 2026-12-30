using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Controls.Notifications;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
// Avalonia 12 moved TryGetTextAsync and friends off IClipboard into extension methods here.
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Prisc.Config;
using Prisc.UI.Config;
using Prisc.UI.Dialogs;
using Prisc.UI.Helpers;
using Ursa.Controls;

// Ursa ships a Toast of its own; this page means the app's toast helper.
using Toast = Prisc.UI.Helpers.Toast;

namespace Prisc.UI.Pages
{
    public partial class UploadSettingsPage : UserControl, IPageHeaderContent
    {
        // the import/export strip shown beside the page title. The page owns the control but does
        // not host it — the window's header does (see IPageHeaderContent).
        private readonly Control _transferBar;

        public UploadSettingsPage()
        {
            InitializeComponent();
            DataContext = SettingsRoot.Current.Uploads;
            _transferBar = BuildTransferBar();

            // Uploads Off leaves the compact selector and local sharing: the provider list, the zip option
            // and the header's import/export strip all describe uploads that cannot happen. Bindings
            // rather than a PropertyChanged subscription: the settings object outlives every
            // settings window, and a binding to it is held weakly.
            Body.Bind(IsVisibleProperty, CompiledBinding.Create<SettingsUpload, bool>(u => u.IsEnabled, source: SettingsRoot.Current.Uploads));
            _transferBar.Bind(IsVisibleProperty, CompiledBinding.Create<SettingsUpload, bool>(u => u.IsEnabled, source: SettingsRoot.Current.Uploads));

            InitializeContextMenu();

            // the header's Reset covers the two options; providers, their defaults and their
            // credentials are not part of it (a slip there would lose an account's sign-in)
            var reset = new SettingsGroupReset("Upload Options");
            reset.AddProperty(SettingsRoot.Current.Uploads, nameof(SettingsUpload.WrapDangerousUploadsInZip));
            reset.AddProperty(SettingsRoot.Current.General, nameof(SettingsGeneral.RegisterExplorerContextMenu), ContextMenuCheck);
            OptionsGroup.Header = reset.CreateHeader();
        }

        // ---- "Upload with Prisc" shell entry ----

        /// <summary>
        /// The Explorer/Finder context menu entry. It lives on this page rather than under System
        /// because the verb does one thing — upload the selection — so it is meaningless while
        /// uploads are off; sitting inside <c>Body</c> it disappears with the rest of the page, and
        /// App drops the registration itself so the entry leaves Explorer too.
        /// </summary>
        /// <remarks>Same shape as the auto-start checkbox: the box writes the setting, App applies
        /// it (registers the sparse package), and this reports back only when that failed.</remarks>
        private void InitializeContextMenu()
        {
            // the setting still lives in SettingsGeneral (that is where it is persisted), so the
            // box is bound explicitly rather than through this page's DataContext.
            ContextMenuCheck.Bind(CheckBox.IsCheckedProperty,
                                  CompiledBinding.Create<SettingsGeneral, bool>(g => g.RegisterExplorerContextMenu,
                                      source: SettingsRoot.Current.General, mode: BindingMode.TwoWay));

            if (!OperatingSystem.IsWindows())
            {
                // macOS: the Finder service is declared in Info.plist and enabled by the OS by
                // default (NSRequiredContext); its on/off switch is system-managed, so there is
                // nothing for a checkbox here to do — just say where the entry lives.
                ContextMenuCheck.IsVisible = false;
                ContextMenuCaption.Text = Prisc.Localization.Loc.T("SettingsExtra_37a439901939");
                ContextMenuSettingsButton.IsVisible = true;
                return;
            }

            if (!SparsePackageManager.IsSupported)
            {
                // the entry is only ever the Win11 sparse package (the classic verb is gone, see
                // ClassicContextMenuCleanup), which Windows 10 and loose or dev builds cannot have
                ContextMenuCheck.IsVisible = false;
                ContextMenuCaption.Text = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)
                    ? Prisc.Localization.Loc.T("SettingsExtra_444f306fee91")
                    : Prisc.Localization.Loc.T("SettingsExtra_a8fa555744fe");
                return;
            }

            AttachedToVisualTree += (s, e) =>
            {
                SparsePackageManager.StateChanged += OnContextMenuStateChanged;
                ShowContextMenuCaption();
            };

            DetachedFromVisualTree += (s, e) =>
            {
                SparsePackageManager.StateChanged -= OnContextMenuStateChanged;
            };
        }

        /// <summary>Opens System Settings → Keyboard, the pane hosting the Keyboard Shortcuts →
        /// Services list where the Finder service can be toggled. The Shortcuts sheet itself is
        /// not deep-linkable, so the caption spells out the remaining clicks.</summary>
        private void OnContextMenuSettingsClick(object sender, RoutedEventArgs e)
        {
            try
            {
                System.Diagnostics.Process.Start("open", new[] { "x-apple.systempreferences:com.apple.Keyboard-Settings.extension?Shortcuts" });
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("Failed to open System Settings: " + ex);
                SentryConfig.CaptureHandled(ex, "settings.open-keyboard-pane");
            }
        }

        private void OnContextMenuStateChanged(object sender, EventArgs e) =>
            Avalonia.Threading.Dispatcher.UIThread.Post(ShowContextMenuCaption);

        private void ShowContextMenuCaption()
        {
            // a failed registration wins over the hint: a checkbox that silently does nothing is
            // worse than no checkbox.
            ContextMenuCaption.Text = SparsePackageManager.LastError is { } err
                ? Prisc.Localization.Loc.T("SettingsExtra_a5ae16907699", err)
                : Prisc.Localization.Loc.T("SettingsExtra_64d971f70687");
        }

        public Control HeaderContent => _transferBar;

        private Control BuildTransferBar()
        {
            var import = new Button { Content = Prisc.Localization.Loc.T("SettingsExtra_d31f11066f15") };
            ToolTip.SetTip(import, Prisc.Localization.Loc.T("SettingsExtra_f3789b70c143"));
            import.Click += ImportClicked;

            var export = new Button { Content = Prisc.Localization.Loc.T("SettingsExtra_b6c3d5a98d55") };
            ToolTip.SetTip(export, Prisc.Localization.Loc.T("SettingsExtra_3499c1ac6ac6"));
            export.Click += ExportClicked;

            return new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Spacing = 8,
                Children = { import, export },
            };
        }

        private async void ExportClicked(object sender, RoutedEventArgs e)
        {
            var window = TopLevel.GetTopLevel(this) as Window;
            var uploads = SettingsRoot.Current.Uploads;

            var items = uploads.Providers
                .Select(p => new ProviderMultiSelectDialog.Item
                {
                    Key = p.Provider.GetType().Name,
                    Name = p.Provider.Name,
                    Description = p.Provider.Description,
                    Icon = () => p.Provider.Icon,
                    // an enabled provider is the one the user has actually configured, so it is
                    // the one they most likely want to carry to another machine
                    IsCheckedByDefault = p.IsEnabled,
                })
                .ToArray();

            if (items.Length == 0)
            {
                Toast.Show(window, Prisc.Localization.Loc.T("SettingsExtra_7cfa0e78c406"), NotificationType.Warning);
                return;
            }

            var chosen = await ProviderMultiSelectDialog.ShowAsync(
                window,
                Prisc.Localization.Loc.T("SettingsExtra_4ab003467e9d"),
                Prisc.Localization.Loc.T("SettingsExtra_e07015f6e34d"),
                Prisc.Localization.Loc.T("SettingsExtra_07bfec99821e"),
                items);

            if (chosen == null || chosen.Length == 0)
                return;

            string text;
            try
            {
                var version = typeof(UploadSettingsPage).Assembly.GetName().Version?.ToString();
                var payload = uploads.ExportProviders(chosen, version, DateTimeOffset.UtcNow);
                text = UploadSettingsTransfer.Encode(payload);
            }
            catch (Exception ex)
            {
                SentryConfig.CaptureHandled(ex, "upload.settings-export");
                await NiceDialog.ShowNoticeAsync(this, NiceDialogIcon.Error, ex.Message, Prisc.Localization.Loc.T("SettingsExtra_2428cdff9cb4"));
                return;
            }

            var allowed = WindowNativeExtensions.ClipboardGesture(window);
            if (!allowed())
                return;
            var clipboard = window.Clipboard;
            if (clipboard == null)
            {
                await NiceDialog.ShowNoticeAsync(this, NiceDialogIcon.Error, Prisc.Localization.Loc.T("SettingsExtra_0e49443263e8"), Prisc.Localization.Loc.T("SettingsExtra_2428cdff9cb4"));
                return;
            }

            if (!await ClipboardImpl.SetClipboardText(clipboard, text, allowed))
                return;
            Toast.Show(window, chosen.Length == 1
                ? Prisc.Localization.Loc.T("SettingsExtra_b5f8135a4397")
                : Prisc.Localization.Loc.T("SettingsExtra_83c343f2bcad", chosen.Length));
        }

        private async void ImportClicked(object sender, RoutedEventArgs e)
        {
            var window = TopLevel.GetTopLevel(this) as Window;
            var uploads = SettingsRoot.Current.Uploads;

            var allowed = WindowNativeExtensions.ClipboardGesture(window);
            if (!allowed())
                return;
            var clipboard = window.Clipboard;
            string text = null;
            if (clipboard != null)
            {
                try
                {
                    text = await ClipboardImpl.GetClipboardText(clipboard, allowed);
                }
                catch
                {
                    // a clipboard held open by another app reads as "nothing of ours" here
                }
            }

            if (!allowed())
                return;
            if (!UploadSettingsTransfer.TryDecode(text, out var payload) || payload.Providers.Count == 0)
            {
                Toast.Show(window, Prisc.Localization.Loc.T("SettingsExtra_ee91c43f5f3e"), NotificationType.Warning);
                return;
            }

            var items = payload.Providers
                .Select(kvp =>
                {
                    var info = uploads.GetProviderByTypeName(kvp.Key);
                    Func<System.IO.Stream> icon = info == null ? null : () => info.Provider.Icon;
                    return new ProviderMultiSelectDialog.Item
                    {
                        Key = kvp.Key,
                        Name = info?.Provider.Name ?? kvp.Value.Name ?? kvp.Key,
                        Description = info != null
                            ? info.Provider.Description
                            : Prisc.Localization.Loc.T("SettingsExtra_015b83379e61"),
                        Icon = icon,
                        IsAvailable = info != null,
                        IsCheckedByDefault = true,
                    };
                })
                .OrderByDescending(i => i.IsAvailable)
                .ThenBy(i => i.Name, StringComparer.Ordinal)
                .ToArray();

            if (items.All(i => !i.IsAvailable))
            {
                Toast.Show(
                    window,
                    Prisc.Localization.Loc.T("SettingsExtra_004a3f122614"),
                    NotificationType.Warning);
                return;
            }

            var chosen = await ProviderMultiSelectDialog.ShowAsync(
                window,
                Prisc.Localization.Loc.T("SettingsExtra_9f0ac3c09b95"),
                Prisc.Localization.Loc.T("SettingsExtra_1979379c9ef2"),
                Prisc.Localization.Loc.T("SettingsExtra_d31f11066f15"),
                items);

            if (chosen == null || chosen.Length == 0)
                return;

            var imported = 0;
            foreach (var key in chosen)
            {
                if (payload.Providers.TryGetValue(key, out var entry) && uploads.ImportProvider(key, entry))
                    imported++;
            }

            Toast.Show(window, imported == 1
                ? "Imported 1 provider."
                : $"Imported {imported} providers.");
        }

        private void DefaultChipClicked(object sender, RoutedEventArgs e)
        {
            if (sender is not Button { Tag: string tag, DataContext: UploadProviderInfo info })
                return;

            if (!Enum.TryParse<SupportedUploadType>(tag, out var type))
                return;

            var uploads = SettingsRoot.Current.Uploads;
            if (info.DefaultFor.HasFlag(type))
                uploads.ClearDefaultProvider(info, type);
            else
                uploads.SetDefaultProvider(info, type);
        }

        private void ProviderSettingsClicked(object sender, RoutedEventArgs e)
        {
            if (sender is Control { DataContext: UploadProviderInfo info })
                OpenProviderSettings(info);
        }

        private static string TestButtonIdleContent => Prisc.Localization.Loc.T("SettingsExtra_d2d409db4546");

        private async void ProviderTestClicked(object sender, RoutedEventArgs e)
        {
            if (sender is not Button { DataContext: UploadProviderInfo info } button)
                return;

            // a click during the "Success" state starts a fresh test; cancel the pending revert
            // so the old flow can't reset the button contents underneath the new one.
            if (button.Tag is CancellationTokenSource pendingRevert)
            {
                pendingRevert.Cancel();
                button.Tag = null;
            }

            button.IsEnabled = false;
            // Use Ursa's Small class so the template's 20px arc is resized too; constraining only
            // the outer LoadingIcon to 14px clips the rotating arc into a square.
            button.Content = TestButtonContent(new LoadingIcon { Classes = { "Small" }, IsLoading = true }, Prisc.Localization.Loc.T("SettingsExtra_eb1253267acd"));

            string failure = null;
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                await info.Provider.TestAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                failure = Prisc.Localization.Loc.T("SettingsExtra_e72d75ae16cf", info.Provider.Name);
            }
            catch (Exception ex)
            {
                failure = UploadProviderBase.DescribeError(ex);
                SentryConfig.CaptureHandledNetwork(ex, "upload.provider-test");
            }
            finally
            {
                button.IsEnabled = true;
            }

            if (failure == null)
            {
                var check = new Path
                {
                    Width = 12,
                    Stretch = Stretch.Uniform,
                    VerticalAlignment = VerticalAlignment.Center,
                    Fill = this.FindResource("SemiColorSuccess") as IBrush,
                    Data = this.FindResource("IconCheckmark") as Geometry,
                };
                button.Content = TestButtonContent(check, Prisc.Localization.Loc.T("SettingsExtra_b77a36df3e10"));

                var revert = new CancellationTokenSource();
                button.Tag = revert;
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(5), revert.Token);
                    button.Content = TestButtonIdleContent;
                    button.Tag = null;
                }
                catch (OperationCanceledException)
                { }
            }
            else
            {
                button.Content = TestButtonIdleContent;
                try
                {
                    await NiceDialog.ShowNoticeAsync(button, NiceDialogIcon.Error, failure, Prisc.Localization.Loc.T("SettingsExtra_9c334317deb8"));
                }
                catch
                { }
            }
        }

        private static StackPanel TestButtonContent(Control icon, string text)
        {
            return new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                Children = { icon, new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center } },
            };
        }

        private void ProviderDoubleTapped(object sender, TappedEventArgs e)
        {
            // double-tap on the row opens settings, unless the tap landed on an
            // interactive child (switch / chip / button) which handles its own input.
            if (e.Source is Visual v && v.FindAncestorOfType<Button>(true) == null && v.FindAncestorOfType<ToggleSwitch>(true) == null)
            {
                if (sender is Control { DataContext: UploadProviderInfo info })
                    OpenProviderSettings(info);
            }
        }

        private async void OpenProviderSettings(UploadProviderInfo info)
        {
            var owner = TopLevel.GetTopLevel(this) as Window;

            var wnd = new SystemThemedWindow
            {
                Title = Prisc.Localization.Loc.T("SettingsExtra_3cd57280d748", info.Provider.Name),
                // wide enough that the longest label ("Disable checksum validation") plus a
                // full-width editor doesn't overflow the right edge.
                Width = 580,
                MinWidth = 580,
                MaxHeight = 600,
                SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
            };

            Func<Window> getWnd = () => wnd;

            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition(GridLength.Star));
            root.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

            // the factory panel has no outer padding of its own (the settings shell supplies it)
            var panel = new SettingsControlFactory(getWnd, info).GetSettingsPanel();
            panel.Margin = new Thickness(24, 16, 8, 0);
            root.Children.Add(panel);

            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Spacing = 8,
                Margin = new Avalonia.Thickness(0, 12, 24, 16),
            };

            var test = new Button
            {
                Content = TestButtonIdleContent,
                DataContext = info,
            };
            test.Click += ProviderTestClicked;
            actions.Children.Add(test);

            var close = new Button { Content = Prisc.Localization.Loc.T("SettingsExtra_b272c84a3632") };
            close.Classes.Add("Primary");
            close.Click += (_, _) => wnd.Close();
            actions.Children.Add(close);

            Grid.SetRow(actions, 1);
            root.Children.Add(actions);

            wnd.Content = root;

            if (owner != null)
                await wnd.ShowDialog(owner);
            else
                wnd.Show();
        }
    }
}
