using System;
using System.Net;
using System.Text.Json;
using Prisc.UI;
using Xunit;

namespace Prisc.Ui.Tests
{
    public class ReverseImageSearchPageTests
    {
        [Fact]
        public void Russian_capture_page_localizes_all_text_and_preserves_form()
        {
            var png = new byte[] { 137, 80, 78, 71 };
            var title = "Поиск по изображению";
            var sending = "Отправка снимка…";
            var failure = "Не удалось начать поиск ({0}).";
            var unsupported = "Браузер не поддерживает форму";
            var page = ReverseImageSearch.BuildLocalizedPage(png, "ru", title, sending, failure, unsupported);
            Assert.Contains("<html lang=\"ru\">", page);
            Assert.Contains("<title>" + WebUtility.HtmlEncode(title) + "</title>", page);
            Assert.Contains("<p id=\"msg\">" + WebUtility.HtmlEncode(sending) + "</p>", page);
            Assert.Contains(JsonSerializer.Serialize(failure), page);
            Assert.Contains(JsonSerializer.Serialize(unsupported), page);
            Assert.Contains("https://lens.google.com/v3/upload?ep=ccm&amp;s=&amp;st=", page);
            Assert.Contains("name=\"encoded_image\"", page);
            Assert.Contains("atob('" + Convert.ToBase64String(png) + "')", page);
        }

        [Fact]
        public void Edited_translations_are_encoded_in_html_and_script_contexts()
        {
            const string text = "</script><script>alert('x')</script> & \"quote\"";
            var page = ReverseImageSearch.BuildLocalizedPage(new byte[] { 1 }, "en", text, text, text + " {0}", text);
            Assert.Contains("<html lang=\"en\">", page);
            Assert.Contains(WebUtility.HtmlEncode(text), page);
            Assert.Contains(JsonSerializer.Serialize(text + " {0}"), page);
            Assert.Contains(JsonSerializer.Serialize(text), page);
            Assert.DoesNotContain("</script><script>", page);
            Assert.Contains(".textContent =", page);
            Assert.Contains("failureTemplate.replace('{0}', function () { return String(why); })", page);
        }
    }
}
