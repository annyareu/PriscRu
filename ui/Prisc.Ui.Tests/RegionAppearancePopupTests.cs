using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Prisc.Config;
using Prisc.Drawing;
using Prisc.Drawing.Graphics;
using Prisc.UI;
using SkiaSharp;
using Xunit;

namespace Prisc.Ui.Tests;

[Collection(HeadlessApp.Collection)]
public sealed class RegionAppearancePopupTests
{
    private sealed class Scene : IDisposable
    {
        internal readonly string Dir=Directory.CreateTempSubdirectory("PriscRegionStyle").FullName;
        internal readonly DrawingCanvas Canvas;
        internal readonly WrapPanel Fields=new(){HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Top};
        internal readonly Panel Overlay=new();
        internal readonly Window Win;
        internal readonly GraphicImage Img;
        internal string Path0, Path1;
        internal readonly EditorWindow.RegionAppearanceControls Picker;
        internal string Notice;internal Color Requested=Colors.LimeGreen;
        internal Scene(string real=null)
        {
            SettingsRoot.Current??=new SettingsRoot();Canvas=new DrawingCanvas{Tool=ToolType.ImageRegion};
            Path0=Path.Combine(Dir,real==null?"before.png":"before.jpg");
            Path1=Path.Combine(Dir,"after.png");
            if(real==null)
            {
                using var b=new SKBitmap(480,345,SKColorType.Bgra8888,SKAlphaType.Opaque);
                using var ctx=new SKCanvas(b);ctx.Clear(new SKColor(4,4,4));
                using var paint=new SKPaint{IsAntialias=true};using var type=SKTypeface.FromFile(Path.Combine(AppContext.BaseDirectory,"../../../../Prisc.Ui/Assets/Fonts/Inter/Inter-SemiBold.ttf"));
                using var font=new SKFont(type,18){Edging=SKFontEdging.Antialias};
                void Card(int x,int y,int w,int h,SKColor co,string label)
                {paint.Color=co;ctx.DrawRoundRect(new SKRect(x,y,x+w,y+h),12,12,paint);paint.Color=SKColors.White;
                    ctx.DrawText(label,x+15,y+30,SKTextAlign.Left,font,paint);}
                Card(160,55,250,70,new SKColor(30,145,240),"01 EXAMPLE 123");
                Card(227,136,183,48,new SKColor(30,145,240),"Second row");
                Card(65,205,290,70,new SKColor(42,42,42),"Reference caption");
                using var f=File.Create(Path0);using var encoded=b.Encode(SKEncodedImageFormat.Png,100);encoded.SaveTo(f);
            }else File.Copy(real,Path0);
            using(var src=SKBitmap.Decode(Path0))Img=new GraphicImage(Path0,new Rect(0,0,src.Width,src.Height),new PixelRect(0,0,src.Width,src.Height));
            Canvas.GraphicsList.Add(Img);Canvas.ToggleLocked(Img);
            var contents=new Panel();contents.Children.Add(Canvas);contents.Children.Add(Fields);contents.Children.Add(Overlay);
            Picker=new EditorWindow.RegionAppearanceControls(Canvas,Fields,Overlay,Fields,()=>Task.FromResult<Color?>(Requested),()=>Path1,e=>Notice=e);
            Win=new Window{Width=real==null?800:1400,Height=real==null?600:950,Content=contents};Win.Show();Pump();if(real!=null){Canvas.ZoomPanAuto();Pump();}
        }
        internal Point World(Point p)=>Canvas.TranslatePoint(p,Win).Value;
        internal void Drag(Point a,Point b){Win.MouseDown(World(a),MouseButton.Left);Win.MouseMove(World(b),RawInputModifiers.LeftMouseButton);Win.MouseUp(World(b),MouseButton.Left);Pump();Assert.True(Canvas.ImageRegionReady);}
        internal void Move(Point p){Win.MouseMove(World(p));Pump();}
        internal void Hit(Point p){Win.MouseDown(World(p),MouseButton.Left);Win.MouseUp(World(p),MouseButton.Left);Pump();}
        internal Button Btn(string name)=>Win.GetVisualDescendants().OfType<Button>().Single(x=>x.Name==name);
        internal void Click(string name)
        {
            var c=Btn(name);Assert.True(c.IsEffectivelyVisible,$"Hidden {name}");
            var pt=c.TranslatePoint(new Point(c.Bounds.Width/2,c.Bounds.Height/2),Win).Value;
            Assert.True(Win.InputHitTest(pt) is Visual v&&v.GetSelfAndVisualAncestors().Contains(c),$"Cannot reach {name} at {pt}");
            Win.MouseMove(pt);Win.MouseDown(pt,MouseButton.Left);Win.MouseUp(pt,MouseButton.Left);Pump();
        }
        internal static void Pump(){Dispatcher.UIThread.RunJobs();}
        public void Dispose(){Picker.Dispose();Win.Close();Directory.Delete(Dir,true);}
    }
    [AvaloniaFact]
    public void ActualGPopupSampleReusesLockedRasterAndOneUndo()
    {
        using var s=new Scene();var original=File.ReadAllBytes(s.Path0);
        s.Drag(new(143,40),new(424,195));s.Click("btnRegionBackground");Assert.True(s.Overlay.IsVisible);Assert.False(s.Fields.IsVisible);
        s.Move(new(300,259));
        Assert.DoesNotContain(s.Win.GetVisualDescendants().OfType<Button>(),b=>b.Name=="btnRegionSampleAndAlign");
        s.Hit(new(300,259));
        Assert.Null(s.Notice);Assert.False(s.Overlay.IsVisible);Assert.False(s.Canvas.ImageRegionReady);
        Assert.Same(s.Img,Assert.Single(s.Canvas.GraphicsList));Assert.True(s.Img.Locked);Assert.Equal(s.Path1,s.Img.BitmapFilePath);
        using var outp=SKBitmap.Decode(s.Path1);
        Assert.Equal(new SKColor(42,42,42),outp.GetPixel(170,91));
        Assert.Equal(new SKColor(42,42,42),outp.GetPixel(237,166));
        Assert.Equal(new SKColor(42,42,42),outp.GetPixel(398,164));
        Assert.Equal(new SKColor(4,4,4),outp.GetPixel(75,93));
        s.Canvas.Undo();Scene.Pump();Assert.Equal(s.Path0,s.Img.BitmapFilePath);
        s.Canvas.Redo();Scene.Pump();Assert.Equal(s.Path1,s.Img.BitmapFilePath);Assert.Equal(original,File.ReadAllBytes(s.Path0));
    }
    [AvaloniaFact]
    public void RealTextButtonOnlyChangesInkAndPreservesBodyPositions()
    {
        using var s=new Scene();s.Drag(new(143,40),new(424,195));s.Click("btnRegionTextColor");
        Assert.Null(s.Notice);using var o=SKBitmap.Decode(s.Path1);
        Assert.Equal(new SKColor(30,145,240),o.GetPixel(170,93));Assert.Equal(new SKColor(4,4,4),o.GetPixel(75,93));
        int green=0;for(int y=65;y<91;y++)for(int x=175;x<397;x++){var c=o.GetPixel(x,y);if(c.Green>180&&c.Blue<150)green++;}
        Assert.True(green>40,$"Recoloured ink: {green}");
    }
    [AvaloniaTheory][InlineData(false)][InlineData(true)]
    public void GenericTextFallbackRecoloursOnlyLettersDeclinesFlatButton(bool button)
    {
        var file=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".png");
        try{
            using(var pixels=new SKBitmap(280,150,SKColorType.Bgra8888,SKAlphaType.Opaque))
            {
                using var cr=new SKCanvas(pixels);cr.Clear(SKColors.White);
                using var pen=new SKPaint{Color=button?SKColors.Red:SKColors.Black,IsAntialias=true};
                if(button)cr.DrawRect(new SKRect(33,50,157,86),pen);
                else {
                    using var tf=SKTypeface.FromFile(Path.Combine(AppContext.BaseDirectory,"../../../../Prisc.Ui/Assets/Fonts/Inter/Inter-SemiBold.ttf"));
                    using var ft=new SKFont(tf,18){Edging=SKFontEdging.Antialias};cr.DrawText("Text 123",34,75,SKTextAlign.Left,ft,pen);
                }
                using var encoded=pixels.Encode(SKEncodedImageFormat.Png,100);using var f=File.Create(file);encoded.SaveTo(f);
            }
            using var s=new Scene(file);s.Drag(new(29,46),new(162,91));s.Click("btnRegionTextColor");
            if(button){Assert.Equal("RegionStyle_Uncertain",s.Notice);Assert.False(File.Exists(s.Path1));}
            else {
                Assert.Null(s.Notice);using var o=SKBitmap.Decode(s.Path1);
                Assert.Equal(SKColors.White,o.GetPixel(32,74));int hits=0;
                for(int y=52;y<82;y++)for(int x=34;x<137;x++){var c=o.GetPixel(x,y);if(c.Green>140 && c.Red<140 && c.Blue<140) hits++;}
                Assert.True(hits>30);
            }
        }finally{File.Delete(file);}
    }
    [AvaloniaFact]
    public void CancelAndStaleHeadingNeverCommit()
    {
        using var s=new Scene();s.Drag(new(143,40),new(424,195));s.Click("btnRegionBackground");s.Click("btnRegionSampleCancel");
        Assert.False(s.Overlay.IsVisible);Assert.True(s.Fields.IsVisible);Assert.False(File.Exists(s.Path1));
        s.Click("btnRegionBackground");Assert.True(s.Picker.CancelIfActive());Assert.False(File.Exists(s.Path1));
    }
    [AvaloniaFact]
    public void LiveRegionLabelsFollowCurrentLanguage()
    {
        var before=Prisc.Localization.Loc.CurrentUICulture.Name;
        try
        {
            Prisc.Localization.Loc.ApplyCulture("ru-RU");
            using var s=new Scene();
            Prisc.Localization.Loc.ApplyCulture("en-US");Scene.Pump();
            Assert.Equal("Background…",s.Btn("btnRegionBackground").Content);
            Assert.Equal("Text colour…",s.Btn("btnRegionTextColor").Content);
            Prisc.Localization.Loc.ApplyCulture("ru-RU");Scene.Pump();
            Assert.Equal("Фон…",s.Btn("btnRegionBackground").Content);
            Assert.Equal("Цвет текста…",s.Btn("btnRegionTextColor").Content);
        }
        finally {Prisc.Localization.Loc.ApplyCulture(before);}
    }
    [AvaloniaFact]
    public void ActualEditorKeepsLineFieldAndRegionCommandsInTheirOwnMenus()
    {
        var old=SettingsRoot.Current;
        var oldCulture=System.Globalization.CultureInfo.CurrentUICulture;
        System.Globalization.CultureInfo.CurrentUICulture=System.Globalization.CultureInfo.GetCultureInfo("ru-RU");
        SettingsRoot.Current=new SettingsRoot();
        PriscRuAcceptanceLocalizationTests.IncludeApplicationResources();
        foreach(var name in new[]{"ToolButton","CompactDropDown","ThemedDropDown"})
        {
            var uri=new Uri("avares://Prisc.Ui/Controls/"+name+".axaml");
            Application.Current.Resources.MergedDictionaries.Add(
                new Avalonia.Markup.Xaml.Styling.ResourceInclude(uri){Source=uri});
        }
        var dir=Directory.CreateTempSubdirectory("prisc-merged-line-color-");
        using var session=new SessionInfo(Path.Combine(dir.FullName,"session.json"));
        EditorWindow window=null;
        try
        {
            window=new EditorWindow(session){Width=1200,Height=900};
            window.Show();Scene.Pump();
            var canvas=window.FindControl<DrawingCanvas>("drawingCanvas");
            var popup=window.FindControl<Border>("imageRegionActions");
            var group=window.FindControl<WrapPanel>("regionAppearanceField");
            var children=Assert.IsType<WrapPanel>(popup.Child).Children;
            Assert.Equal(2,children.IndexOf(group));
            Assert.Equal("btnRegionCopy",children[0].Name);
            Assert.Equal("btnRegionCut",children[1].Name);
            Assert.Equal("regionAutoFill",children[3].Name);
            Assert.Equal(new[]{"Фон…","Цвет текста…"},group.Children.OfType<Button>().Select(b=>b.Content.ToString()).ToArray());
            canvas.Tool=ToolType.Line;Scene.Pump();
            var picker=Assert.Single(window.GetVisualDescendants().OfType<Prisc.UI.Controls.ThemedDropDown>(),p=>p.Name=="LineModePicker");
            Assert.True(picker.IsEffectivelyVisible);Assert.False(popup.IsEffectivelyVisible);
            picker.SelectedItem=picker.ItemsSource.Cast<object>().Last();Scene.Pump();
            canvas.Tool=ToolType.ImageRegion;Scene.Pump();
            Assert.False(picker.IsEffectivelyVisible);Assert.True(canvas.UseContinuousLine);
            canvas.GraphicsList.Add(new GraphicFilledRectangle(Colors.White,new Rect(0,0,500,340)){Locked=true});
            canvas.ZoomPanAuto();Scene.Pump();
            // DrawingCanvas itself owns the render transform; TranslatePoint includes zoom and pan.
            Point ToWindow(Point pt)=>canvas.TranslatePoint(pt,window).Value;
            var startPoint=ToWindow(new Point(120,130));var endPoint=ToWindow(new Point(280,230));
            window.MouseMove(startPoint);window.MouseDown(startPoint,MouseButton.Left);window.MouseMove(endPoint,RawInputModifiers.LeftMouseButton);window.MouseUp(endPoint,MouseButton.Left);Scene.Pump();
            Assert.True(canvas.ImageRegionReady);
            Assert.True(popup.IsEffectivelyVisible);
            var proof=Environment.GetEnvironmentVariable("PRISC_REGION_MENU_PROOF");
            if(!string.IsNullOrEmpty(proof))
            {
                AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);Scene.Pump();
                using var frame=window.CaptureRenderedFrame();
                if(frame!=null)frame.Save(proof,Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            }
            canvas.Tool=ToolType.Line;Scene.Pump();
            Assert.False(popup.IsEffectivelyVisible);Assert.True(picker.IsEffectivelyVisible);
            Assert.Equal(Prisc.Localization.EditorText.T("Extra_LineModePolyline"),picker.SelectedItem.ToString());
        } finally {window?.Close();SettingsRoot.Current=old;System.Globalization.CultureInfo.CurrentUICulture=oldCulture;dir.Delete(true);}
    }

    [AvaloniaFact]
    public void CoveredSourcePreventsMutationAndDiskWrite()
    {
        using var s=new Scene();s.Canvas.GraphicsList.Add(new GraphicFilledRectangle(Colors.Red,new Rect(180,90,8,8)));
        s.Drag(new(143,40),new(424,195));s.Click("btnRegionBackground");
        Assert.Equal("RegionStyle_Protected",s.Notice);Assert.False(File.Exists(s.Path1));Assert.Equal(s.Path0,s.Img.BitmapFilePath);
    }
}
