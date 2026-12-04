using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

// A topmost, click-through, never-activated layered window covering the whole
// virtual desktop. Pixels are drawn with GDI+ into a premultiplied-alpha DIB and
// pushed to the screen with UpdateLayeredWindow.
internal sealed class OverlayWindow : IDisposable
{
    private static Native.WndProcDelegate wndProcKeepAlive;
    private static bool classRegistered;
    private const string ClassName = "SnowDeskOverlayClass";

    public IntPtr Handle { get; private set; }
    public Rectangle Bounds { get; private set; }

    private IntPtr screenDc;
    private IntPtr memDc;
    private IntPtr dib;
    private IntPtr dibBits;
    private IntPtr oldBitmap;
    private Bitmap bitmap;
    private Graphics graphics;
    private bool disposed;

    public Graphics Graphics { get { return graphics; } }

    public OverlayWindow(Rectangle bounds)
    {
        Bounds = bounds;
        CreateWindow();
        CreateSurface();
    }

    private static IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == Native.WM_MOUSEACTIVATE)
            return new IntPtr(Native.MA_NOACTIVATE);
        return Native.DefWindowProc(hWnd, msg, wParam, lParam);
    }

    private void CreateWindow()
    {
        IntPtr instance = Native.GetModuleHandle(null);
        if (!classRegistered)
        {
            wndProcKeepAlive = WndProc;
            Native.WNDCLASSEX cls = new Native.WNDCLASSEX();
            cls.cbSize = Marshal.SizeOf(typeof(Native.WNDCLASSEX));
            cls.style = 0;
            cls.lpfnWndProc = Marshal.GetFunctionPointerForDelegate(wndProcKeepAlive);
            cls.hInstance = instance;
            cls.hIcon = IntPtr.Zero;
            cls.hCursor = IntPtr.Zero;
            cls.hbrBackground = IntPtr.Zero;
            cls.lpszMenuName = null;
            cls.lpszClassName = ClassName;
            cls.hIconSm = IntPtr.Zero;
            Native.RegisterClassEx(ref cls);
            classRegistered = true;
        }

        int ex = Native.WS_EX_LAYERED | Native.WS_EX_TRANSPARENT |
                 Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW |
                 Native.WS_EX_TOPMOST;

        Handle = Native.CreateWindowEx(ex, ClassName, "SnowDesk",
            Native.WS_POPUP, Bounds.Left, Bounds.Top, Bounds.Width, Bounds.Height,
            IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
        if (Handle == IntPtr.Zero)
            throw new InvalidOperationException("Could not create the snow overlay window.");

        Native.SetWindowPos(Handle, Native.HWND_TOPMOST, Bounds.Left, Bounds.Top,
            Bounds.Width, Bounds.Height, Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
    }

    private void CreateSurface()
    {
        int w = Bounds.Width;
        int h = Bounds.Height;

        screenDc = Native.GetDC(IntPtr.Zero);
        memDc = Native.CreateCompatibleDC(screenDc);

        Native.BITMAPINFO info = new Native.BITMAPINFO();
        info.bmiHeader.biSize = Marshal.SizeOf(typeof(Native.BITMAPINFOHEADER));
        info.bmiHeader.biWidth = w;
        info.bmiHeader.biHeight = -h; // top-down
        info.bmiHeader.biPlanes = 1;
        info.bmiHeader.biBitCount = 32;
        info.bmiHeader.biCompression = 0; // BI_RGB

        dib = Native.CreateDIBSection(screenDc, ref info, 0, out dibBits, IntPtr.Zero, 0);
        if (dib == IntPtr.Zero)
            throw new InvalidOperationException("Could not create the snow drawing surface.");

        oldBitmap = Native.SelectObject(memDc, dib);
        bitmap = new Bitmap(w, h, w * 4, PixelFormat.Format32bppPArgb, dibBits);
        graphics = Graphics.FromImage(bitmap);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        graphics.CompositingMode = CompositingMode.SourceOver;
        graphics.CompositingQuality = CompositingQuality.HighQuality;
    }

    public void Clear()
    {
        graphics.Clear(Color.Transparent);
    }

    public void Present()
    {
        if (disposed) return;
        graphics.Flush(FlushIntention.Sync);
        Native.GdiFlush();

        Native.POINT dst = new Native.POINT(Bounds.Left, Bounds.Top);
        Native.SIZE size = new Native.SIZE(Bounds.Width, Bounds.Height);
        Native.POINT src = new Native.POINT(0, 0);
        Native.BLENDFUNCTION blend = new Native.BLENDFUNCTION();
        blend.BlendOp = Native.AC_SRC_OVER;
        blend.BlendFlags = 0;
        blend.SourceConstantAlpha = 255;
        blend.AlphaFormat = Native.AC_SRC_ALPHA;
        Native.UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, Native.ULW_ALPHA);
    }

    public void Show()
    {
        Native.ShowWindow(Handle, Native.SW_SHOWNOACTIVATE);
        Native.SetWindowPos(Handle, Native.HWND_TOPMOST, Bounds.Left, Bounds.Top,
            Bounds.Width, Bounds.Height, Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
    }

    public void Hide()
    {
        Native.ShowWindow(Handle, Native.SW_HIDE);
    }

    public void KeepOnTop()
    {
        Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
            Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (graphics != null) { graphics.Dispose(); graphics = null; }
        if (bitmap != null) { bitmap.Dispose(); bitmap = null; }
        if (memDc != IntPtr.Zero)
        {
            if (oldBitmap != IntPtr.Zero) Native.SelectObject(memDc, oldBitmap);
            if (dib != IntPtr.Zero) { Native.DeleteObject(dib); dib = IntPtr.Zero; }
            Native.DeleteDC(memDc);
            memDc = IntPtr.Zero;
        }
        if (screenDc != IntPtr.Zero) { Native.ReleaseDC(IntPtr.Zero, screenDc); screenDc = IntPtr.Zero; }
        if (Handle != IntPtr.Zero) { Native.DestroyWindow(Handle); Handle = IntPtr.Zero; }
    }
}