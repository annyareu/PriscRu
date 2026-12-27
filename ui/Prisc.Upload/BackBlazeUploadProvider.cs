using System;
using System.ComponentModel;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Prisc.Upload
{
    /// <summary>
    /// Uploads to Backblaze B2 through its S3-compatible API by delegating to a
    /// privately-configured <see cref="S3UploadProvider"/>, so B2 shares the S3 implementation
    /// including accelerated uploads. The native B2 API is no longer used; uploads made by the
    /// retired native provider stored a B2 fileId (always "4_...") and can no longer be deleted
    /// from within Prisc.
    /// </summary>
    public class BackBlazeUploadProvider : UploadProviderBase, IAccelerateProvider
    {
        public override string Name => "BackBlaze B2";

        public override string Description => UploadText.T("UploadExtra_BackBlazeUploadProvider_Description");

        public override SupportedUploadType SupportedUpload => SupportedUploadType.All;

        public override Stream Icon => new Resource().BackBlazeIcon;

        // uploads delegate to S3UploadProvider, which handles non-seekable streams via multipart
        public override bool SupportsUnseekableUpload => true;

        [UploadDescription("UploadExtra_Desc_34")]
        [UploadDisplayName("UploadExtra_Label_KeyId")]
        public string KeyId
        {
            get => _keyId;
            set => Set(ref _keyId, value);
        }

        [UploadDescription("UploadExtra_Desc_35")]
        [UploadDisplayName("UploadExtra_Label_ApplicationKey")]
        public string ApplicationKey
        {
            get => _applicationKey;
            set => Set(ref _applicationKey, value);
        }

        [UploadDescription("UploadExtra_Desc_21")]
        [UploadDisplayName("UploadExtra_Label_BucketName")]
        public string BucketName
        {
            get => _bucketName;
            set => Set(ref _bucketName, value);
        }

        [UploadDescription("UploadExtra_Desc_36")]
        [UploadDisplayName("UploadExtra_Label_Endpoint")]
        public string Endpoint
        {
            get => _endpoint;
            set => Set(ref _endpoint, value);
        }

        [UploadDescription("UploadExtra_Desc_23")]
        [UploadDisplayName("UploadExtra_Label_AccelerateUploads")]
        public bool AccelerateUploads
        {
            get => _accelerateUploads;
            set => Set(ref _accelerateUploads, value);
        }

        [UploadDescription("UploadExtra_Desc_24")]
        [UploadDisplayName("UploadExtra_Label_AccelerateServerUrl")]
        public string AccelerateServerUrl
        {
            get => _accelerateServerUrl;
            set => Set(ref _accelerateServerUrl, value);
        }

        private string _keyId;
        private string _applicationKey;
        private string _bucketName;
        private string _endpoint;
        private bool _accelerateUploads = true;
        private string _accelerateServerUrl = "https://clwd.app";

        public override async Task<UploadResult> UploadAsync(Stream fileStream, UploadProgressHandler progress, string uploadName,
            CancellationToken cancelToken)
        {
            var result = await CreateS3().UploadAsync(fileStream, progress, uploadName, cancelToken);
            result.Provider = this;
            return result;
        }

        public override async Task<UploadResult> UploadAsync(Stream fileStream, UploadProgressHandler progress, UploadUrlHandler urlAvailable,
            string uploadName, CancellationToken cancelToken)
        {
            var result = await CreateS3().UploadAsync(fileStream, progress, urlAvailable, uploadName, cancelToken);
            result.Provider = this;
            return result;
        }

        // records from the retired native-API provider stored the B2 fileId as UploadKey, which
        // the S3 API cannot delete by — and S3 DeleteObject on a nonexistent key reports success,
        // so refuse those rather than silently no-op.
        public override bool CanDelete(UploadDeleteInfo info)
            => info != null
               && !String.IsNullOrEmpty(info.UploadKey)
               && !info.UploadKey.StartsWith("4_", StringComparison.Ordinal)
               && !String.IsNullOrWhiteSpace(_keyId)
               && !String.IsNullOrWhiteSpace(_applicationKey)
               && !String.IsNullOrWhiteSpace(_bucketName)
               && !String.IsNullOrWhiteSpace(_endpoint);

        public override Task DeleteAsync(UploadDeleteInfo info, CancellationToken cancelToken)
            => CreateS3().DeleteAsync(info, cancelToken);

        private S3UploadProvider CreateS3()
        {
            if (String.IsNullOrWhiteSpace(_keyId) || String.IsNullOrWhiteSpace(_applicationKey))
                throw new InvalidOperationException(UploadText.T("UploadExtra_Message_17"));
            if (String.IsNullOrWhiteSpace(_bucketName))
                throw new InvalidOperationException(UploadText.T("UploadExtra_Message_18"));

            var host = (_endpoint ?? "").Trim();
            if (host.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                host = host.Substring("https://".Length);
            else if (host.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                host = host.Substring("http://".Length);
            host = host.TrimEnd('/');

            var parts = host.Split('.');
            if (parts.Length != 4 || parts[0] != "s3" || parts[2] != "backblazeb2" || parts[3] != "com")
                throw new InvalidOperationException(
                    UploadText.T("UploadExtra_Message_19"));

            return new S3UploadProvider
            {
                AccessKeyId = _keyId,
                SecretAccessKey = _applicationKey,
                BucketName = _bucketName,
                UseCustomEndpoint = true,
                CustomEndpoint = "https://" + host,
                Region = parts[1],
                // B2 rejects the data-integrity checksums newer AWS SDKs send by default
                DisableChecksumValidation = true,
                AccelerateUploads = _accelerateUploads,
                AccelerateServerUrl = _accelerateServerUrl,
            };
        }
    }
}
