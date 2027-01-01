using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Prisc.Config;
using Prisc.Drawing.Graphics;
using Xunit;

namespace Prisc.Drawing.Tests;

public class PlainTextInteractionRegressionTests
{
    private static void Pump(Window w) { Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); Dispatcher.UIThread.RunJobs(); }
    private static Point Root(Window w, DrawingCanvas c, Point p) => c.TranslatePoint(p, w).Value;
    private static void KeyPress(Window w, Key key, RawInputModifiers mods, PhysicalKey physical)
    { w.KeyPress(key, mods, physical, ""); w.KeyRelease(key, mods, physical, ""); Pump(w); }
    private static GraphicText Add(DrawingCanvas c, string body, double angle = 0, double wrap = 0)
    {
        var text = new GraphicText(Colors.Transparent, 1, new Point(180, 160), angle, body)
        { FontName = "Inter", FontSize = 26, Foreground = Colors.White, WrapWidth = wrap };
        c.GraphicsList.Add(text); c.AddCommandToHistory(false);
        return text;
    }

    [AvaloniaTheory]
    [InlineData(true, 0, 1)]
    [InlineData(false, 0, 1)]
    [InlineData(true, 24, 1)]
    [InlineData(true, 0, 1.5)]
    public void FirstPressInBodyPlacesRealCaretAndDragSelectsWithoutMoving(bool repeat, double angle, double zoom)
    {
        var previous = SettingsRoot.Current; SettingsRoot.Current = new SettingsRoot();
        var c = new DrawingCanvas { Tool = ToolType.Text, KeepDrawingToolSelected = repeat };
        var w = new Window { Width = 900, Height = 600, Content = c }; w.Show();
        try
        {
            var text = Add(c, "абвгдежзийклмноп", angle);
            c.ContentScale = zoom; Pump(w); c.ContentOffset = default; Pump(w);
            var left = text.Left; var top = text.Top; var oldWidth = text.WrapWidth;
            var press = text.ApplyRotation(new Point((text.Left + text.Right) / 2, (text.Top + text.Bottom) / 2));
            var root = Root(w, c, press);
            w.MouseMove(root); Pump(w);
            Assert.Same(CursorResources.Text, c.Cursor);
            w.MouseDown(root, MouseButton.Left); Pump(w);
            Assert.True(c.IsTextEditing);
            var box = Assert.Single(c.Children.OfType<TextBox>());
            Assert.True(box.IsFocused);
            var presenter = box.GetVisualDescendants().OfType<TextPresenter>().Single();
            var local = c.TranslatePoint(press, presenter).Value;
            var hit = presenter.TextLayout.HitTestPoint(local).CharacterHit;
            var start = hit.FirstCharacterIndex + hit.TrailingLength;
            Assert.InRange(start, 1, text.Body.Length - 1);
            Assert.Equal(start, box.CaretIndex);
            Assert.Equal(start, box.SelectionStart);
            Assert.Equal(start, box.SelectionEnd);
            var endRect = presenter.TextLayout.HitTestTextPosition(text.Body.Length - 1);
            var endPoint = presenter.TranslatePoint(new Point(endRect.X + .1, endRect.Center.Y), w).Value;
            var endHit = presenter.TextLayout.HitTestPoint(new Point(endRect.X + .1, endRect.Center.Y)).CharacterHit;
            var end = endHit.FirstCharacterIndex + endHit.TrailingLength;
            Assert.True(end > start);
            w.MouseMove(endPoint, RawInputModifiers.LeftMouseButton); Pump(w);
            w.MouseUp(endPoint, MouseButton.Left); Pump(w);
            Assert.Equal(text.Body[start..end], box.SelectedText);
            Assert.Equal(left, text.Left, 5); Assert.Equal(top, text.Top, 5);
            Assert.Equal(oldWidth, text.WrapWidth); Assert.Equal(26d, text.FontSize);
            Assert.Single(c.GraphicsList);
            var before = text.Body;
            w.KeyTextInput("Ё"); Pump(w);
            Assert.Equal(before[..start] + "Ё" + before[end..], text.Body);
            KeyPress(w, Key.Enter, RawInputModifiers.None, PhysicalKey.Enter);
            Assert.False(c.IsTextEditing); Assert.True(text.IsSelected);
            c.Undo(); Assert.Equal(before, Assert.IsType<GraphicText>(Assert.Single(c.GraphicsList)).Body);
        }
        finally { w.Close(); SettingsRoot.Current = previous; }
    }

    [AvaloniaTheory]
    [InlineData(true)] [InlineData(false)]
    public void BlankCaretOnly_ClearRetype_CommitClickKeepsFrameAndNextCreates(bool repeat)
    {
        var previous = SettingsRoot.Current; SettingsRoot.Current = new SettingsRoot();
        var c = new DrawingCanvas { Tool = ToolType.Text, KeepDrawingToolSelected = repeat };
        var w = new Window { Width = 900, Height = 600, Content = c }; w.Show();
        try
        {
            Pump(w); c.ContentOffset=default; Pump(w);
            var start = Root(w, c, new Point(100, 100));
            w.MouseDown(start, MouseButton.Left); w.MouseUp(start, MouseButton.Left); Pump(w);
            var t = Assert.IsType<GraphicText>(Assert.Single(c.GraphicsList));
            var box = Assert.Single(c.Children.OfType<TextBox>());
            Assert.True(box.IsFocused); Assert.True(c.IsTextEditing); Assert.Equal("", box.Text);
            Assert.InRange(box.Bounds.Width, 1, t.FontSize * 2 + 2*t.Padding);
            Assert.InRange(box.Bounds.Height, 1, t.FontSize * 1.8 + 2*t.Padding);
            Assert.Equal(new Thickness(0), box.BorderThickness);
            Assert.DoesNotContain(c.Children.OfType<Border>(), b => b.Name == "TextDraftHint" && b.IsVisible);
            w.KeyTextInput("текст"); Pump(w);
            KeyPress(w, Key.A, RawInputModifiers.Control, PhysicalKey.A);
            KeyPress(w, Key.Back, RawInputModifiers.None, PhysicalKey.Backspace);
            Assert.True(box.IsFocused); Assert.True(c.IsTextEditing); Assert.Equal("", box.Text);
            Assert.InRange(box.Bounds.Width, 1, t.FontSize * 2 + 2*t.Padding);
            Assert.DoesNotContain(c.Children.OfType<Border>(), b => b.Name == "TextDraftHint" && b.IsVisible);
            w.KeyTextInput("снова"); Pump(w);
            var outside = Root(w, c, new Point(450, 320));
            w.MouseDown(outside, MouseButton.Left); w.MouseUp(outside, MouseButton.Left); Pump(w);
            Assert.False(c.IsTextEditing); Assert.Same(t, Assert.Single(c.GraphicsList));
            Assert.True(t.IsSelected); Assert.Equal("снова", t.Body);
            Assert.Empty(c.Children.OfType<TextBox>());
            if (!repeat) c.Tool = ToolType.Text;
            var next = Root(w, c, new Point(500, 360));
            w.MouseDown(next, MouseButton.Left); w.MouseUp(next, MouseButton.Left); Pump(w);
            Assert.True(c.IsTextEditing); Assert.Equal(2, c.GraphicsList.Count);
        }
        finally { w.Close(); SettingsRoot.Current = previous; }
    }

    [AvaloniaFact]
    public void F2SelectedText_EmptyCommitDeletesAndUndoRestores_EscapeRestores()
    {
        var previous = SettingsRoot.Current; SettingsRoot.Current = new SettingsRoot();
        var c = new DrawingCanvas { Tool = ToolType.Pointer };
        var w = new Window { Width = 900, Height = 600, Content = c }; w.Show();
        try
        {
            var t = Add(c, "сохрани меня"); t.IsSelected = true;
            Assert.True(c.HandleToolKey(Key.F2)); Pump(w);
            var box = Assert.Single(c.Children.OfType<TextBox>());
            Assert.True(box.IsFocused);
            KeyPress(w, Key.A, RawInputModifiers.Control, PhysicalKey.A);
            KeyPress(w, Key.Back, RawInputModifiers.None, PhysicalKey.Backspace);
            Assert.True(c.IsTextEditing); Assert.Equal("", box.Text);
            KeyPress(w, Key.Escape, RawInputModifiers.None, PhysicalKey.Escape);
            Assert.Equal("сохрани меня", t.Body); Assert.False(c.IsTextEditing);
            t.IsSelected = true; Assert.True(c.HandleToolKey(Key.F2)); Pump(w);
            KeyPress(w, Key.A, RawInputModifiers.Control, PhysicalKey.A);
            KeyPress(w, Key.Back, RawInputModifiers.None, PhysicalKey.Backspace);
            KeyPress(w, Key.Enter, RawInputModifiers.None, PhysicalKey.Enter);
            Assert.False(c.IsTextEditing); Assert.Empty(c.GraphicsList);
            c.Undo(); Assert.Equal("сохрани меня", Assert.IsType<GraphicText>(Assert.Single(c.GraphicsList)).Body);
        }
        finally { w.Close(); SettingsRoot.Current = previous; }
    }

    [AvaloniaFact]
    public void TextToolModifierMoveAndEdgeResizeStillWork_PointerDoubleClickEdits()
    {
        var previous = SettingsRoot.Current; SettingsRoot.Current = new SettingsRoot();
        var c = new DrawingCanvas { Tool = ToolType.Text, KeepDrawingToolSelected = true };
        var w = new Window { Width = 900, Height = 600, Content = c }; w.Show();
        try
        {
            var t = Add(c, "двигается и растягивается");
            t.IsSelected = true; Pump(w); c.ContentOffset=default; Pump(w);
            var oldLeft=t.Left; var oldTop=t.Top;
            var body = t.UnrotatedBounds.Center;
            var from=Root(w,c,body); var to=Root(w,c,body+new Vector(35,25));
            w.MouseMove(from,RawInputModifiers.Control); Pump(w);
            Assert.Same(CursorResources.Move,c.Cursor);
            w.MouseDown(from,MouseButton.Left,RawInputModifiers.Control);
            w.MouseMove(to,RawInputModifiers.Control|RawInputModifiers.LeftMouseButton);
            w.MouseUp(to,MouseButton.Left,RawInputModifiers.Control); Pump(w);
            Assert.False(c.IsTextEditing); Assert.Equal(oldLeft+35,t.Left,5); Assert.Equal(oldTop+25,t.Top,5);
            var side=t.GetHandle(2,c.CanvasUiElementScale); from=Root(w,c,side);to=Root(w,c,side+new Vector(50,0));
            w.MouseMove(from); Pump(w);
            Assert.Same(t.GetHandleCursor(2),c.Cursor);
            w.MouseDown(from,MouseButton.Left);w.MouseMove(to,RawInputModifiers.LeftMouseButton);w.MouseUp(to,MouseButton.Left);Pump(w);
            Assert.False(c.IsTextEditing);Assert.True(t.WrapWidth>0);Assert.Equal(26d,t.FontSize);
            c.Tool=ToolType.Pointer;Pump(w);
            // Double-click remains the pointer's established edit entry point. Explicit
            // routed click count avoids dependence on headless wall-clock click timing.
            var surface=c.Children[0]; var p=new Pointer(19,PointerType.Mouse,true);
            var center=Root(w,c,t.UnrotatedBounds.Center);
            surface.RaiseEvent(new PointerPressedEventArgs(surface,p,w,center,0,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.LeftButtonPressed),0,2));
            surface.RaiseEvent(new PointerReleasedEventArgs(surface,p,w,center,0,
                new PointerPointProperties(0,PointerUpdateKind.LeftButtonReleased),0,MouseButton.Left));
            Pump(w);Assert.True(c.IsTextEditing);Assert.Single(c.Children.OfType<TextBox>());
        }
        finally { w.Close(); SettingsRoot.Current=previous; }
    }

    [AvaloniaTheory] [InlineData(true)] [InlineData(false)]
    public void EscapeDuringFirstInteriorPressReleasesCaptureAndLateReleaseCannotCreateDraft(bool repeat)
    {
        var previous=SettingsRoot.Current;SettingsRoot.Current=new SettingsRoot();
        var c=new DrawingCanvas{Tool=ToolType.Text,KeepDrawingToolSelected=repeat};
        var w=new Window{Width=900,Height=600,Content=c};w.Show();
        try{
            var t=Add(c,"отмена в тексте");Pump(w);c.ContentOffset=default;Pump(w);var from=Root(w,c,t.UnrotatedBounds.Center);
            w.MouseDown(from,MouseButton.Left);Pump(w);Assert.True(c.IsTextEditing);Assert.True(c.IsToolDragActive);
            KeyPress(w,Key.Escape,RawInputModifiers.None,PhysicalKey.Escape);
            Assert.False(c.IsTextEditing);Assert.False(c.IsToolDragActive);Assert.False(c.IsMouseCaptured);
            w.MouseUp(from,MouseButton.Left);Pump(w);Assert.Same(t,Assert.Single(c.GraphicsList));Assert.Equal("отмена в тексте",t.Body);
            Assert.Empty(c.Children.OfType<TextBox>());
        }finally{w.Close();SettingsRoot.Current=previous;}
    }


    [AvaloniaFact]
    public void FirstAndSubsequentNativeMultilineDrag_StayEditingUntilExplicitCommit()
    {
        var prior=SettingsRoot.Current;SettingsRoot.Current=new SettingsRoot();
        var c=new DrawingCanvas{Tool=ToolType.Text,KeepDrawingToolSelected=true};
        var w=new Window{Width=850,Height=550,Content=c};w.Show();
        try{
            const string original="первая строка\nвторая строка\nтретья строка";
            var t=Add(c,original);Pump(w);c.ContentOffset=default;Pump(w);var bounds=t.UnrotatedBounds;
            var start=Root(w,c,new Point(t.Left+42,t.Top+19));
            w.MouseMove(start);w.MouseDown(start,MouseButton.Left);Pump(w);
            Assert.True(c.IsTextEditing);var box=Assert.Single(c.Children.OfType<TextBox>());
            var presenter=box.GetVisualDescendants().OfType<TextPresenter>().Single();
            Assert.InRange(box.CaretIndex,1,original.IndexOf('\n')-1);
            Point At(int index){var r=presenter.TextLayout.HitTestTextPosition(index);return presenter.TranslatePoint(new Point(r.X+.1,r.Center.Y),w).Value;}
            var dest=At(original.LastIndexOf('\n')+6);
            w.MouseMove(dest,RawInputModifiers.LeftMouseButton);w.MouseUp(dest,MouseButton.Left);Pump(w);
            Assert.Equal(2,box.SelectedText.Count(ch=>ch=='\n'));
            Assert.Equal(bounds,t.UnrotatedBounds);Assert.Equal(original,t.Body);
            // This subsequent press is owned by the real TextPresenter; its native release
            // formerly bubbled to ToolText.OnMouseUp and aborted the entire edit.
            start=At(original.IndexOf('\n')+2);dest=At(original.LastIndexOf('\n')+4);
            Assert.Same(presenter,w.InputHitTest(start));Assert.Same(presenter,w.InputHitTest(dest));
            w.MouseMove(start);w.MouseDown(start,MouseButton.Left);Pump(w);
            w.MouseMove(dest,RawInputModifiers.LeftMouseButton);Pump(w);
            Assert.Contains('\n',box.SelectedText);
            var selection=box.SelectedText;var a=Math.Min(box.SelectionStart,box.SelectionEnd);var b=Math.Max(box.SelectionStart,box.SelectionEnd);
            w.MouseUp(dest,MouseButton.Left);Pump(w);
            Assert.True(c.IsTextEditing);Assert.True(box.IsFocused);Assert.Equal(selection,box.SelectedText);
            Assert.Equal(bounds,t.UnrotatedBounds);Assert.Equal(original,t.Body);
            w.KeyTextInput("Ё");Pump(w);Assert.Equal(original[..a]+"Ё"+original[b..],t.Body);
            KeyPress(w,Key.Enter,RawInputModifiers.None,PhysicalKey.Enter);
            Assert.False(c.IsTextEditing);Assert.True(t.IsSelected);Assert.Single(c.GraphicsList);
        }finally{w.Close();SettingsRoot.Current=prior;}
    }

}
