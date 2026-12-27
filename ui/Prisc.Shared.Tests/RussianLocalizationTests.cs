using System.Globalization;
using Prisc.Localization;
using Xunit;

namespace Prisc.Shared.Tests
{
    public class RussianLocalizationTests
    {
        // A fork explicitly shipping Russian must not get a vacuous pass if its satellite
        // assembly is absent. Check the actual resource set, not just culture fallback.
        [Fact]
        public void RussianResources_ArePresentAndTranslateEditor()
        {
            var russian = CultureInfo.GetCultureInfo("ru");
            Assert.Contains(Loc.GetAvailableLanguages(), c => c.Name == "ru");
            Assert.NotNull(Strings.ResourceManager.GetResourceSet(russian, createIfNotExists: true, tryParents: false));
            Assert.Equal("Текст", Strings.ResourceManager.GetString("Draw_Tool_Text", russian));
            Assert.Equal("Не удалось вставить", Strings.ResourceManager.GetString("Clipboard_PasteFailed", russian));
            Assert.Equal("Над полем", Strings.ResourceManager.GetString("TextDraft_HintAbove", russian));
            Assert.Equal("Внутри поля", Strings.ResourceManager.GetString("TextDraft_HintInside", russian));
            Assert.Equal("Без подсказки", Strings.ResourceManager.GetString("TextDraft_HintOff", russian));
            Assert.Equal("Failed to paste", Strings.ResourceManager.GetString("Clipboard_PasteFailed", CultureInfo.GetCultureInfo("en")));
        }
    }
}
