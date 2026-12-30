using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Prisc.UI.Controls;
using Prisc.UI.Helpers;
using Prisc.UI.VideoEditor;
using Prisc.UI.VideoEditor.Timeline;
using Prisc.VideoSDK.Editing;
using Prisc.VideoSDK.Model;
using Xunit;

namespace Prisc.Ui.Tests;

[Collection(HeadlessApp.Collection)]
public class VideoTimelineKeyboardTests
{
    // Real timeline and EditorSession: no FFmpeg startup or user media in this routed-input test.
    // The full editor's non-Latin binding helper, command gate and exact timeline commands are used.
    [AvaloniaFact]
    public async Task RoutedTimelineClipboardAndDelete_LeaveTextNativeAndBlockDuringVoiceOrPopup()
    {
        PriscRuAcceptanceLocalizationTests.IncludeApplicationResources();
        var project = new Project
        {
            Output = new OutputSettings { WidthPx = 640, HeightPx = 480, FpsNum = 30, FpsDen = 1, SampleRate = 48000 },
        };
        var session = new EditorSession(project, null, null);
        var clip = session.AddText(0, TimeSpan.FromSeconds(2).Ticks);
        session.Select(clip.Id);
        var timeline = new TimelineControl { Session = session, Height = 110 };
        var box = new TextBox { Text = "Пример" };
        var focus = new Button { Content = "Timeline" };
        var window = new Window { Width = 700, Height = 350 };
        var popup = false;
        bool IsTyping() => window.FocusManager?.GetFocusedElement() is Visual source &&
            source.FindAncestorOfType<TextBox>(includeSelf: true) != null;
        var copy = new RelayCommand { Executed = _ => session.CopyItems(session.SelectedItemIds),
            CanExecute = _ => session.SelectedItemIds.Count > 0 };
        var cut = new RelayCommand { Executed = _ => session.CutItems(session.SelectedItemIds),
            CanExecute = _ => session.CanCut && session.SelectedItemIds.Count > 0 };
        var paste = new RelayCommand { Executed = _ => session.PasteAt(timeline.Position.Ticks),
            CanExecute = _ => session.CanPaste };
        var delete = new RelayCommand { Executed = _ => timeline.DeleteSelection(),
            CanExecute = _ => session.CanCut && session.SelectedItemIds.Count > 0 };
        void Register(Key key, RelayCommand action, bool mutates)
        {
            window.KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(key, KeyModifiers.Control),
                Command = new GatedKeyCommand(action, () => !popup && GatedKeyCommand.Allows(IsTyping(), mutates,
                    session.IsGestureActive, session.IsVoiceTakeActive)) });
        }
        Register(Key.C, copy, false);
        Register(Key.X, cut, true);
        Register(Key.V, paste, true);
        var copyButton = new ToolButton { Command = copy };
        var cutButton = new ToolButton { Command = cut };
        var pasteButton = new ToolButton { Command = paste };
        var deleteButton = new ToolButton { Command = delete };
        var changes = 0;
        EventHandler changed = (_, _) => { changes++; paste.RaiseCanExecuteChanged(); };
        EditorSession.ClipboardChanged += changed;
        window.Content = new StackPanel { Children = { box, focus, timeline, copyButton, cutButton, pasteButton, deleteButton } };
        window.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (popup || IsTyping()) return;
            if (VideoEditorWindow.TryRunLayoutShortcut(e, window.KeyBindings)) return;
            if (e.Key == Key.Delete && e.KeyModifiers == KeyModifiers.None && timeline.DeleteSelection())
                e.Handled = true;
        }, RoutingStrategies.Tunnel);
        void Pump() => Dispatcher.UIThread.RunJobs();
        void KeyPress(Key key, PhysicalKey physical, string symbol, RawInputModifiers mods = RawInputModifiers.Control)
        {
            window.KeyPress(key, mods, physical, symbol);
            window.KeyRelease(key, mods, physical, symbol);
            Pump();
        }
        window.Show();
        try
        {
            focus.Focus(); Pump();
            // Cyrillic Ctrl+C, same layout fallback used by the video editor window.
            KeyPress(Key.None, PhysicalKey.C, "с");
            Assert.Equal(1, changes);
            Assert.Single(session.Project.Items);
            Assert.True(pasteButton.IsEnabled);
            timeline.Position = TimeSpan.FromSeconds(3);
            pasteButton.PerformClick(); Pump();
            Assert.Equal(2, session.Project.Items.Count);
            // Click cut and keyboard paste act on the same real clip clipboard.
            cutButton.PerformClick(); Pump();
            Assert.Single(session.Project.Items);
            KeyPress(Key.V, PhysicalKey.V, "v");
            Assert.Equal(2, session.Project.Items.Count);
            // Popup and voice-take guard: no accidental timeline cut/delete.
            popup = true;
            KeyPress(Key.None, PhysicalKey.X, "ч");
            Assert.Equal(2, session.Project.Items.Count);
            popup = false;
            var take = session.BeginVoiceTake(TimeSpan.FromSeconds(5).Ticks);
            Assert.False(timeline.DeleteSelection());
            KeyPress(Key.Delete, PhysicalKey.Delete, "", RawInputModifiers.None);
            Assert.Equal(2, session.Project.Items.Count);
            session.CancelVoiceTake(take);
            // Native Ctrl+A/X still operate on a real focused text box; clip history untouched.
            box.Focus(); Pump();
            KeyPress(Key.A, PhysicalKey.A, "a");
            Assert.Equal("Пример", box.SelectedText);
            KeyPress(Key.X, PhysicalKey.X, "x"); await Task.Yield(); Pump();
            Assert.True(String.IsNullOrEmpty(box.Text));
            Assert.Equal(2, session.Project.Items.Count);
            // Delete button and Delete key remove only the explicitly selected clips.
            focus.Focus(); Pump();
            session.Select(session.Project.Items[0].Id);
            deleteButton.PerformClick(); Pump();
            Assert.Single(session.Project.Items);
            session.Select(session.Project.Items[0].Id);
            KeyPress(Key.Delete, PhysicalKey.Delete, "", RawInputModifiers.None);
            Assert.Empty(session.Project.Items);
            session.Undo(); Assert.Single(session.Project.Items);
        }
        finally
        {
            EditorSession.ClipboardChanged -= changed;
            timeline.Session = null;
            window.Close();
        }
    }
}
