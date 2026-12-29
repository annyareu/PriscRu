using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Prisc.Drawing;
using Prisc.Interop;
using Prisc.PlatformUtil;
using Prisc.UI.Helpers;

namespace Prisc.UI
{
    // Four real narrow windows, not a transparent full-screen input overlay: clicks in the
    // middle go directly to the application underneath, including windows in other processes.
    internal sealed class RecordingFrameEditor : IDisposable
    {
        private readonly Strip[] _strips;
        private readonly BorderWindow _border;
        private readonly Action<ScreenRect> _commit;
        private readonly DispatcherTimer _escape;
        private ScreenRect _region, _anchor, _bounds;
        private ScreenRect[] _screens;
        private PixelPoint _press;
        private IPointer _pointer;
        private int _handle;
        private bool _disposed;
        private (int W, int H) _ratio;
        private static readonly int[] EscapeCode = { OperatingSystem.IsMacOS() ? 53 : 27 };

        public bool IsDragging => _pointer != null;
        internal ScreenRect Region => _region;
        internal IReadOnlyList<Window> InputBands => _strips;

        public RecordingFrameEditor(BorderWindow border, ScreenRect region, Action<ScreenRect> commit)
        {
            _border = border;
            _region = region;
            _commit = commit;
            RefreshDesktop();
            _escape = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
            // These utility windows deliberately don't take keyboard focus. Sample ONLY Esc,
            // and ONLY while the user is holding the mouse on this frame. No global key binding.
            _escape.Tick += (_, _) =>
            {
                if (EscapeDown())
                    Finish(false);
            };
            _strips = Enumerable.Range(0, 4).Select(side => new Strip(this, side)).ToArray();
        }

        private static bool EscapeDown()
        {
            if (!(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()) || !InteropLibrary.IsAvailable)
                return false;
            try { return (NativeKeyboard.KeysDown(EscapeCode) & 1) != 0; }
            catch (Exception ex) when (ex is InteropUnavailableException or InteropException)
            {
                return false; // capture loss or right-click still cancels the gesture
            }
        }

        public void Show()
        {
            _border.SetRegionSize(_region);
            foreach (var strip in _strips)
            {
                strip.Place();
                strip.Show();
            }
        }

        private void RefreshDesktop()
        {
            _screens = DesktopScreens.All(_border).Select(s =>
                new ScreenRect(s.Bounds.X, s.Bounds.Y, s.Bounds.Width, s.Bounds.Height)).Where(s => !s.IsEmpty()).ToArray();
            if (_screens.Length == 0)
                _screens = new[] { _region };
            _bounds = ScreenRect.FromLTRB(_screens.Min(s => s.Left), _screens.Min(s => s.Top),
                _screens.Max(s => s.Right), _screens.Max(s => s.Bottom));
        }

        public bool SelectRatio((int W, int H) ratio)
        {
            if (_disposed || IsDragging)
                return false;
            RefreshDesktop();
            var fitted = RecordingFrameGeometry.FitRatio(_region, _bounds, ratio);
            if (ratio.W > 0 && ((long)fitted.Width * ratio.H != (long)fitted.Height * ratio.W
                || fitted.Width % 4 != 0 || fitted.Height % 2 != 0)
                || !_screens.Any(fitted.IntersectsWith))
                return false;
            _ratio = ratio;
            if (fitted != _region)
            {
                Display(fitted);
                _commit(fitted);
            }
            return true;
        }

        private void Display(ScreenRect rect)
        {
            _region = rect;
            _border.SetRegion(rect);
            _border.SetRegionSize(rect);
            foreach (var strip in _strips)
                strip.Place();
        }

        private void Begin(Strip strip, PointerPressedEventArgs e)
        {
            var buttons = e.GetCurrentPoint(strip).Properties;
            if (IsDragging && buttons.IsRightButtonPressed)
            {
                Finish(false);
                e.Handled = true;
                return;
            }
            if (_disposed || IsDragging || !buttons.IsLeftButtonPressed) return;
            RefreshDesktop();
            _anchor = _region;
            _press = strip.PointToScreen(e.GetPosition(strip));
            _handle = strip.HandleAt(e.GetPosition(strip));
            _pointer = e.Pointer;
            e.Pointer.Capture(strip);
            if (!ReferenceEquals(e.Pointer.Captured, strip))
            {
                Finish(false);
                return;
            }
            _escape.Start();
            e.Handled = true;
        }

