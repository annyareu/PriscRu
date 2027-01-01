using System;
using System.IO;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Avalonia.Threading;
using Prisc.Config;
using Prisc.Drawing;
using Prisc.Drawing.Graphics;
using Prisc.Localization;
using Prisc.UI;
using Prisc.UI.Controls;
using Xunit;

namespace Prisc.Ui.Tests;
[Collection(HeadlessApp.Collection)]
public sealed class LineModeFieldTests
{
    [AvaloniaTheory]
    [InlineData(true)] [InlineData(false)]
    public void ActualLineModeSelectorWorksInBothThemesAndOnlyForLine(bool modern)
    {
        var prior=SettingsRoot.Current; SettingsRoot.Current=new SettingsRoot();
        PriscRuAcceptanceLocalizationTests.IncludeApplicationResources();
        foreach(var name in new[]{"CompactDropDown","ThemedDropDown"})
        {
            var uri=new System.Uri("avares://Prisc.Ui/Controls/"+name+".axaml");
            Application.Current.Resources.MergedDictionaries.Add(
                new Avalonia.Markup.Xaml.Styling.ResourceInclude(uri){Source=uri});
        }
        var editor=SettingsRoot.Current.Editor;
        var canvas=new DrawingCanvas{Tool=ToolType.Line};
        int saved=0;
        var row=EditorWindow.BuildLineModeField(canvas,editor,()=>saved++,out var refresh);
        var picker=row.Children.OfType<ThemedDropDown>().Single();
        picker.IsModern=modern;
        var panel=new StackPanel(); panel.Children.Add(row);panel.Children.Add(canvas);
        var window=new Window{Width=600,Height=400,Content=panel};
        try {
            window.Show();Dispatcher.UIThread.RunJobs();
            Assert.True(row.IsVisible);
            Assert.False(editor.UseContinuousLine);Assert.False(canvas.UseContinuousLine);
            Assert.Equal(EditorText.T("Extra_LineModeSegment"),picker.SelectedItem.ToString());
            picker.SelectedItem=picker.ItemsSource.Cast<object>().Last();Dispatcher.UIThread.RunJobs();
            Assert.True(editor.UseContinuousLine);Assert.True(canvas.UseContinuousLine);Assert.Equal(1,saved);
            canvas.Tool=ToolType.Pen;Assert.False(row.IsVisible);
            canvas.Tool=ToolType.Line;Assert.True(row.IsVisible);
            Assert.Equal(EditorText.T("Extra_LineModePolyline"),picker.SelectedItem.ToString());
            editor.UseContinuousLine=false;canvas.UseContinuousLine=false;refresh();
            Assert.Equal(EditorText.T("Extra_LineModeSegment"),picker.SelectedItem.ToString());
            Assert.Equal(1,saved);
        } finally {window.Close();SettingsRoot.Current=prior;}
    }

    [AvaloniaFact]
    public void ActualEditorToolbarPickerAndEnterRouteCreatesOnePolyline()
    {
        var old=SettingsRoot.Current;
        var oldCulture=CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture=CultureInfo.GetCultureInfo("ru-RU");
        SettingsRoot.Current=new SettingsRoot();
        PriscRuAcceptanceLocalizationTests.IncludeApplicationResources();
        foreach(var name in new[]{"ToolButton","CompactDropDown","ThemedDropDown"})
        {
            var uri=new Uri("avares://Prisc.Ui/Controls/"+name+".axaml");
            Application.Current.Resources.MergedDictionaries.Add(
                new Avalonia.Markup.Xaml.Styling.ResourceInclude(uri){Source=uri});
        }
        var dir=Directory.CreateTempSubdirectory("prisc-line-mode-");
        using var session=new SessionInfo(Path.Combine(dir.FullName,"session.json"));
        EditorWindow window=null;
        void Pump() {Dispatcher.UIThread.RunJobs();AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);Dispatcher.UIThread.RunJobs();}
        try {
            window=new EditorWindow(session){Width=1200,Height=900};
            window.Show();Pump();
            var canvas=window.FindControl<DrawingCanvas>("drawingCanvas")!;
            var line=window.GetVisualDescendants().OfType<ToolButton>().Single(b=>Equals(b.CommandParameter,ToolType.Line.ToString()));
            var center=line.TranslatePoint(new Point(line.Bounds.Width/2,line.Bounds.Height/2),window)!.Value;
            window.MouseMove(center);window.MouseDown(center,MouseButton.Left);window.MouseUp(center,MouseButton.Left);Pump();
            Assert.Equal(ToolType.Line,canvas.Tool);
            var picker=Assert.Single(window.GetVisualDescendants().OfType<ThemedDropDown>(),p=>p.Name=="LineModePicker");
            Assert.True(picker.IsEffectivelyVisible);
            Assert.Equal(EditorText.T("Extra_LineModeSegment"),picker.SelectedItem.ToString());
            picker.SelectedItem=picker.ItemsSource.Cast<object>().Last();Pump();
            Assert.True(canvas.UseContinuousLine);
            Assert.True(SettingsRoot.Current.Editor.UseContinuousLine);
            // The real editor's key tunnel must route Enter, not to the dropdown or Save.
            Assert.True(canvas.Focus());
            var p0 = new Point(400,350);
            var p1 = new Point(540,370);
            var preview = new Point(600,485);
            window.MouseMove(p0);window.MouseDown(p0,MouseButton.Left);window.MouseUp(p0,MouseButton.Left);Pump();
            window.MouseMove(p1);window.MouseDown(p1,MouseButton.Left);window.MouseUp(p1,MouseButton.Left);Pump();
            window.MouseMove(preview);Pump();
            Assert.Empty(canvas.GraphicsList.OfType<GraphicPolyline>());
            window.KeyPress(Key.Enter,RawInputModifiers.None,PhysicalKey.Enter,null);
            window.KeyRelease(Key.Enter,RawInputModifiers.None,PhysicalKey.Enter,null);Pump();
            var graphic=Assert.Single(canvas.GraphicsList.OfType<GraphicPolyline>());
            Assert.Equal(2,graphic.Vertices.Length);
            Assert.False(graphic.Closed);
            var proofDir=Environment.GetEnvironmentVariable("PRISC_LINE_PROOF_DIR");
            if (!string.IsNullOrEmpty(proofDir))
            {
                using var frame=window.CaptureRenderedFrame();
                if (frame!=null) frame.Save(Path.Combine(proofDir,"06-actual-editor.png"),PngBitmapEncoderOptions.Default);
            }
            canvas.Tool=ToolType.Arrow;Pump();Assert.False(picker.IsEffectivelyVisible);
        } finally {
            window?.Close(); Pump(); session.Dispose();
            SettingsRoot.Current=old; CultureInfo.CurrentUICulture=oldCulture;
            // Atomic saves / filesystem notifications can finish just after Close on Linux.
            // Recheck the disposable fixture directory; never hide a persistent cleanup error.
            for (var attempt=0;attempt<10;attempt++)
                try {if (Directory.Exists(dir.FullName)) Directory.Delete(dir.FullName,true); break;}
                catch (IOException) when (attempt<9) {System.Threading.Thread.Sleep(30);}
        }
    }
}
