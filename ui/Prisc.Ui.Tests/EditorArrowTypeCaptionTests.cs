using System;
using System.Globalization;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Prisc.Config;
using Prisc.Drawing;
using Prisc.Drawing.Graphics;
using Prisc.Localization;
using Prisc.UI;
using Prisc.UI.Controls;
using Xunit;

namespace Prisc.Ui.Tests;

[Collection(HeadlessApp.Collection)]
public class EditorArrowTypeCaptionTests
{
    [AvaloniaTheory] [InlineData("ru","Вид","Вид стрелки","Обычная стрелка")] [InlineData("en","Arrow type","Arrow type","Standard arrow")]
    public void OnlyTheArrowTypeCaptionInTheImageEditorIsShortened(string language, string caption, string settingsCaption, string firstOption)
    {
        var old = CultureInfo.CurrentUICulture;
        var oldSettings = SettingsRoot.Current;
        SettingsRoot.Current = new SettingsRoot();
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
            PriscRuAcceptanceLocalizationTests.IncludeApplicationResources();
            var canvas = new DrawingCanvas { Tool=ToolType.Arrow };
            var definitions=ToolStyleFields.All.ToArray();
            int idx=Array.FindIndex(definitions,f=>f.Skill==Skill.ArrowHead);
            var row=EditorWindow.BuildPropertyBarFields(canvas,SettingsRoot.Current.Editor,(_,_,_)=>{}).ElementAt(idx);
            Assert.Equal(caption,Assert.Single(row.Children.OfType<TextBlock>()).Text);
            Assert.Equal(settingsCaption,Loc.Translate(definitions[idx].Label)); // settings still uses the full caption
            var picker=Assert.Single(row.Children.OfType<ThemedDropDown>());
            Assert.Equal(new[]{ArrowHeadStyle.Tapered,ArrowHeadStyle.Open,ArrowHeadStyle.DoubleEnded,ArrowHeadStyle.StraightFilled},
                picker.ItemsSource.Cast<ArrowHeadStyle>().ToArray());
            Assert.Equal(firstOption, CompactDropDown.DropdownDisplay(ArrowHeadStyle.Tapered));
        }
        finally { CultureInfo.CurrentUICulture = old; SettingsRoot.Current = oldSettings; }
    }
}
