using System;
using System.Globalization;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Prisc.Config;
using Prisc.Drawing;
using Prisc.Localization;
using Prisc.UI;
using Prisc.UI.Controls;
using Xunit;

namespace Prisc.Ui.Tests;

[Collection(HeadlessApp.Collection)]
public class ImagePresentationFieldsTests
{
    [AvaloniaTheory]
    [InlineData("ru","Поворачивает выбранный объект.","Скругляет углы выбранного объекта.","Оформление…","Обводка","Свечение")]
    [InlineData("en","Rotates the selected object.","Rounds the corners of the selected object.","Frame…","Border","Glow")]
    public void ImageControls_InOrder_TipsAndSingleCompactMenu(string language,string angleTip,string radiusTip,string menu,string border,string glow)
    {
        var old=CultureInfo.CurrentUICulture; var oldSettings=SettingsRoot.Current;
        SettingsRoot.Current=new SettingsRoot();
        try
        {
            CultureInfo.CurrentUICulture=CultureInfo.GetCultureInfo(language);
            PriscRuAcceptanceLocalizationTests.IncludeApplicationResources();
            var defs=ToolStyleFields.All.ToArray();
            Assert.Equal(new[]{Skill.Angle,Skill.Radius,Skill.ImageOpacity,Skill.ImageFrame},
                defs.Select(f=>f.Skill).Where(s=>s is Skill.Angle or Skill.Radius or Skill.ImageOpacity or Skill.ImageFrame).ToArray());
            var canvas=new DrawingCanvas{Tool=ToolType.Pointer};
            var rows=EditorWindow.BuildPropertyBarFields(canvas,SettingsRoot.Current.Editor,(_,_,_)=>{}).ToArray();
            StackPanel Row(Skill skill)=>rows[Array.FindIndex(defs,f=>f.Skill==skill)];
            Assert.Equal(angleTip,ToolTip.GetTip(Assert.Single(Row(Skill.Angle).Children.OfType<ThemedSpinner>())));
            Assert.Equal(radiusTip,ToolTip.GetTip(Assert.Single(Row(Skill.Radius).Children.OfType<ThemedSpinner>())));
            var button=Assert.Single(Row(Skill.ImageFrame).Children.OfType<Button>());
            Assert.Equal(menu,button.Content);
            var contents=Assert.IsType<StackPanel>(Assert.IsType<Flyout>(button.Flyout).Content);
            Assert.Equal(new[]{border,glow},contents.Children.OfType<StackPanel>().Select(p=>p.Children.OfType<TextBlock>().Single().Text).ToArray());
            Assert.DoesNotContain(Skill.ImageFrame,Enum.GetValues<ToolType>().Select(t=>DrawingCanvas.GetToolSettingSkills(t)&Skill.ImageFrame));
        }
        finally {CultureInfo.CurrentUICulture=old; SettingsRoot.Current=oldSettings;}
    }
}