        private void Step(Strip strip, PointerEventArgs e)
        {
            if (_pointer == null || !ReferenceEquals(e.Pointer, _pointer)) return;
            var point = strip.PointToScreen(e.GetPosition(strip));
            var changed = RecordingFrameGeometry.ApplyDrag(_anchor, _handle,
                point.X - _press.X, point.Y - _press.Y, _bounds, _ratio);
            if (changed != _region && _screens.Any(changed.IntersectsWith))
                Display(changed);
            e.Handled = true;
        }

        private void Finish(bool accept)
        {
            if (_pointer == null) return;
            var pointer = _pointer;
            _pointer = null; // release raises CaptureLost synchronously on some backends
            _escape.Stop();
            if (pointer.Captured is Strip captured && captured.Controller == this) pointer.Capture(null);
            if (_region == _anchor) return;
            if (accept) _commit(_region);
            else Display(_anchor);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { Finish(false); }
            finally
            {
                _escape.Stop();
                Exception last = null;
                foreach (var strip in _strips)
                {
                    try { strip.Close(); }
                    catch (Exception close)
                    {
                        try { strip.Hide(); }
                        catch (Exception hide) { last = new AggregateException(close, hide); }
                        if (strip.IsVisible) last ??= close;
                    }
                }
                _border.SetRegionSize(null);
                if (last != null) throw last;
            }
        }

        private sealed class Strip : Window
        {
            internal readonly RecordingFrameEditor Controller;
            private readonly int _side; // top, bottom, left, right; horizontal strips own the corners
            private bool Horizontal => _side < 2;
            private readonly Surface _surface;
            private bool _placing;

