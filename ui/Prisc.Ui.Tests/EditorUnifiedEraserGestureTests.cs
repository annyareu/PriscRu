using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using BindingFlags = System.Reflection.BindingFlags;
using Avalonia.Threading;
using Prisc.Config;
using Prisc.Drawing;
using Prisc.Drawing.Graphics;
using Prisc.UI;
using SkiaSharp;
using Xunit;

namespace Prisc.Ui.Tests;

[Collection(HeadlessApp.Collection)]
public sealed class EditorUnifiedEraserGestureTests
{
    [AvaloniaTheory] [InlineData(true,false)] [InlineData(false,false)] [InlineData(false,true)]
    public void ActualEditorWindowIgnoresOldModes_RoutedKeyboardFromOriginalToBothOverlays(bool oldWhole,bool oldAll)
    {
        PriscRuAcceptanceLocalizationTests.IncludeApplicationResources();
        var old=SettingsRoot.Current;SettingsRoot.Current=new SettingsRoot();
        var settings=SettingsRoot.Current.Editor;
        settings.EraserWholeObjects=oldWhole;settings.EraserAllOverlays=oldAll;
        settings.EraserWidth=1;settings.EraserSquare=true;settings.KeyboardStrokeStep=10;
        var dir=Directory.CreateTempSubdirectory("prisc-editor-eraser");
        using var session=new SessionInfo(Path.Combine(dir.FullName,"session.json"));
        EditorWindow window=null;
        try {
            window=new EditorWindow(session);window.Show();Dispatcher.UIThread.RunJobs();
            var canvas=window.FindControl<DrawingCanvas>("drawingCanvas");
            Assert.True(canvas.EditorUsesAllOverlayEraser);Assert.False(canvas.IsOverlayMode);
            // Tests use the actual editor input surface, not a call to the erasure geometry.
            var file=Path.Combine(dir.FullName,"original.png");
            using(var bmp=new SKBitmap(200,140)){
                bmp.Erase(SKColors.White);
                using var data=bmp.Encode(SKEncodedImageFormat.Png,100);File.WriteAllBytes(file,data.ToArray());
            }
            var original=new GraphicImage(file,new Rect(0,0,200,140),default);

            var first=new GraphicFilledRectangle(Colors.Red,new Rect(40,40,120,60)){DropShadowEffect=false};
            var second=new GraphicFilledRectangle(Colors.Blue,new Rect(42,50,100,35)){DropShadowEffect=false};
            canvas.AddGraphics(new GraphicBase[]{original,first,second});canvas.ApplyOriginalImageLock(original,false);
            var before=File.ReadAllBytes(file);
            canvas.ContentScale=window.RenderScaling;canvas.ContentOffset=default;
            canvas.Tool=ToolType.Eraser;
            canvas.SelectAll();canvas.SetPanelSelection(first,false);Assert.Equal(0,canvas.SelectedCount);
            // The ordinary UI suite intentionally uses the fake renderer. Inspect the routed
            // gesture state here; true alpha and one-pixel output are checked separately in Drawing
            // and by a real-Skia headless EditorWindow probe.
            var indicator=typeof(DrawingCanvas).GetProperty("KeyboardStrokeIndicator",BindingFlags.Instance|BindingFlags.NonPublic);
            Assert.NotNull(indicator);
            var source=canvas.Children[0];var pointer=new Pointer(19,PointerType.Mouse,true);
            var start=original.UnrotatedBounds.TopLeft+new Vector(80,20);Point Root(Point p)=>canvas.TranslatePoint(p,window)!.Value;
            source.RaiseEvent(new PointerPressedEventArgs(source,pointer,window,Root(start),0,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.LeftButtonPressed),0,1));
            Assert.True(canvas.IsToolDragActive);
            void Step() {
                window.KeyPress(Key.Down,RawInputModifiers.Shift,PhysicalKey.ArrowDown,"");
                window.KeyRelease(Key.Down,RawInputModifiers.Shift,PhysicalKey.ArrowDown,"");
            }
            for(int i=0;i<8;i++) {
                Step();
                var tip=Assert.IsType<Point>(indicator.GetValue(canvas));
                Assert.Equal(start.X,tip.X,5);Assert.Equal(start.Y+10*(i+1),tip.Y,5);
            }
            source.RaiseEvent(new PointerReleasedEventArgs(source,pointer,window,Root(start),80,
                new PointerPointProperties(0,PointerUpdateKind.LeftButtonReleased),KeyModifiers.Shift,MouseButton.Left));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(ToolType.Eraser,canvas.Tool);Assert.Equal(0,canvas.SelectedCount);
            Assert.Equal(3,canvas.GraphicsList.Count);
            Assert.Equal(before,File.ReadAllBytes(file));Assert.False(original.Locked);
            Assert.False(canvas.IsToolDragActive);Assert.Null(indicator.GetValue(canvas));
            Assert.Equal(oldWhole,settings.EraserWholeObjects);Assert.Equal(oldAll,settings.EraserAllOverlays);
        }finally{window?.Close();SettingsRoot.Current=old;dir.Delete(true);}
    }
}
