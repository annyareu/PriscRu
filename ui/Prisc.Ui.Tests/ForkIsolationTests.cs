using System;
using System.IO;
using Prisc.Config;
using Prisc.UI;
using Xunit;

namespace Prisc.Ui.Tests
{
    public class ForkIsolationTests
    {
        [Fact]
        public void Fork_has_its_own_data_and_settings_roots()
        {
            Assert.True(ForkIdentity.IsPortable);
            Assert.False(ForkIdentity.MayUseOfficialIntegration);
            Assert.Equal("PriscRu", Constants.PriscAppName);
            Assert.Equal(Path.Combine(PathConstants.DataDirectory, "PriscRu"), PathConstants.AppDataRoot);
            Assert.NotEqual(Path.Combine(PathConstants.DataDirectory, "Prisc"), PathConstants.AppDataRoot);
            Assert.NotEqual(Path.Combine(PathConstants.DataDirectory, "Clowd"), PathConstants.AppDataRoot);
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            Assert.Equal(Path.Combine(appData, "PriscRu"), Path.GetDirectoryName(SettingsService.FilePath));
            Assert.StartsWith("PriscRu", Path.GetFileName(SettingsService.FilePath));
        }

        [Fact]
        public void Fork_cannot_enable_official_install_integrations()
        {
            Assert.Null(PathConstants.VelopackInstallRoot);
            Assert.False(AutoStartManager.IsSupported);
            Assert.False(AutoStartManager.IsEnabled());
            Assert.False(SparsePackageManager.IsSupported);
            Assert.False(UpdateService.Default.IsSupported);
            Assert.Null(UpdateService.Default.InstalledChannel);
        }
    }
}
