using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Threading;
using Prisc.Config;
using Prisc.Drawing;
using Prisc.Drawing.Graphics;
using Prisc.UI;
using Xunit;

namespace Prisc.Ui.Tests;

[Collection(HeadlessApp.Collection)]
public class EditorTextF2Tests
{
    [AvaloniaFact]
    public void F2ThroughRealEditorWindow_OnlyOneSelectedUnlockedVisibleTextAndForeground()
    {
        PriscRuAcceptanceLocalizationTests.IncludeApplicationResources();
        var old=SettingsRoot.Current; SettingsRoot.Current=new SettingsRoot();
        var dir=Directory.CreateTempSubdirectory("prisc-text-f2");
        using var manager=new SessionManager(dir.CreateSubdirectory("sessions").FullName);
        var session=manager.CreateSessionInDirectory(Directory.CreateDirectory(Path.Combine(manager.SessionRoot,"target")).FullName);
        bool foreground=true;
        EditorWindow w=null;
        try
        {
            w=new EditorWindow(session,manager,()=>foreground);w.Show();w.Activate();Dispatcher.UIThread.RunJobs();
            var c=w.FindControl<DrawingCanvas>("drawingCanvas");
            var text=new GraphicText(Colors.Transparent,1,new Point(100,100),0,"текст") {FontName="Inter",FontSize=26};
            c.GraphicsList.Add(text);text.IsSelected=true;c.Focus();
            void F2(){w.KeyPress(Key.F2,RawInputModifiers.None,PhysicalKey.F2,"");w.KeyRelease(Key.F2,0,PhysicalKey.F2,"");Dispatcher.UIThread.RunJobs();}
            foreground=false;F2();Assert.False(c.IsTextEditing);
            foreground=true;text.Locked=true;F2();Assert.False(c.IsTextEditing);
            text.Locked=false;
            // A focused editor property field must retain its own shortcut context.
            var propertyField=new TextBox {Text="123",Width=100};c.Children.Add(propertyField);
            Dispatcher.UIThread.RunJobs();Assert.True(propertyField.Focus());F2();Assert.False(c.IsTextEditing);
            Assert.Equal("123",propertyField.Text);c.Children.Remove(propertyField);Assert.True(c.Focus());
            F2();Assert.True(c.IsTextEditing);
            var box=Assert.Single(c.Children.OfType<TextBox>());Assert.True(box.IsFocused);
            w.KeyTextInput("исправлено");Dispatcher.UIThread.RunJobs();
            w.KeyPress(Key.Enter,0,PhysicalKey.Enter,"");w.KeyRelease(Key.Enter,0,PhysicalKey.Enter,"");Dispatcher.UIThread.RunJobs();
            Assert.False(c.IsTextEditing);Assert.Equal("исправлено",text.Body);
            var other=new GraphicText(Colors.Transparent,1,new Point(250,170),0,"второй");c.GraphicsList.Add(other);other.IsSelected=true;
            text.IsSelected=true;c.Focus();F2();Assert.False(c.IsTextEditing);
        }
        finally{w?.Close();foreach(var s in manager.Sessions.ToArray())s.Dispose();SettingsRoot.Current=old;dir.Delete(true);}
    }
}