            internal Strip(RecordingFrameEditor owner, int side)
            {
                Controller = owner;
                _side = side;
                WindowDecorations = WindowDecorations.None;
                ShowInTaskbar = ShowActivated = Focusable = CanResize = false;
                Topmost = true;
                Background = Brushes.Transparent;
                TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
                Content = _surface = new Surface(this);
                CaptureExclusion.SetRole(this, CaptureRole.Tooltip);
                WindowNativeExtensions.AddExStyles(this,
                    WindowNativeExtensions.WS_EX_TOOLWINDOW | WindowNativeExtensions.WS_EX_NOACTIVATE);
                Opened += (_, _) =>
                {
                    WindowNativeExtensions.PrepareOverlay(this, OverlayFlags.CoverMenuBar | OverlayFlags.TakesMouse);
                    Place();
                };
                ScalingChanged += (_, _) => Place();
                PointerPressed += (_, e) => Controller.Begin(this, e);
                PointerMoved += (_, e) =>
                {
                    if (Controller.IsDragging) Controller.Step(this, e);
                    else Cursor = CursorFor(HandleAt(e.GetPosition(this)));
                };
                PointerReleased += (_, e) =>
                {
                    if (!ReferenceEquals(e.Pointer, Controller._pointer) || e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
                    Controller.Step(this, e); // release may be the first event at the final coordinate
                    Controller.Finish(!EscapeDown());
                    e.Handled = true;
                };
                PointerCaptureLost += (_, e) =>
                {
                    if (ReferenceEquals(e.Pointer, Controller._pointer)) Controller.Finish(false);
                };
                KeyDown += (_, e) =>
                {
                    if (e.Key == Key.Escape && Controller.IsDragging) { Controller.Finish(false); e.Handled = true; }
                };
            }

            // The input bands straddle the blue border. Clamp outer handles to the physical
            // desktop at full-screen edges so a full-screen region can still be shrunk.
            internal void Place()
            {
                if (_placing) return;
                _placing = true;
                try
                {
                    var r = Controller._region;
                    var b = Controller._bounds;
                    double scale = OperatingSystem.IsMacOS() ? 1 : RenderScaling;
                    int band = Math.Min(Math.Max(2, (int)Math.Ceiling(13 * scale)),
                        Math.Max(1, Math.Min(r.Width, r.Height) / 3));
                    int left = Math.Clamp(r.Left - band / 2, b.Left, Math.Max(b.Left, b.Right - band));
                    int right = Math.Clamp(r.Right - band / 2, b.Left, Math.Max(b.Left, b.Right - band));
                    int top = Math.Clamp(r.Top - band / 2, b.Top, Math.Max(b.Top, b.Bottom - band));
                    int bottom = Math.Clamp(r.Bottom - band / 2, b.Top, Math.Max(b.Top, b.Bottom - band));
                    var origin = new PixelPoint(Horizontal ? left : (_side == 2 ? left : right),
                        Horizontal ? (_side == 0 ? top : bottom) : top + band);
                    int w = Horizontal ? right + band - left : band;
                    int h = Horizontal ? band : bottom - top - band;
                    WindowNativeExtensions.SetPhysicalBounds(this, origin, Math.Max(1, w), Math.Max(1, h), scale);
                    _surface.InvalidateVisual();
                }
                finally { _placing = false; }
            }

            internal int HandleAt(Point local)
            {
                double length = Horizontal ? Width : Height;
                double along = Horizontal ? local.X : local.Y;
                double radius = Math.Min(8, length / 6);
                if (Horizontal && along <= 2 * radius) return _side == 0 ? 0 : 2;
                if (Horizontal && along >= length - 2 * radius) return _side == 0 ? 1 : 3;
                if (Math.Abs(along - length / 2) <= radius) return _side switch { 0 => 5, 1 => 7, 2 => 4, _ => 6 };
                return ShareRegionGeometry.HandleBody;
            }

            private static Cursor CursorFor(int h) => h switch
            {
                0 or 3 => CursorResources.GetResizeCursor(27),
                1 or 2 => CursorResources.GetResizeCursor(9),
                4 or 6 => CursorResources.GetResizeCursor(18),
                5 or 7 => CursorResources.GetResizeCursor(0),
                _ => Move,
            };
            private static readonly Cursor Move = new(StandardCursorType.SizeAll);

            private sealed class Surface(Strip strip) : Control
            {
                private static readonly IBrush Target = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
                private static readonly IBrush Accent = new SolidColorBrush(AppStyles.CaptureAccentColor);
                private static readonly Pen Outline = new(new SolidColorBrush(AppStyles.CaptureAccentColor), 1.3);

                public override void Render(DrawingContext dc)
                {
                    base.Render(dc);
                    var rect = new Rect(Bounds.Size);
                    // Alpha-zero pixels pass through a composited native window on Windows.
                    dc.FillRectangle(Target, rect);
                    double t = strip.Horizontal ? rect.Height : rect.Width;
                    double length = strip.Horizontal ? rect.Width : rect.Height;
                    var owner = strip.Controller;
                    var r = owner._region;
                    // BorderWindow suppresses monitor-flush edges to keep live decoration out of
                    // the video. A narrow, temporary inner edge keeps the FULL frame visible
                    // before Start even when it fills a monitor. Do not recolor the ordinary edge.
                    foreach (var m in owner._screens)
                    {
                        bool onEdge = strip._side switch
                        {
                            0 => r.Top == m.Top,
                            1 => r.Bottom == m.Bottom,
                            2 => r.Left == m.Left,
                            _ => r.Right == m.Right,
                        };
                        if (!onEdge) continue;
                        var pos = strip.Position;
                        double scale = OperatingSystem.IsMacOS() ? 1 : strip.RenderScaling;
                        double start = strip.Horizontal ? (m.Left - pos.X) / scale : (m.Top - pos.Y) / scale;
                        double end = strip.Horizontal ? (m.Right - pos.X) / scale : (m.Bottom - pos.Y) / scale;
                        start = Math.Clamp(start, 0, length); end = Math.Clamp(end, 0, length);
                        if (end <= start) continue;
                        dc.FillRectangle(Accent, strip.Horizontal
                            ? new Rect(start, (t - 2) / 2, end - start, 2)
                            : new Rect((t - 2) / 2, start, 2, end - start));
                    }
                    double radius = Math.Max(0, Math.Min(3, (t - 1.5) / 2));
                    void Dot(double at) => dc.DrawEllipse(Brushes.White, Outline,
                        strip.Horizontal ? new Point(at, t / 2) : new Point(t / 2, at), radius, radius);
                    Dot(length / 2);
                    if (strip.Horizontal) { Dot(t / 2); Dot(length - t / 2); }
                }
            }
        }
    }
}
