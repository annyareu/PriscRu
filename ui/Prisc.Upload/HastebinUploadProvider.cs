using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;

namespace Prisc.Upload
{
    public class HastebinUploadProvider : UploadProviderBase
    {
        public override string Name
        {
            get
            {
                try
                {
                    return $"hastebin ({new Uri(HasteBinUrl).Host})";
                }
                catch
                {
                    return "hastebin";
                }
            }
        }

        public override string Description => UploadText.T("UploadExtra_HastebinUploadProvider_Description");

        public override SupportedUploadType SupportedUpload => SupportedUploadType.Text;

        public override Stream Icon => new Resource().HastebinIcon;

        [UploadDisplayName("UploadExtra_Label_HasteBinUrl")]
        public string HasteBinUrl
        {
            get => _hasteBinUrl;
            set => Set(ref _hasteBinUrl, value, nameof(HasteBinUrl), nameof(Name));
        }

        private string _hasteBinUrl = "https://pastie.io";

        public override async Task<UploadResult> UploadAsync(Stream fileStream, UploadProgressHandler progress, string uploadName, CancellationToken cancelToken)
        {
            var url = HasteBinUrl.TrimEnd('/');
            var result = await SendFileAsContent(url + "/documents", fileStream, progress, cancelToken: cancelToken);
            var resp = JsonSerializer.Deserialize(result, UploadJsonContext.Default.HasebinResponse);

            if (resp?.key == null)
                throw new Exception(UploadText.T("UploadExtra_Message_5"));

            var fileUrl = url + "/" + resp.key;

            var ext = Path.GetExtension(uploadName);
            if (!String.IsNullOrWhiteSpace(ext))
                fileUrl += ext;

            return new UploadResult()
            {
                Provider = this,
                PublicUrl = fileUrl,
                FileName = uploadName,
                DeleteKey = resp.secret,
            };
        }

    }

    internal class HasebinResponse
    {
        public string key { get; set; }

        // pastie.io only, native hastebin does not support
        public string secret { get; set; }
    }
}
