using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Prisc.Localization;
using Prisc.UI.Helpers;
using SkiaSharp;

namespace Prisc.UI
{
    /// <summary>
    /// The Yandex Images upload protocol is distinct from Google Lens. The current public
    /// Yandex Images frontend POSTs a JPEG body, then navigates to its result page using
    /// the returned image id. Unlike Lens, the result opens in a separate HTTP session.
    /// Protocol checked against the live public frontend and a synthetic image 2026-12-29.
    /// </summary>
    internal static class YandexImageSearch
    {
        internal const string UploadEndpoint = "https://yandex.ru/images-apphost/image-download?cbird=111&images_avatars_size=preview&images_avatars_namespace=images-cbir";
        private const string ResultEndpoint = "https://yandex.ru/images/search?rpt=imageview";
        // Never follow a redirect with the capture body (e.g. HTTP 307); only this selected
        // service is entitled to receive it. A CAPTCHA or changed protocol is a normal failure.
        private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        {
            Timeout = TimeSpan.FromSeconds(45),
        };

        internal static async Task SearchAsync(string imagePath)
        {
            if (String.IsNullOrEmpty(imagePath) || !File.Exists(imagePath))
                return;

            try
            {
                var result = await UploadAsync(Client, imagePath);
                Process.Start(new ProcessStartInfo(result) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                // Do not upload to Google as a fallback; the user's choice was Yandex.
                Debug.WriteLine("Yandex image search failed: " + ex.GetType().Name);
                await NiceDialog.ShowNoticeAsync(null, NiceDialogIcon.Error,
                    Loc.T("Yandex_ImageSearchFailed"), Loc.T("SettingsExtra_23748995b8e1"));
            }
            finally
            {
                try { File.Delete(imagePath); }
                catch (Exception ex) { Debug.WriteLine("Failed to delete image search temp file: " + ex.GetType().Name); }
            }
        }

        // A pure transport boundary allows the real JPEG/HTTP request path to be tested without
        // opening a browser, sending user files, or relying on a live public service during CI.
        internal static async Task<string> UploadAsync(HttpClient client, string imagePath)
        {
            var jpg = await Task.Run(() => EncodeJpeg(imagePath));
            using var body = new ByteArrayContent(jpg);
            body.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            using var response = await client.PostAsync(UploadEndpoint, body);
            response.EnsureSuccessStatusCode();
            return BuildResultUrl(await response.Content.ReadAsStringAsync());
        }

        internal static byte[] EncodeJpeg(string imagePath)
        {
            using var stream = File.OpenRead(imagePath);
            using var codec = SKCodec.Create(stream) ?? throw new InvalidDataException("Invalid capture image");
            var info = codec.Info;
            // Same source-pixel ceiling as the application's image preview producer.
            if (info.Width < 1 || info.Height < 1 || (long)info.Width * info.Height > 50_000_000)
                throw new InvalidDataException("Invalid capture dimensions");
            // The public frontend limits the payload to 5M pixels and 4096 on either axis.
            var scale = Math.Min(1.0, Math.Min(4096.0 / Math.Max(info.Width, info.Height),
                Math.Sqrt(5_000_000.0 / ((double)info.Width * info.Height))));
            int w = Math.Max(1, (int)Math.Floor(info.Width * scale));
            int h = Math.Max(1, (int)Math.Floor(info.Height * scale));
            var decodeInfo = new SKImageInfo(info.Width, info.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var decoded = new SKBitmap(decodeInfo);
            if (codec.GetPixels(decodeInfo, decoded.GetPixels()) != SKCodecResult.Success)
                throw new InvalidDataException("Invalid capture pixels");
            using var bitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque));
            using (var canvas = new SKCanvas(bitmap))
            {
                // PNG rounded corners may be transparent; composite before JPEG encoding.
                canvas.Clear(SKColors.White);
                using var image = SKImage.FromBitmap(decoded);
                canvas.DrawImage(image, new SKRect(0, 0, w, h), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
            }
            using var resultImage = SKImage.FromBitmap(bitmap);
            using var jpeg = resultImage.Encode(SKEncodedImageFormat.Jpeg, 95)
                ?? throw new InvalidDataException("JPEG encoding failed");
            return jpeg.ToArray();
        }

        internal static string BuildResultUrl(string json)
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            string id = null;
            if (root.TryGetProperty("cbir_id", out var idElement) && idElement.ValueKind == JsonValueKind.String)
                id = idElement.GetString();
            else if (root.TryGetProperty("image_shard", out var shard) &&
                     root.TryGetProperty("image_id", out var imageId) && imageId.ValueKind == JsonValueKind.String)
            {
                // The public frontend constructs the same id from these two fields. Current
                // responses also include cbir_id, but either representation is sufficient.
                var shardId = shard.ValueKind == JsonValueKind.Number ? shard.GetRawText()
                    : shard.ValueKind == JsonValueKind.String ? shard.GetString() : null;
                if (shardId != null)
                    id = shardId + "/" + imageId.GetString();
            }
            // Build only the verified result origin and image CDN path; server-supplied URLs must
            // never turn into executable schemes or send the capture to a different domain.
            if (id == null || !Regex.IsMatch(id, @"\A[0-9]{1,20}/[A-Za-z0-9_-]{1,128}\z"))
                throw new InvalidDataException("Invalid image search id");
            var imageUrl = "https://avatars.mds.yandex.net/get-images-cbir/" + id + "/orig";
            return ResultEndpoint + "&url=" + Uri.EscapeDataString(imageUrl)
                + "&cbir_id=" + Uri.EscapeDataString(id) + "&tabInt=1";
        }
    }
}
