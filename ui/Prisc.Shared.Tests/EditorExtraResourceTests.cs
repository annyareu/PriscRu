using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Prisc.Localization;
using Xunit;

namespace Prisc.Shared.Tests
{
    public class EditorExtraResourceTests
    {
        [Fact]
        public void EditorExtraResources_HaveIdenticalKeysAndFormatArguments()
        {
            static Dictionary<string, string> Read(CultureInfo culture) =>
                EditorText.Resources.GetResourceSet(culture, true, false).Cast<DictionaryEntry>()
                    .ToDictionary(e => (string)e.Key, e => (string)e.Value);
            var neutral = Read(CultureInfo.InvariantCulture);
            var russian = Read(CultureInfo.GetCultureInfo("ru"));
            Assert.NotEmpty(neutral);
            Assert.Equal(neutral.Keys.OrderBy(k => k), russian.Keys.OrderBy(k => k));
            foreach (var key in neutral.Keys)
            {
                Assert.NotEqual(neutral[key], russian[key]);
                static string[] Placeholders(string value) => Regex.Matches(value, @"\{\d+")
                    .Select(m => m.Value).OrderBy(s => s).ToArray();
                Assert.Equal(Placeholders(neutral[key]), Placeholders(russian[key]));
            }
        }

        [Fact]
        public void EditorFileOpenPrompt_PreservesTheUserFileName_AndFallsBackToEnglish()
        {
            var prior = CultureInfo.CurrentUICulture;
            try
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("ru-RU");
                Assert.Equal("Перемещение холста", EditorText.DisplayName("Panning"));
                Assert.Equal("Контур", EditorText.DisplayName("Path"));
                const string filename = "My text {0}.png";
                var message = EditorText.T("Extra_ChangedPrompt", filename);
                Assert.Contains(filename, message);
                Assert.Contains("изменился", message);
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
                Assert.Equal("Panning", EditorText.DisplayName("Panning"));
                Assert.Contains("has changed", EditorText.T("Extra_ChangedPrompt", filename));
            }
            finally { CultureInfo.CurrentUICulture = prior; }
        }
    }
}
