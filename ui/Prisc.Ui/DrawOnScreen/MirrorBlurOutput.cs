using System;
using System.Linq;
using Avalonia;
using Prisc.Ipc;

namespace Prisc.UI.DrawOnScreen;

// Exactly one Prisc mirror exists. No monitor grabs, files on disk or OS clipboard.
// The helper verifies its protocol fingerprint before the binding can be installed.
internal static class MirrorBlurOutput
{
    private static object _owner;
    private static Func<ShareRegionRect[], bool> _send;
    private static ShareRegionRect[] _last;
    public static ShareRegionRect[] Last => _last ?? Array.Empty<ShareRegionRect>();
    public static Rect ToCanvas(ShareRegionRect area, PixelRect monitor, Size canvas)
    {
        if (monitor.Width<=0 || monitor.Height<=0 || canvas.Width<=0 || canvas.Height<=0) return default;
        var cut = new Rect(area.X,area.Y,area.W,area.H).Intersect(new Rect(monitor.X,monitor.Y,monitor.Width,monitor.Height));
        if (cut.Width<=0 || cut.Height<=0) return default;
        var sx=canvas.Width/monitor.Width; var sy=canvas.Height/monitor.Height;
        return new Rect((cut.X-monitor.X)*sx,(cut.Y-monitor.Y)*sy,cut.Width*sx,cut.Height*sy);
    }
    public static bool Active => _send != null;
    public static void Bind(object owner, Func<ShareRegionRect[], bool> send)
    {
        _owner=owner;
        _send=send;
        _last=null;
        DrawOnScreenSession.ActiveInstance?.MirrorCapabilityChanged();
    }
    public static void Unbind(object owner)
    {
        if (!ReferenceEquals(owner,_owner)) return;
        _owner=null;
        _send=null;
        _last=null;
        DrawOnScreenSession.ActiveInstance?.MirrorCapabilityChanged();
    }
    public static void Publish(ShareRegionRect[] areas)
    {
        var send=_send;
        if(send==null || _last!=null && _last.SequenceEqual(areas)) return;
        if(send(areas)) _last=areas;
        else Unbind(_owner); // never mark a refused write as a published change
    }

    // Use actual window bounds: physical monitor pixels on Windows and desktop
    // points on macOS, regardless of backing scale. Clip before converting to the wire.
    public static ShareRegionRect ToDesktop(Rect region, PixelRect monitor, Size canvas)
    {
        if (canvas.Width<=0 || canvas.Height<=0 || !double.IsFinite(canvas.Width) ||
            !double.IsFinite(canvas.Height) || monitor.Width<=0 || monitor.Height<=0) return null;
        var clipped=region.Intersect(new Rect(canvas));
        if (clipped.Width<=0 || clipped.Height<=0) return null;
        var sx=monitor.Width/canvas.Width; var sy=monitor.Height/canvas.Height;
        int x=(int)Math.Floor(clipped.X*sx), y=(int)Math.Floor(clipped.Y*sy);
        int right=Math.Min(monitor.Width,(int)Math.Ceiling(clipped.Right*sx)), bottom=Math.Min(monitor.Height,(int)Math.Ceiling(clipped.Bottom*sy));
        return right>x && bottom>y ? new ShareRegionRect(monitor.X+x,monitor.Y+y,(uint)(right-x),(uint)(bottom-y)) : null;
    }
}
