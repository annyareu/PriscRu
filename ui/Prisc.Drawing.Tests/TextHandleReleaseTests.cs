using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Threading;
using Prisc.Config;
using Prisc.Drawing.Graphics;
using Xunit;

namespace Prisc.Drawing.Tests;
public class TextHandleReleaseTests
{
    private record Pose(double Left,double Top,double Right,double Bottom,double Font,double Wrap,double Line,double Angle);
    private static Pose State(GraphicText t)=>new(t.Left,t.Top,t.Right,t.Bottom,t.FontSize,t.WrapWidth,t.LineHeightFactor,t.Angle);
    private static void Equal(Pose x,Pose y)
    {
        Assert.Equal(x.Left,y.Left,5);Assert.Equal(x.Top,y.Top,5);Assert.Equal(x.Right,y.Right,5);Assert.Equal(x.Bottom,y.Bottom,5);
        Assert.Equal(x.Font,y.Font,6);Assert.Equal(x.Wrap,y.Wrap,6);Assert.Equal(x.Line,y.Line,6);Assert.Equal(x.Angle,y.Angle,6);
    }

    [AvaloniaTheory] [InlineData(2,0)] [InlineData(2,27)] [InlineData(4,0)] [InlineData(4,27)]
    [InlineData(9,0)] [InlineData(9,27)] [InlineData(1,0)] [InlineData(1,27)]
    public void FinalReleaseMatchesNormalDrag_AndOneHistoryStep(int handle,double angle)
    {
        var prior=SettingsRoot.Current;SettingsRoot.Current=new SettingsRoot();
        var c=new DrawingCanvas{Tool=ToolType.Pointer};var w=new Window{Width=850,Height=550,Content=c};w.Show();
        try{
            var t=new GraphicText(Colors.Transparent,1,new Point(200,150),angle,"текст\nвторая строка\nтретья строка"){FontName="Inter",FontSize=26};
            c.GraphicsList.Add(t);t.IsSelected=true;c.AddCommandToHistory(false);Dispatcher.UIThread.RunJobs();w.UpdateLayout();c.ContentOffset=default;w.UpdateLayout();
            var original=State(t);var source=c.Children[0];
            Point Root(Point p)=>c.TranslatePoint(p,w).Value;
            Point target(GraphicText text,Point grab)
            {
                var center=text.CenterOfRotation;
                if(handle==1){var d=grab-center;return center+new Vector(d.X*Math.Cos(.5)-d.Y*Math.Sin(.5),d.X*Math.Sin(.5)+d.Y*Math.Cos(.5));}
                return grab+(grab-center)*.4;
            }
            void Gesture(GraphicText text,bool move,bool stationary=false)
            {
                text.IsSelected=true;var g=text.ApplyRotation(text.GetHandle(handle,c.CanvasUiElementScale));var down=Root(g);var end=Root(stationary?g:target(text,g));var p=new Pointer(19,PointerType.Mouse,true);
                source.RaiseEvent(new PointerPressedEventArgs(source,p,w,down,0,new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.LeftButtonPressed),0,1));
                if(move)source.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent,source,p,w,end,5,new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.Other),0));
                source.RaiseEvent(new PointerReleasedEventArgs(source,p,w,end,10,new PointerPointProperties(0,PointerUpdateKind.LeftButtonReleased),0,MouseButton.Left));Dispatcher.UIThread.RunJobs();
            }
            Gesture(t,false,true);Equal(original,State(t));
            Gesture(t,false);var final=State(t);
            Assert.NotEqual(original,final);
            if(handle==2)Assert.True(final.Wrap>0);if(handle==4)Assert.NotEqual(original.Font,final.Font);
            if(handle==9)Assert.True(final.Line>0);if(handle==1)Assert.NotEqual(original.Angle,final.Angle);
            c.Undo();t=Assert.IsType<GraphicText>(Assert.Single(c.GraphicsList));Equal(original,State(t));
            c.Redo();t=Assert.IsType<GraphicText>(Assert.Single(c.GraphicsList));Equal(final,State(t));
            c.Undo();t=Assert.IsType<GraphicText>(Assert.Single(c.GraphicsList));Equal(original,State(t));
            Gesture(t,true);Equal(final,State(t));
            c.Undo();Equal(original,State(Assert.IsType<GraphicText>(Assert.Single(c.GraphicsList))));
        }finally{w.Close();SettingsRoot.Current=prior;}
    }
}
