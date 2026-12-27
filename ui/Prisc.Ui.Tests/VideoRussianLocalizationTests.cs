using System;
using System.Globalization;
using Avalonia.Headless.XUnit;
using Avalonia.Platform;
using Prisc.UI.VideoEditor;
using Prisc.UI.VideoEditor.Inspector;
using Prisc.UI.VideoEditor.Timeline;
using Prisc.VideoSDK.Model;
using Xunit;

namespace Prisc.Ui.Tests
{
    [Collection(HeadlessApp.Collection)]
    public class VideoRussianLocalizationTests
    {
        private static void UnderCulture(string name, Action body)
        {
            var previous = CultureInfo.CurrentUICulture;
            try
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(name);
                body();
            }
            finally
            {
                CultureInfo.CurrentUICulture = previous;
            }
        }

        [Fact]
        public void DynamicVideoLabelsAndSdkStatusesAreRussianWithoutChangingModelValues()
        {
            var option = new SelectedItemViewModel.NamedOption("ripple", "Ripple");
            var namedDevice = new SelectedItemViewModel.NamedOption("hardware-1", "Ripple", localize: false);
            UnderCulture("ru-RU", () =>
            {
                Assert.Equal("Двусторонняя стрелка", ShapeKinds.Label(ShapeKind.DoubleArrow));
                Assert.Equal("Разгруппировать дорожки: 3", TimelineViewMath.UngroupLabel(3));
                Assert.Equal("Вставлено на новых дорожках: 2. Исходные дорожки здесь заняты. Вставленный курсор отображается только поверх клипа его записи.",
                    VideoSdkDisplay.Status("Pasted on 2 new tracks: the original tracks are occupied here. The pasted cursor shows only over a clip of its recording."));
                Assert.Equal("ripple", option.Value);
                Assert.Matches("[А-Яа-яЁё]", option.Label);
                Assert.Equal("Ripple", namedDevice.Label);
                Assert.Equal("Codec failed with error 123", VideoSdkDisplay.Status("Codec failed with error 123"));
                Assert.Equal("SlideLeft", TransitionKind.SlideLeft.ToString());
            });
            UnderCulture("en-US", () =>
            {
                Assert.Equal("Double arrow", ShapeKinds.Label(ShapeKind.DoubleArrow));
                Assert.Equal("Ungroup 3 Tracks", TimelineViewMath.UngroupLabel(3));
                Assert.Equal("Ripple", option.Label);
            });
        }

        [AvaloniaFact]
        public void TooltipSelectsARealLocalizedGifForEveryVideoTool()
        {
            var names = new[] { "video", "audio", "image", "text", "shape", "zoom", "speed",
                "cursor", "keyboard", "background", "voice", "obscure" };
            foreach (var culture in new[] { "ru-RU", "en-US" })
            {
                UnderCulture(culture, () =>
                {
                    foreach (var name in names)
                    {
                        var tip = new TrackTip { DemoName = name };
                        Assert.Equal(culture == "ru-RU" ? "/Assets/TrackTips/ru/track-" + name + ".gif"
                            : "/Assets/TrackTips/track-" + name + ".gif", tip.DemoSource.AbsolutePath);
                        Assert.True(AssetLoader.Exists(tip.DemoSource));
                    }
                });
            }
        }
    }
}
