using System;
using System.Collections;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Prisc.Upload;
using Xunit;

namespace Prisc.Shared.Tests
{
    public class UploadLocalizationTests
    {
        [Fact]
        public void RussianUploadResources_AreCompleteAndPlaceholdersMatch()
        {
            var neutral = UploadText.Resources.GetResourceSet(CultureInfo.InvariantCulture, true, false);
            var russian = UploadText.Resources.GetResourceSet(CultureInfo.GetCultureInfo("ru"), true, false);
            Assert.NotNull(neutral);
            Assert.NotNull(russian);
            var en = neutral.Cast<DictionaryEntry>().ToDictionary(e => (string)e.Key, e => (string)e.Value);
            var ru = russian.Cast<DictionaryEntry>().ToDictionary(e => (string)e.Key, e => (string)e.Value);
            Assert.Equal(en.Keys.OrderBy(x => x), ru.Keys.OrderBy(x => x));
            foreach (var (key, value) in en)
            {
                Assert.Matches("[А-Яа-яЁё]", ru[key]);
                Assert.Equal(Regex.Matches(value, @"\{\d+\}").Select(m => m.Value).OrderBy(x => x),
                    Regex.Matches(ru[key], @"\{\d+\}").Select(m => m.Value).OrderBy(x => x));
            }
        }

        [Fact]
        public void ProviderDisplayText_AndSettingsAttributesFollowLanguage_IdentitiesUnchanged()
        {
            var old = CultureInfo.CurrentUICulture;
            try
            {
                var providerTypes = typeof(CatboxUploadProvider).Assembly.GetTypes()
                    .Where(t => typeof(UploadProviderBase).IsAssignableFrom(t) && !t.IsAbstract);
                foreach (var type in providerTypes)
                {
                    var provider = (UploadProviderBase)Activator.CreateInstance(type);
                    CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
                    var name = provider.Name;
                    var english = provider.Description;
                    CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("ru");
                    Assert.Equal(name, provider.Name);
                    Assert.NotEqual(english, provider.Description);
                    Assert.Matches("[А-Яа-яЁё]", provider.Description);
                    // This is the same reflection boundary SettingsControlFactory reads.
                    foreach (PropertyDescriptor property in TypeDescriptor.GetProperties(provider))
                    {
                        if (!property.IsBrowsable || property.IsReadOnly) continue;
                        Assert.Matches("[А-Яа-яЁё]", property.DisplayName);
                        var description = property.Attributes.OfType<DescriptionAttribute>().FirstOrDefault()?.Description;
                        if (!string.IsNullOrEmpty(description))
                            Assert.Matches("[А-Яа-яЁё]", description);
                    }
                }
                var field = typeof(CatboxUploadProvider.CatBoxExpiry).GetField("_1h");
                Assert.Equal("1 час", field.GetCustomAttribute<DescriptionAttribute>().Description);
            }
            finally { CultureInfo.CurrentUICulture = old; }
        }

        [Fact]
        public void HtmlErrorDetection_WorksInRussianAndAcrossLanguageChanges()
        {
            var old = CultureInfo.CurrentUICulture;
            try
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("ru");
                var russian = UploadProviderBase.SummarizeErrorBody("<html><title>403 | Forbidden</title></html>");
                Assert.Equal("(страница ошибки HTML: 403 | Forbidden)", russian);
                Assert.Equal(0, UploadText.HtmlErrorIndex(russian));
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
                Assert.Equal(0, UploadText.HtmlErrorIndex(russian));
                var english = UploadProviderBase.SummarizeErrorBody("<html><title>403 | Forbidden</title></html>");
                Assert.Equal("(HTML error page: 403 | Forbidden)", english);
                Assert.Equal(0, UploadText.HtmlErrorIndex(english));
                Assert.Equal(-1, UploadText.HtmlErrorIndex("Invalid uploader"));
            }
            finally { CultureInfo.CurrentUICulture = old; }
        }
    }
}
