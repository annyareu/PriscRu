using System;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Prisc.Config;
using Prisc.Drawing.Rendering;

namespace Prisc.Drawing;

public partial class DrawingCanvas
{
    // Independent retained UI visual: moving the tool over an untouched image must
    // neither repaint the document nor add a graphic/export/history entry.
    private EraserFootprintView _eraserFootprint;
    private Point? _eraserPointerRoot;

    private void TrackEraserPointer(Point? root)
    {
        if (_eraserPointerRoot == root && _keyboardPoint is null) return;
        _eraserPointerRoot = root;
        RefreshEraserFootprint();
    }

    private void RefreshEraserFootprint()
    {
        bool active = EditorUsesAllOverlayEraser && !IsOverlayMode && Tool == ToolType.Eraser;
        if (_eraserFootprint == null && active && _eraserPointerRoot.HasValue)
        {
            _eraserFootprint = new EraserFootprintView(this);
            VisualChildren.Add(_eraserFootprint);
            InvalidateArrange();
        }
        if (_eraserFootprint != null)
        {
            _eraserFootprint.IsVisible = active && (_eraserPointerRoot.HasValue || _keyboardPoint.HasValue);
            if (_eraserFootprint.IsVisible) _eraserFootprint.InvalidateVisual();
        }
    }

    internal (Rect Box, bool Square)? EraserFootprintNow
    {
        get
        {
            if (!EditorUsesAllOverlayEraser || IsOverlayMode || Tool != ToolType.Eraser) return null;
            Point? p = _keyboardPoint ?? (_eraserPointerRoot is { } raw ? RootToCanvas(raw) : null);
            if (p is not { } tip || !double.IsFinite(tip.X + tip.Y)) return null;
            var (width,square) = ToolEraser.FootprintNib;
            tip = Tools.ToolEraser.NibCenter(tip, width, square);
            return (new Rect(tip.X-width/2,tip.Y-width/2,width,width),square);
        }
    }

    private sealed class EraserFootprintView : Control
    {
        private readonly DrawingCanvas _owner;
        private SettingsEditor _settings;

        public EraserFootprintView(DrawingCanvas owner)
        {
            _owner=owner;
            IsHitTestVisible=false;
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            _settings=SettingsRoot.Current?.Editor;
            if (_settings!=null) _settings.PropertyChanged+=SettingsChanged;
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            if (_settings!=null) _settings.PropertyChanged-=SettingsChanged;
            _settings=null;
            base.OnDetachedFromVisualTree(e);
        }

        private void SettingsChanged(object sender,PropertyChangedEventArgs e)
        {
            if (e.PropertyName is null or nameof(SettingsEditor.EraserWidth) or nameof(SettingsEditor.EraserSquare))
            {
                if (Dispatcher.UIThread.CheckAccess()) InvalidateVisual();
                else Dispatcher.UIThread.Post(InvalidateVisual);
            }
        }

        public override void Render(DrawingContext dc)
        {
            if (_owner.EraserFootprintNow is not { } nib) return;
            var d=_owner.CanvasUiElementScale.DpiScaleX;
            if (!double.IsFinite(d) || d<=0) return;
            var c=nib.Box.Center;
            foreach(var pen in new[]{RenderResources.GetPen(Colors.Black,3*d),RenderResources.GetPen(Colors.White,d)})
            {
                if(nib.Square) dc.DrawRectangle(null,pen,nib.Box);
                else dc.DrawEllipse(null,pen,c,nib.Box.Width/2,nib.Box.Height/2);
                // At a one-pixel zoomed-out tip or when the edges lie beyond the viewport,
                // keep a readable centre. Gapped ticks don't pass through the target pixel.
                if (nib.Box.Width <= 6*d || nib.Box.Width >= 192*d) {
                    dc.DrawLine(pen,c-new Vector(6*d,0),c-new Vector(3*d,0));
                    dc.DrawLine(pen,c+new Vector(3*d,0),c+new Vector(6*d,0));
                    dc.DrawLine(pen,c-new Vector(0,6*d),c-new Vector(0,3*d));
                    dc.DrawLine(pen,c+new Vector(0,3*d),c+new Vector(0,6*d));
                }
            }
        }
    }
}
