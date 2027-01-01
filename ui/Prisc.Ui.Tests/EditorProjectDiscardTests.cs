using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Prisc.Config;
using Prisc.Drawing;
using Prisc.Drawing.Graphics;
using Prisc.UI;
using Prisc.UI.Dialogs;
using Xunit;

namespace Prisc.Ui.Tests;

[Collection(HeadlessApp.Collection)]
public class EditorProjectDiscardTests
{
    private static void Pump() => Dispatcher.UIThread.RunJobs();
    // Headless does not synthesize OS activation transitions for unrelated top-levels.
    private static void PlatformActivation(Window w,bool active) =>
        typeof(WindowBase).GetMethod(active ? "HandleActivated" : "HandleDeactivated",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(w,null);
    private sealed class Fixture : IDisposable
    {
        private readonly SettingsRoot _old = SettingsRoot.Current;
        public readonly DirectoryInfo Temp = Directory.CreateTempSubdirectory("prisc-editor-discard-");
        public readonly SessionManager Manager;
        public readonly SessionInfo Target, Other;
        public readonly EditorWindow Window;
        public readonly string Folder, Imported, Exported;
        public readonly DrawingCanvas Canvas;
        public bool CommandForeground = true;
        public Fixture(bool useHeadlessForeground = true, bool realCapture = false)
        {
            PriscRuAcceptanceLocalizationTests.IncludeApplicationResources();
            SettingsRoot.Current = new SettingsRoot();
            Manager = new SessionManager(Temp.CreateSubdirectory("sessions").FullName);
            Other = Manager.CreateSessionInDirectory(Directory.CreateDirectory(Path.Combine(Manager.SessionRoot,"sibling")).FullName);
            Folder = Directory.CreateDirectory(Path.Combine(Manager.SessionRoot, "selected")).FullName;
            Target = Manager.CreateSessionInDirectory(Folder);
            Target.Name = "active screenshot";
            Exported = Path.Combine(Temp.FullName,"preserve-export.png");
            Imported = Path.Combine(Temp.FullName,"preserve-source.png");
            if (realCapture) {
                using var raster = new SkiaSharp.SKBitmap(48, 36);
                raster.Erase(SkiaSharp.SKColors.White);
                raster.SetPixel(4, 9, SkiaSharp.SKColors.Blue);
                using var image = SkiaSharp.SKImage.FromBitmap(raster);
                using var encoded = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
                var pixels = encoded.ToArray();
                var capture = Path.Combine(Folder,"desktop.png");
                File.WriteAllBytes(capture,pixels);
                File.WriteAllBytes(Imported,pixels);
                File.WriteAllBytes(Exported,pixels);
                Target.DesktopImgPath = capture;
                Target.InitialFilePath = Imported;
                Target.CroppedRect = new Prisc.PlatformUtil.ScreenRect(0,0,48,36);
            } else {
                File.WriteAllText(Exported,"export"); File.WriteAllText(Imported,"source");
            }
            Target.RecordSave(Exported); Other.RecordSave(Exported);
            Window = new EditorWindow(Target, Manager, useHeadlessForeground ? () => CommandForeground : null);
            Window.Show(); Window.Activate(); Pump();
            Canvas = Window.FindControl<DrawingCanvas>("drawingCanvas");
            Assert.True(Canvas.Focus());
        }
        public void PressDelete() {
            PlatformActivation(Window,true);
            if (Window.FocusManager?.GetFocusedElement() is not TextBox) Canvas.Focus();
            Window.KeyPress(Key.Delete, RawInputModifiers.Shift, PhysicalKey.Delete, null);
            if (Window.IsActive) Window.KeyRelease(Key.Delete, RawInputModifiers.Shift, PhysicalKey.Delete, null);
            Pump();
        }
        public MessageDialog Prompt => Assert.Single(Window.OwnedWindows.OfType<MessageDialog>());
        public static void Answer(Window prompt, bool yes) {
            var key = yes ? Key.Enter : Key.Escape; var physical = yes ? PhysicalKey.Enter : PhysicalKey.Escape;
            prompt.KeyPress(key, RawInputModifiers.None, physical, null);
            if (prompt.IsVisible) prompt.KeyRelease(key, RawInputModifiers.None, physical, null);
            Pump();
        }
        public void Dispose() {
            foreach (var child in Window.OwnedWindows.ToArray()) child.Close();
            Window.Close(); Manager.Dispose();
            foreach (var item in Manager.Sessions.ToArray()) item.Dispose();
            Pump(); SettingsRoot.Current = _old; Temp.Delete(true);
        }
    }

    [AvaloniaFact]
    public void ShiftDelete_Enter_ClosesCurrentEditorAndDeletesItsProjectOnly()
    {
        using var f = new Fixture();
        // User-selected external import/export paths are metadata and never deletion targets.
        f.Target.InitialFilePath = f.Imported;
        f.PressDelete(); Assert.True(f.Window.IsVisible); Assert.True(Directory.Exists(f.Folder));
        Fixture.Answer(f.Prompt, true);
        Assert.False(f.Window.IsVisible); Assert.False(Directory.Exists(f.Folder));
        Assert.DoesNotContain(f.Target, f.Manager.Sessions); Assert.Null(f.Manager.LastCreated);
        Assert.Same(f.Other, Assert.Single(f.Manager.Sessions)); Assert.True(File.Exists(f.Other.FilePath));
        Assert.Equal("source", File.ReadAllText(f.Imported)); Assert.Equal("export", File.ReadAllText(f.Exported));
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(f.Manager.SessionRoot,".discarded")));
    }

    [AvaloniaFact]
    public void Escape_And_CloseVeto_LeaveTheOriginalEditorAndProjectUsable()
    {
        using var f = new Fixture();
        f.PressDelete(); Fixture.Answer(f.Prompt,false);
        Assert.True(f.Window.IsVisible); Assert.Contains(f.Target,f.Manager.Sessions);
        void Veto(object sender, WindowClosingEventArgs e) => e.Cancel = true;
        f.Window.Closing += Veto;
        f.PressDelete(); Fixture.Answer(f.Prompt,true);
        Assert.True(f.Window.IsVisible); Assert.Same(f.Target,f.Window.Session);
        Assert.True(File.Exists(f.Target.FilePath)); Assert.NotNull(f.Target.OpenEditor);
        f.Window.Closing -= Veto;
        f.PressDelete(); Fixture.Answer(f.Prompt,true); Assert.False(f.Window.IsVisible);
    }

    [AvaloniaFact]
    public void FocusedText_UnmodifiedDelete_AndBackgroundEventsNeverOpenProjectPrompt()
    {
        using var f = new Fixture();
        var box = new TextBox { Text = "abcdef" };
        // Pivot focus in this actual editor, preserving the canvas, then deliver native text input.
        var overlay = new StackPanel();
        f.Canvas.Children.Add(overlay); overlay.Children.Add(box);
        Assert.True(box.Focus()); box.SelectionStart=1; box.SelectionEnd=4;
        f.PressDelete();
        Assert.Empty(f.Window.OwnedWindows); Assert.True(File.Exists(f.Target.FilePath));
        Assert.True(f.Canvas.Focus());
        f.Window.KeyPress(Key.Delete,0,PhysicalKey.Delete,null); f.Window.KeyRelease(Key.Delete,0,PhysicalKey.Delete,null);
        Assert.Empty(f.Window.OwnedWindows);
        var other = new Window(); other.Show(); other.Activate(); PlatformActivation(f.Window,false); Pump();
        try {
            Assert.False(f.Window.IsActive);
            f.Canvas.RaiseEvent(new KeyEventArgs { RoutedEvent=InputElement.KeyDownEvent, Key=Key.Delete, KeyModifiers=KeyModifiers.Shift });
            Assert.Empty(f.Window.OwnedWindows); Assert.True(File.Exists(f.Target.FilePath));
        } finally { other.Close(); }
    }

    [AvaloniaFact]
    public void VisibleAndActiveButNoForegroundPermission_ConsumesTheLocalDiscardChord()
    {
        using var f = new Fixture();
        f.CommandForeground = false;
        PlatformActivation(f.Window,true);
        Assert.True(f.Window.IsVisible); Assert.True(f.Window.IsActive);
        f.PressDelete();
        Assert.Empty(f.Window.OwnedWindows); Assert.True(File.Exists(f.Target.FilePath));
        f.CommandForeground = true;
        f.PressDelete(); Fixture.Answer(f.Prompt,false);
        Assert.True(f.Window.IsVisible);
    }

    [AvaloniaFact]
    public void NativeForegroundGateDoesNotTreatHeadlessActivationAsOSPermission()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS(), "the native HWND/window foreground gate runs on Windows/macOS");
        using var f = new Fixture(useHeadlessForeground: false);
        PlatformActivation(f.Window,true);
        Assert.True(f.Window.IsActive);
        Assert.False(Prisc.UI.Helpers.WindowNativeExtensions.IsForeground(f.Window));
        f.Canvas.AddGraphics([new GraphicRectangle(Avalonia.Media.Colors.Green, 2, new Rect(10,10,50,24))]);
        f.Canvas.SelectAll(); Pump(); Assert.True(Assert.Single(f.Canvas.GraphicsList).IsSelected);
        f.Window.KeyPress(Key.Delete,0,PhysicalKey.Delete,null); f.Window.KeyRelease(Key.Delete,0,PhysicalKey.Delete,null);
        Assert.Single(f.Canvas.GraphicsList); // a logically active headless editor lacks native permission
        f.PressDelete(); Assert.Empty(f.Window.OwnedWindows);
        Assert.True(File.Exists(f.Target.FilePath));
    }

    [AvaloniaFact]
    public void BusyAfterPrompt_AndStagingFailure_KeepEditorAndFiles()
    {
        using var f = new Fixture();
        f.PressDelete(); f.Target.ActiveUpload = new ActiveUpload("test upload",f.Target); Fixture.Answer(f.Prompt,true);
        Assert.True(f.Window.IsVisible); Assert.True(File.Exists(f.Target.FilePath));
        Fixture.Answer(f.Prompt,true); f.Target.ActiveUpload = null;
        File.WriteAllText(Path.Combine(f.Manager.SessionRoot,".discarded"),"collision");
        f.PressDelete(); Fixture.Answer(f.Prompt,true);
        Assert.True(f.Window.IsVisible); Assert.Contains(f.Target,f.Manager.Sessions);
        Assert.True(File.Exists(f.Target.FilePath)); Assert.NotNull(f.Target.OpenEditor);
        Fixture.Answer(f.Prompt,true);
    }

    [AvaloniaFact]
    public void PlainDeleteAndCtrlZStillEditOnlyTheSelectedShape()
    {
        using var f = new Fixture();
        var first = new GraphicRectangle(Avalonia.Media.Colors.Green, 2, new Rect(10,10,50,24));
        var second = new GraphicRectangle(Avalonia.Media.Colors.Blue, 2, new Rect(80,10,50,24));
        f.Canvas.AddGraphics([first,second]);
        f.Canvas.SetPanelSelection(first,false); Pump();
        Assert.Equal(2,f.Canvas.GraphicsList.Count);
        Assert.True(first.IsSelected); Assert.False(second.IsSelected);
        // Headless windows on Windows and macOS have no native foreground HWND/window.
        // Our local adapter permits ordinary editor commands only when the owner is active;
        // an explicitly denied foreground must still suppress plain object deletion.
        PlatformActivation(f.Window,true);
        Assert.True(f.Window.IsVisible); Assert.True(f.Window.IsActive); Assert.True(f.Canvas.Focus());
        f.CommandForeground = false;
        f.Window.KeyPress(Key.Delete,0,PhysicalKey.Delete,null); f.Window.KeyRelease(Key.Delete,0,PhysicalKey.Delete,null);
        Assert.Equal(2,f.Canvas.GraphicsList.Count);
        Assert.Empty(f.Window.OwnedWindows);
        f.CommandForeground = true;
        f.Window.KeyPress(Key.Delete,0,PhysicalKey.Delete,null); f.Window.KeyRelease(Key.Delete,0,PhysicalKey.Delete,null);
        Assert.Equal(second.Id,Assert.Single(f.Canvas.GraphicsList).Id); Assert.Empty(f.Window.OwnedWindows);
        f.Window.KeyPress(Key.Z,RawInputModifiers.Control,PhysicalKey.Z,"z");
        f.Window.KeyRelease(Key.Z,RawInputModifiers.Control,PhysicalKey.Z,"z"); Pump();
        Assert.Equal(new[]{first.Id,second.Id}.Order().ToArray(),
            f.Canvas.GraphicsList.Select(g => g.Id).Order().ToArray());
        Assert.Same(f.Target,f.Window.Session);
        Assert.True(File.Exists(f.Target.FilePath));
    }

    [AvaloniaFact]
    public async System.Threading.Tasks.Task ProjectTrashOnRealScreenshot_RemovesItsRecentRowAndEditsAndPreservesExternalPngs()
    {
        using var f = new Fixture(realCapture: true);
        Assert.IsType<GraphicImage>(Assert.Single(f.Canvas.GraphicsList));
        f.Canvas.AddGraphics([new GraphicRectangle(Avalonia.Media.Colors.Green, 2, new Rect(10,10,20,16))]);
        Assert.Equal(2, f.Canvas.GraphicsList.Count);
        f.Canvas.FlushPendingState();
        var graphicsPath = Path.Combine(f.Folder,"graphics.json");
        await Eventually(() => File.Exists(graphicsPath) && new FileInfo(graphicsPath).Length > 0);
        var source = File.ReadAllBytes(f.Imported);
        var exported = File.ReadAllBytes(f.Exported);
        using (var png = SkiaSharp.SKBitmap.Decode(source))
            Assert.Equal(SkiaSharp.SKColors.Blue,png.GetPixel(4,9));

        var page = new RecentSessionsPage(f.Manager);
        var recentWindow = new Window { Width = 820, Height = 880, Content = page };
        try {
            recentWindow.Show(); Pump();
            var recent = page.FindControl<ListBox>("SessionList")!;
            Assert.Contains(f.Target,recent.Items.OfType<SessionInfo>());
            f.Window.Activate(); PlatformActivation(f.Window,true);
            var projectTrash = f.Window.FindControl<Prisc.UI.Controls.ToolButton>("btnDeleteProject");
            Assert.NotNull(projectTrash); Assert.True(projectTrash.IsEffectivelyVisible);
            projectTrash.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,projectTrash)); Pump();
            Assert.True(f.Window.IsVisible); Assert.True(File.Exists(graphicsPath));
            Fixture.Answer(f.Prompt,true);
            await Eventually(() => !f.Window.IsVisible);
            Assert.False(Directory.Exists(f.Folder)); Assert.False(File.Exists(graphicsPath));
            await Eventually(() => !recent.Items.OfType<SessionInfo>().Contains(f.Target));
            Assert.Contains(f.Other,recent.Items.OfType<SessionInfo>());
            Assert.Equal(source,File.ReadAllBytes(f.Imported)); Assert.Equal(exported,File.ReadAllBytes(f.Exported));
        } finally { recentWindow.Close(); }
    }

    private static async System.Threading.Tasks.Task Eventually(Func<bool> done)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!done() && clock.Elapsed < TimeSpan.FromSeconds(5)) {
            Pump();
            await System.Threading.Tasks.Task.Delay(10);
        }
        Assert.True(done());
    }

    [AvaloniaFact]
    public void FlatRecordingEvenWithItsOwnOpenEditorIsNeverDeleted()
    {
        using var f = new Fixture();
        var video = Path.Combine(f.Folder,"video.mp4");
        File.WriteAllText(video,"synthetic");
        f.Target.ContentKind = "video"; f.Target.SingleTrack = true; f.Target.VideoPath = video;
        Assert.False(f.Target.IsProject); Assert.True(f.Target.IsVideo);
        Assert.False(f.Manager.TryDiscardEditorProject(f.Target, f.Target.CreatedUtc, out _));
        Assert.True(File.Exists(video)); Assert.Contains(f.Target,f.Manager.Sessions);
    }

    [AvaloniaFact]
    public void Links_StaleIdentity_AndExternalDirectoryAreRefused()
    {
        using var f = new Fixture();
        var old = f.Target.CreatedUtc;
        Assert.False(f.Manager.TryDiscardEditorProject(f.Target, old.AddSeconds(1), out _));
        var external = f.Temp.CreateSubdirectory("outside");
        var entry = f.Manager.CreateSessionInDirectory(external.FullName);
        entry.OpenEditor = new SessionOpenEditor();
        Assert.False(f.Manager.TryDiscardEditorProject(entry, entry.CreatedUtc, out _));
        Assert.True(File.Exists(entry.FilePath));
        if (OperatingSystem.IsWindows()) return; // junction creation privileges vary on hosted Windows
        var link = Path.Combine(f.Folder,"outside-link");
        Directory.CreateSymbolicLink(link,external.FullName);
        try {
            Assert.False(f.Manager.TryDiscardEditorProject(f.Target,old,out _));
            Assert.True(File.Exists(entry.FilePath)); Assert.True(File.Exists(f.Target.FilePath));
        } finally { Directory.Delete(link); }
    }
}
