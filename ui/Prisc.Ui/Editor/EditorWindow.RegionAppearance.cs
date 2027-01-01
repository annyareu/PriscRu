using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Prisc.Drawing;
using Prisc.Localization;
using Prisc.UI.Dialogs.ColorPicker;
using Prisc.UI.Helpers;

namespace Prisc.UI;

public partial class EditorWindow
{
    private RegionAppearanceControls _regionAppearance;
    private void InitRegionAppearance()
    {
        _regionAppearance=new(drawingCanvas,regionAppearanceField,regionAppearanceOverlay,imageRegionActions,
            async ()=>
            {
                var dlg=new ColorDialog(Colors.White,true);
                return await dlg.ShowAsync(this)==true ? dlg.SelectedColor : null;
            },
            ()=>Path.Combine(Path.GetDirectoryName(_session.FilePath),Guid.NewGuid()+".png"),
            status=>{_=NiceDialog.ShowNoticeAsync(this,NiceDialogIcon.Error,Loc.T(status),Loc.T("Region_ActionFailed"));});
        Closed+=(_,_)=>_regionAppearance.Dispose();
        Deactivated+=(_,_)=>_regionAppearance.End();
    }

    // Same controls are exercised by headless routed pointer tests, including Pan/DPI coordinate
    // conversion. Sampling is a private editor overlay; the exporter only knows the artwork.
    internal sealed class RegionAppearanceControls : IDisposable
    {
        private readonly DrawingCanvas canvas;
        private readonly Panel overlay,actions;
        private readonly Func<Task<Color?>> pick;
        private readonly Func<string> nextPath;
        private readonly Action<string> notice;
        private readonly Border sampler;
        private readonly EventHandler cultureChanged;
        private DrawingCanvas.RegionStyleSession session;
        private bool dialogOpen,disposed;
        internal RegionAppearanceControls(DrawingCanvas c,Panel fields,Panel over,Control originalPopup,Func<Task<Color?>> color,
            Func<string> path,Action<string> error)
        {
            canvas=c;overlay=over;pick=color;nextPath=path;notice=error;
            Button B(string key,string name){return new Button{Name=name,Content=Loc.T(key),Margin=new Thickness(2)};}
            var bg=B("RegionStyle_Background","btnRegionBackground");var txt=B("RegionStyle_Text","btnRegionTextColor");
            fields.Children.Add(bg);fields.Children.Add(txt);
            sampler=new Border{Name="regionStyleSampler",Background=Brushes.Transparent,Focusable=true,Cursor=new Cursor(StandardCursorType.Cross)};
            overlay.Children.Add(sampler);
            actions=new StackPanel{Orientation=Orientation.Horizontal,Spacing=6,HorizontalAlignment=HorizontalAlignment.Center,
                VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(10)};
            var hint=new TextBlock{Foreground=Brushes.White,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap,MaxWidth=470};
            actions.Children.Add(new Border{Background=new SolidColorBrush(Color.FromArgb(238,35,35,35)),Padding=new Thickness(8,4),Child=hint});
            var cancel=B("Region_Cancel","btnRegionSampleCancel");actions.Children.Add(cancel);overlay.Children.Add(actions);
            void Localize()
            {
                void Label(Button button,string key)
                {
                    var text=Loc.T(key);button.Content=text;
                    Avalonia.Automation.AutomationProperties.SetName(button,text);
                }
                Label(bg,"RegionStyle_Background");Label(txt,"RegionStyle_Text");Label(cancel,"Region_Cancel");
                hint.Text=Loc.T("RegionStyle_Hint");
            }
            cultureChanged=(_,_)=>Localize();Loc.CultureChanged+=cultureChanged;Localize();
            overlay.IsVisible=false;
            void Refresh(){originalPopup.IsVisible=c.ImageRegionReady && !overlay.IsVisible;}
            bg.Click+=(_,_)=>{if(session!=null||dialogOpen)return;try{
                session=c.BeginRegionAppearance();if(session==null){notice("RegionStyle_Protected");return;}
                overlay.IsVisible=true;Refresh();sampler.Focus();
            }catch{End();notice("RegionStyle_Failed");}};
            txt.Click+=async (_,_)=>{if(dialogOpen||session!=null)return;dialogOpen=true;try{
                using var s=c.BeginRegionAppearance();if(s==null){notice("RegionStyle_Protected");return;}
                var chosen=await pick();if(!disposed && chosen is { } co)Report(s.ApplyText(co,nextPath()));
            }catch{notice("RegionStyle_Failed");}finally{dialogOpen=false;}};
            sampler.PointerPressed+=(_,e)=>{if(session==null)return;
                if(e.GetCurrentPoint(sampler).Properties.IsRightButtonPressed){e.Handled=true;End();return;}
                if(!e.GetCurrentPoint(sampler).Properties.IsLeftButtonPressed)return;
                e.Handled=true;Perform(e.GetPosition(c));};
            cancel.Click+=(_,_)=>End();
            c.PropertyChanged+=(_,e)=>{if(e.Property==DrawingCanvas.ImageRegionReadyProperty){
                if(!c.ImageRegionReady) End(); Refresh();}};
            void Sync()=>Refresh();
            changed=Sync;Refresh();
        }
        private Action changed;
        private void Report(RegionStyleOutcome state)
        {
            if(state is RegionStyleOutcome.Uncertain)notice("RegionStyle_Uncertain");
            else if(state is RegionStyleOutcome.Protected or RegionStyleOutcome.Stale)notice("RegionStyle_Protected");
        }
        private void Perform(Point p)
        {
            if(session==null)return;
            try{var state=session.ApplyBackground(p,nextPath());End();Report(state);}
            catch{End();notice("RegionStyle_Failed");}
        }
        internal bool CancelIfActive(){if(session==null)return false;End();return true;}
        internal void End()
        {
            var was=overlay.IsVisible;
            session?.Dispose();session=null;overlay.IsVisible=false;changed?.Invoke();
            if(was&&!disposed)canvas.Focus();
        }
        public void Dispose(){disposed=true;Loc.CultureChanged-=cultureChanged;End();}
    }
}
