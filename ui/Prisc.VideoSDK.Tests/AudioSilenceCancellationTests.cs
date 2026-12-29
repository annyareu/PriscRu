using System;
using System.Threading;
using Prisc.VideoSDK.Audio;
using Prisc.VideoSDK.Playback;
using Xunit;

namespace Prisc.VideoSDK.Tests
{
    public sealed class AudioSilenceCancellationTests
    {
        [Fact]
        public void Canceled_scan_does_not_open_a_file_or_report_a_silent_row()
        {
            var token = new CancellationToken(canceled: true);
            var missing = "a-file-that-must-not-be-opened-" + Guid.NewGuid() + ".mp4";
            Assert.Throws<OperationCanceledException>(() => AudioSilenceScan.IsSilent(missing, 1, token));
            Assert.Throws<OperationCanceledException>(() => AudioSilenceScan.FindSilentStreams(missing,
                new[] { new AudioStreamProbe { StreamIndex = 1 } }, token));
        }
    }
}
