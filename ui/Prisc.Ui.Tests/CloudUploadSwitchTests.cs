using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Threading;
using Prisc.Config;
using Prisc.UI.Pages;
using Xunit;

namespace Prisc.Ui.Tests
{
    [Collection(HeadlessApp.Collection)]
    public class CloudUploadSwitchTests
    {
        [AvaloniaFact]
        public void ActualUploadPageSwitchHidesCloudServicesWithoutDisablingTelegram()
        {
            var previous = SettingsRoot.Current;
            SettingsRoot.Current = new SettingsRoot();
            var app = Application.Current;
            var styles = new Uri("avares://Prisc.Ui/Assets/AppResources.axaml");
            app.Styles.Add(new StyleInclude(styles) { Source = styles });
            foreach (var name in new[] { "VectorGeometries.axaml", "VectorIcons.axaml" })
            {
                var uri = new Uri("avares://Prisc.Ui/Assets/" + name);
                app.Resources.MergedDictionaries.Add(new ResourceInclude(uri) { Source = uri });
            }

            var page = new UploadSettingsPage();
            var window = new Window { Width = 680, Height = 450, Content = page };
            window.Show();
            try
            {
                var toggle = page.FindControl<ToggleSwitch>("CloudUploadsToggle");
                var body = page.FindControl<StackPanel>("Body");
                Dispatcher.UIThread.RunJobs();
                Assert.True(toggle.IsChecked == true);
                Assert.True(body.IsVisible);
                Assert.True(SettingsRoot.Current.Uploads.TelegramEnabled);
                toggle.Focus();
                window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
                window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(UploadsMode.Off, SettingsRoot.Current.Uploads.Mode);
                Assert.False(body.IsVisible);
                Assert.False(page.HeaderContent.IsVisible);
                Assert.True(SettingsRoot.Current.Uploads.TelegramEnabled);
                Assert.True(toggle.IsVisible);

                toggle.Focus();
                window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
                window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(UploadsMode.On, SettingsRoot.Current.Uploads.Mode);
                Assert.True(body.IsVisible);
                Assert.True(SettingsRoot.Current.Uploads.TelegramEnabled);
            }
            finally
            {
                window.Close();
                SettingsRoot.Current = previous;
            }
        }
    }
}
