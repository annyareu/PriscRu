using System;
using System.Globalization;
using System.IO;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Platform;
using Avalonia.Threading;
using Prisc.Localization;
using Prisc.UI.Controls;
using Prisc.UI.VideoEditor;
using SkiaSharp;
using Xunit;

namespace Prisc.Ui.Tests
{
    [Collection(HeadlessApp.Collection)]
    public class VisualLocalizationTests
    {
        [AvaloniaFact]
        public void ImageEditorDemonstrationsResolveReviewedAssetsInBothLocales()
        {
            var names = new[] { "arrow", "brush", "count", "ellipse", "filled", "highlighter", "line",
                "measure", "note", "obscure", "pan", "pen", "rectangle", "select", "text" };
            var previous = CultureInfo.CurrentUICulture;
            try
            {
                foreach (var culture in new[] { "ru-RU", "en-US" })
                {
                    CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
                    foreach (var name in names)
                    {
                        var tip = new ToolTipCard { ImageDemoName = name };
                        var suffix = culture == "ru-RU" && name is ("text" or "note") ? "_ru" : "";
                        Assert.Equal("/Assets/ToolTips/tool-" + name + suffix + ".gif", tip.DemoSource.AbsolutePath);
                        Assert.True(AssetLoader.Exists(tip.DemoSource), tip.DemoSource.ToString());
                    }
                }
                // Reassigning the ID is deterministic, and a missing demo does not leave old imagery.
                var card = new ToolTipCard { ImageDemoName = "text" };
                card.ImageDemoName = null;
                Assert.Null(card.DemoSource);
            }
            finally { CultureInfo.CurrentUICulture = previous; }
        }

        [AvaloniaFact]
        public void ExistingImageAndVideoCardsSwitchActualGifOnLanguageChange()
        {
            var before = Loc.CurrentUICulture.Name;
            var image = new ToolTipCard { ImageDemoName = "text" };
            var video = new TrackTip { DemoName = "text" };
            var window = new Window { Width = 500, Height = 400, Content = new StackPanel { Children = { image, video } } };
            window.Show();
            try
            {
                Loc.ApplyCulture("en-US");
                Dispatcher.UIThread.RunJobs();
                Assert.Equal("/Assets/ToolTips/tool-text.gif", image.DemoSource.AbsolutePath);
                Assert.Equal("/Assets/TrackTips/track-text.gif", video.DemoSource.AbsolutePath);
                Loc.ApplyCulture("ru-RU");
                Dispatcher.UIThread.RunJobs();
                Assert.Equal("/Assets/ToolTips/tool-text_ru.gif", image.DemoSource.AbsolutePath);
                Assert.Equal("/Assets/TrackTips/ru/track-text.gif", video.DemoSource.AbsolutePath);
                // Both cards are attached. The actual bitmap players have received the same
                // resource URIs rather than showing an earlier English bitmap.
                Assert.Equal(image.DemoSource, image.FindControl<AnimatedGifImage>("demo").Source);
                Assert.Equal(video.DemoSource, video.FindControl<AnimatedGifImage>("demo").Source);
            }
            finally
            {
                window.Close();
                Loc.ApplyCulture(before);
                Dispatcher.UIThread.RunJobs();
            }
        }

        [AvaloniaFact]
        public void EveryEmbeddedDemoGifDecodesAllFramesThroughThePlayerCodec()
        {
            var previous = CultureInfo.CurrentUICulture;
            var visited = new System.Collections.Generic.HashSet<Uri>();
            try
            {
                foreach (var culture in new[] { "ru-RU", "en-US" })
                {
                    CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
                    foreach (var name in new[] { "arrow", "brush", "count", "ellipse", "filled", "highlighter", "line",
                        "measure", "note", "obscure", "pan", "pen", "rectangle", "select", "text" })
                        Check(ToolTipCard.ImageDemoUri(name));
                    foreach (var name in new[] { "video", "audio", "image", "text", "shape", "zoom", "speed",
                        "cursor", "keyboard", "background", "voice", "obscure" })
                        Check(new TrackTip { DemoName = name }.DemoSource);
                }
            }
            finally { CultureInfo.CurrentUICulture = previous; }
            Assert.Equal(41, visited.Count);

            void Check(Uri uri)
            {
                if (!visited.Add(uri)) return;
                using var ms = new MemoryStream();
                using (var asset = AssetLoader.Open(uri)) asset.CopyTo(ms);
                ms.Position = 0;
                using var codec = SKCodec.Create(ms);
                Assert.NotNull(codec);
                Assert.Equal(504, codec.Info.Width);
                Assert.Equal(288, codec.Info.Height);
                Assert.True(codec.FrameCount > 1, uri.ToString());
                var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
                using var bitmap = new SKBitmap(info);
                for (int i = 0; i < codec.FrameCount; ++i)
                {
                    var result = codec.GetPixels(info, bitmap.GetPixels(), new SKCodecOptions(i, i - 1));
                    if (result != SKCodecResult.Success)
                        result = codec.GetPixels(info, bitmap.GetPixels(), new SKCodecOptions(i));
                    Assert.True(result == SKCodecResult.Success, $"{uri}: frame {i}: {result}");
                }
            }
        }
    }
}
