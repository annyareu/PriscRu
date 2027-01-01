using System;
using System.Globalization;
using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Prisc.Config;
using Prisc.Drawing;
using Prisc.UI;
using Prisc.UI.Config;
using Prisc.UI.Controls;
using Xunit;

namespace Prisc.Ui.Tests;

[Collection(HeadlessApp.Collection)]
public sealed class SelectionMarkerSettingTests
{
    [AvaloniaFact]
    public void ActualSettingsRowUpdatesOpenEditorAndPersistsZeroAndIntermediateSizes()
    {
        var old=SettingsRoot.Current; var culture=CultureInfo.CurrentUICulture;
        var temp=Directory.CreateTempSubdirectory("prisc-selection-marks-");
        SessionManager manager=null; EditorWindow window=null;
        try {
            CultureInfo.CurrentUICulture=CultureInfo.GetCultureInfo("ru-RU");
            PriscRuAcceptanceLocalizationTests.IncludeApplicationResources();
            var root=SettingsRoot.Current=new SettingsRoot();
            manager=new SessionManager(temp.CreateSubdirectory("sessions").FullName);
            var session=manager.CreateSessionInDirectory(Directory.CreateDirectory(Path.Combine(manager.SessionRoot,"one")).FullName);
            window=new EditorWindow(session,manager); window.Show(); Dispatcher.UIThread.RunJobs();
            var canvas=window.FindControl<DrawingCanvas>("drawingCanvas");
            var page=new SettingsControlFactory(()=>window,root.Editor).GetEditorSettingsPanel();
            var title=Assert.Single(page.GetLogicalDescendants().OfType<TextBlock>(),b=>b.Text=="Размер меток выделения");
            var panel=Assert.IsType<SettingsRowsPanel>(title.Parent);
            int i=panel.Children.IndexOf(title);
            var spinner=Assert.Single(panel.Children[i+1].GetLogicalDescendants().OfType<ScrollableUrsaSpinner>());
            Assert.Equal(0d,spinner.Minimum); Assert.Equal(1d,spinner.Step);
            Assert.Equal(12,canvas.SelectionMarkerSize);
            foreach(int n in new[]{3,0,9,16,0})
            {
                spinner.Value=n; Dispatcher.UIThread.RunJobs();
                Assert.Equal(n,root.Editor.SelectionMarkerSize); Assert.Equal(n,canvas.SelectionMarkerSize);
            }
            var json=Path.Combine(temp.FullName,"test-settings.json");
            SettingsService.Save(root,json); Assert.Equal(0,SettingsService.Load(json).Editor.SelectionMarkerSize);
            File.WriteAllText(json,"{}"); Assert.Equal(12,SettingsService.Load(json).Editor.SelectionMarkerSize);
            Assert.True(canvas.IsVisible);
        } finally {
            window?.Close(); manager?.Dispose();
            if(manager!=null) foreach(var s in manager.Sessions.ToArray()) s.Dispose();
            Dispatcher.UIThread.RunJobs(); SettingsRoot.Current=old; CultureInfo.CurrentUICulture=culture; temp.Delete(true);
        }
    }
}
