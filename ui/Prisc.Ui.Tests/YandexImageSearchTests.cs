using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Prisc;
using Prisc.Config;
using Prisc.UI;
using SkiaSharp;
using Xunit;

namespace Prisc.Ui.Tests
{
    public class YandexImageSearchTests
    {
        [Fact]
        public void Current_response_builds_a_new_browser_session_url_without_trusting_arbitrary_urls()
        {
            // Same response shape as the live synthetic-image check, with invented test ids.
            var url = YandexImageSearch.BuildResultUrl("{\"cbir_id\":\"13224810/test_1234\",\"url\":\"file:///untrusted\"}");
            Assert.Equal("https://yandex.ru/images/search?rpt=imageview&url=https%3A%2F%2Favatars.mds.yandex.net%2Fget-images-cbir%2F13224810%2Ftest_1234%2Forig&cbir_id=13224810%2Ftest_1234&tabInt=1", url);
            Assert.StartsWith("https://yandex.ru/images-apphost/image-download?", YandexImageSearch.UploadEndpoint);
            Assert.Equal(url, YandexImageSearch.BuildResultUrl("{\"image_shard\":13224810,\"image_id\":\"test_1234\"}"));
        }

        [Theory]
        [InlineData("{\"type\":\"captcha\",\"captcha\":{\"captcha-page\":\"https://example.invalid\"}}")]
        [InlineData("{\"cbir_id\":\"1234/../../other\"}")]
        [InlineData("{\"cbir_id\":\"javascript:alert(1)\"}")]
        public void Rejects_captcha_or_invalid_result_ids(string input)
        {
            Assert.Throws<InvalidDataException>(() => YandexImageSearch.BuildResultUrl(input));
        }

        [Theory]
        [InlineData(false, true)]
        [InlineData(false, false)]
        [InlineData(true, true)]
        [InlineData(true, false)]
        public void Capture_search_choice_survives_cold_and_warm_arguments_but_not_forced_enable(bool yandex, bool enabled)
        {
            var root = new SettingsRoot();
            Assert.False(root.Capture.ImageSearchYandex);
            root.General.UseSystemAccentColor = false;
            root.Capture.ImageSearchYandex = yandex;
            root.Capture.ImageSearchEnabled = enabled;
            var culture = CultureInfo.GetCultureInfo("ru-RU");
            var cold = CaptureArguments.Build("session", root, CaptureMode.Region, uiCulture: culture);
            var warm = CaptureArguments.BuildStandby("sessions", root, uiCulture: culture);
            foreach (var args in new[] { cold, warm })
            {
                Assert.Equal(yandex, args.Contains("--yandex-image-search"));
                Assert.Equal(!enabled, args.Contains("--no-image-search"));
            }
        }

        [Fact]
        public void Last_used_provider_persists_in_the_real_settings_file()
        {
            var folder = Path.Combine(Path.GetTempPath(), "prisc-search-settings-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, "settings.json");
            try
            {
                var root = SettingsService.Load(path);
                Assert.False(root.Capture.ImageSearchYandex);
                root.Capture.ImageSearchYandex = true;
                SettingsService.Save(root, path);
                var saved = SettingsService.Load(path);
                Assert.True(saved.Capture.ImageSearchYandex);
                saved.Capture.ImageSearchYandex = false;
                SettingsService.Save(saved, path);
                Assert.False(SettingsService.Load(path).Capture.ImageSearchYandex);
            }
            finally { Directory.Delete(folder, true); }
        }

        [Theory]
        [InlineData("search-image", false)]
        [InlineData("search-image yandex", true)]
        public void Capture_marker_keeps_the_captured_png_until_the_selected_service_owns_it(string marker, bool yandex)
        {
            var folder = Path.Combine(Path.GetTempPath(), "prisc-search-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            string moved = null;
            try
            {
                var png = CreatePng(Path.Combine(folder, "cropped.png"), 128, 80);
                File.WriteAllText(Path.Combine(folder, "action.txt"), marker + "\n");
                var result = CaptureSessionDispatcher.ProcessFinishedSession(folder);
                Assert.NotNull(result);
                moved = result.ImagePath;
                Assert.Equal(CaptureAction.SearchImage, result.Action);
                Assert.Equal(yandex, result.ImageSearchYandex);
                Assert.False(Directory.Exists(folder));
                Assert.Equal(png, File.ReadAllBytes(moved));
            }
            finally
            {
                if (moved != null) File.Delete(moved);
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        [Fact]
        public void Creates_and_decodes_actual_jpeg_payload_within_yandex_dimensions()
        {
            var path = Path.Combine(Path.GetTempPath(), "prisc-search-test-" + Guid.NewGuid().ToString("N") + ".png");
            try
            {
                var png = CreatePng(path, 5000, 1000);
                var bytes = YandexImageSearch.EncodeJpeg(path);
                Assert.Equal(0xFF, bytes[0]);
                Assert.Equal(0xD8, bytes[1]);
                using var jpeg = SKBitmap.Decode(bytes);
                Assert.NotNull(jpeg);
                Assert.Equal(4096, jpeg.Width);
                Assert.Equal(819, jpeg.Height);
                var pixel = jpeg.GetPixel(300, 200);
                Assert.True(pixel.Blue > 150 && pixel.Red < 100, "decoded image pixels should match the source");
                Assert.Equal(png, File.ReadAllBytes(path));
            }
            finally { if (File.Exists(path)) File.Delete(path); }
        }

        [Fact]
        public async Task Upload_sends_a_real_jpeg_body_and_constructs_the_result_from_response()
        {
            var path = Path.Combine(Path.GetTempPath(), "prisc-search-test-" + Guid.NewGuid().ToString("N") + ".png");
            try
            {
                var png = CreatePng(path, 64, 48);
                using var client = new HttpClient(new AssertJpegHandler());
                var url = await YandexImageSearch.UploadAsync(client, path);
                Assert.Contains("cbir_id=123%2Ftest123", url);
                Assert.Equal(png, File.ReadAllBytes(path));
            }
            finally { if (File.Exists(path)) File.Delete(path); }
        }

        private sealed class AssertJpegHandler : HttpMessageHandler
        {
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Assert.Equal(HttpMethod.Post, request.Method);
                Assert.Equal(YandexImageSearch.UploadEndpoint, request.RequestUri.AbsoluteUri);
                Assert.Equal("image/jpeg", request.Content.Headers.ContentType.MediaType);
                using var decoded = SKBitmap.Decode(await request.Content.ReadAsByteArrayAsync(cancellationToken));
                Assert.NotNull(decoded);
                Assert.Equal(64, decoded.Width);
                Assert.Equal(48, decoded.Height);
                Assert.True(decoded.GetPixel(32, 24).Blue > 150);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"cbir_id\":\"123/test123\"}") };
            }
        }

        private static byte[] CreatePng(string path, int width, int height)
        {
            using var bitmap = new SKBitmap(width, height);
            bitmap.Erase(new SKColor(20, 100, 220));
            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            byte[] png = data.ToArray();
            File.WriteAllBytes(path, png);
            return png;
        }
    }
}
