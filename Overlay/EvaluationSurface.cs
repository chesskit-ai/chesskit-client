using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace ChessKit;

// Per-pixel alpha keeps the score plate opaque on a translucent rail. Keep
// one top-down premultiplied surface per window size, including during easing.
internal sealed class EvaluationSurface : IDisposable
{
    private IntPtr _dc, _dib, _old;
    private Bitmap? _pixels;

    internal bool Present(IntPtr handle, Rectangle bounds, Action<Graphics> paint)
    {
        if (bounds.Width<=0 || bounds.Height<=0) return false;
        if (_pixels?.Size!=bounds.Size)
        {
            Dispose();
            _dc=CreateCompatibleDC(IntPtr.Zero);
            if (_dc==IntPtr.Zero) return false;
            var header=new BitmapHeader { Size=40, Width=bounds.Width, Height=-bounds.Height, Planes=1, Bits=32 };
            _dib=CreateDIBSection(_dc,ref header,0,out var ptr,IntPtr.Zero,0);
            if (_dib==IntPtr.Zero || ptr==IntPtr.Zero) { Dispose(); return false; }
            _old=SelectObject(_dc,_dib);
            if (_old==IntPtr.Zero || _old==(IntPtr)(-1)) { Dispose(); return false; }
            _pixels=new Bitmap(bounds.Width,bounds.Height,bounds.Width*4,PixelFormat.Format32bppPArgb,ptr);
        }
        using (var g=Graphics.FromImage(_pixels))
        {
            g.Clear(Color.Transparent);
            paint(g);
        }
        var point=bounds.Location;
        var origin=Point.Empty;
        var size=bounds.Size;
        var blend=new BlendFunction { Opacity=255, PixelAlpha=1 };
        return UpdateLayeredWindow(handle,IntPtr.Zero,ref point,ref size,_dc,ref origin,0,ref blend,2);
    }

    public void Dispose()
    {
        _pixels?.Dispose();
        _pixels=null;
        if (_old!=IntPtr.Zero && _old!=(IntPtr)(-1)) SelectObject(_dc,_old);
        if (_dib!=IntPtr.Zero) DeleteObject(_dib);
        if (_dc!=IntPtr.Zero) DeleteDC(_dc);
        _dc=_dib=_old=IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapHeader
    {
        public int Size,Width,Height;
        public ushort Planes,Bits;
        public int Compression,Bytes,XDensity,YDensity,Used,Important;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BlendFunction { public byte Operation,Flags,Opacity,PixelAlpha; }

    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr dc,ref BitmapHeader info,uint usage,out IntPtr bits,IntPtr section,uint offset);
    [DllImport("user32.dll")] private static extern bool UpdateLayeredWindow(IntPtr hwnd,IntPtr dest,ref Point point,ref Size size,
        IntPtr dc,ref Point origin,uint key,ref BlendFunction blend,uint flags);
}
