using global::Android.Views;

using Aprillz.MewUI.Input;
using Aprillz.MewUI.Platform;

namespace Aprillz.MewUI.Platform.Android;

/// <summary>
/// The single top-level window of an Android host. It owns the surface the graphics backend draws
/// into, translates <c>MotionEvent</c> into the framework's pointer router, and lays the window out
/// for the current surface size before every frame.
/// </summary>
internal sealed class AndroidWindowBackend : IWindowBackend
{
    private readonly AndroidPlatformHost _host;
    private bool _disposed;
    private bool _shown = true;

    internal AndroidWindowBackend(AndroidPlatformHost host, Window window)
    {
        _host = host;
        Window = window;
        Surface = new AndroidWindowSurface();
    }

    internal Window Window { get; }

    internal AndroidWindowSurface Surface { get; }

    internal bool NeedsRender { get; private set; } = true;

    internal void MarkNeedsRender() => NeedsRender = true;

    // ---- IWindowBackend ----------------------------------------------------------------------

    public nint Handle => Surface.Handle;

    public void CreateSurface()
    {
        Window.SetDpi(DpiOf(Surface.DpiScale));
        NeedsRender = true;
    }

    public void PresentSurface()
    {
        _shown = true;
        NeedsRender = true;
        RenderFrame();
    }

    public void Hide() => _shown = false;

    public void Close() => Application.Shutdown();

    public void SetResizable(bool resizable) { }

    public void Invalidate(bool erase) => NeedsRender = true;

    public void SetTitle(string title) { }

    public void SetIcon(IconSource? icon) { }

    public void SetClientSize(double widthDip, double heightDip) { }

    public Point GetPosition() => default;

    public void SetPosition(double leftDip, double topDip) { }

    public void SetPositionPx(int leftPx, int topPx) { }

    public void CaptureMouse() { }

    public void ReleaseMouseCapture() { }

    public Point ClientToScreen(Point clientPointDip) => clientPointDip;

    public Point ScreenToClient(Point screenPointPx) => screenPointPx;

    public void EnsureTheme(bool isDark) { }

    public void CenterOnOwner() { }

    public void Activate() => Window.SetIsActive(true);

    public void SetOwner(nint ownerHandle) { }

    public void SetEnabled(bool enabled) { }

    public void SetOpacity(double opacity) { }

    public void SetAllowsTransparency(bool allowsTransparency) { }

    public void SetCursor(CursorType cursorType) { }

    public void SetImeMode(ImeMode mode) { }

    public void CancelImeComposition() { }

    // ---- frames ------------------------------------------------------------------------------

    /// <summary>Sizes the window to the surface and draws one frame.</summary>
    internal void RenderFrame()
    {
        if (_disposed || !_shown || Surface.Handle == 0 || Surface.PixelWidth <= 0 || Surface.PixelHeight <= 0)
        {
            return;
        }

        double scale = Surface.DpiScale > 0 ? Surface.DpiScale : 1;
        uint dpi = DpiOf(scale);
        bool resized = false;
        if (Window.Dpi != dpi)
        {
            Window.SetDpi(dpi);
            resized = true;
        }

        double widthDip = Surface.PixelWidth / scale;
        double heightDip = Surface.PixelHeight / scale;
        var old = Window.ClientSize;
        if (Math.Abs(old.Width - widthDip) > 0.01 || Math.Abs(old.Height - heightDip) > 0.01)
        {
            Window.SetClientSizeDip(widthDip, heightDip);
            Window.InvalidateSizingTransaction();
            resized = true;
        }

        if (resized)
        {
            NeedsRender = true;
        }

        NeedsRender = false;
        Window.PerformLayout();
        Window.RenderFrame(Surface);
    }

    private static uint DpiOf(double scale) => (uint)Math.Max(96, Math.Round((scale > 0 ? scale : 1) * 96));

    // ---- input -------------------------------------------------------------------------------

    internal void PointerDown(MotionEvent e, int index)
    {
        int id = e.GetPointerId(index);
        var point = ToDip(e, index);
        WindowInputRouter.PointerDown(Window, id, PointerTypeOf(e, index), point, point, Timestamp(), ModifierKeys.None);
        NeedsRender = true;
    }

    internal void PointerMove(MotionEvent e, int index)
    {
        int id = e.GetPointerId(index);
        var point = ToDip(e, index);
        WindowInputRouter.PointerMove(Window, id, PointerTypeOf(e, index), point, point, Timestamp(), ModifierKeys.None);
    }

    internal void PointerUp(MotionEvent e, int index)
    {
        int id = e.GetPointerId(index);
        var point = ToDip(e, index);
        WindowInputRouter.PointerUp(Window, id, PointerTypeOf(e, index), point, point, Timestamp(), ModifierKeys.None);
        NeedsRender = true;
    }

    internal void CancelPointers()
    {
        WindowInputRouter.PointerCancel(Window);
        NeedsRender = true;
    }

    internal void Hover(MotionEvent e)
    {
        var point = ToDip(e, 0);
        WindowInputRouter.MouseMove(Window, point, point, false, false, false);
        NeedsRender = true;
    }

    private Point ToDip(MotionEvent e, int index)
    {
        double scale = Surface.DpiScale > 0 ? Surface.DpiScale : 1;
        return new Point(e.GetX(index) / scale, e.GetY(index) / scale);
    }

    private static PointerType PointerTypeOf(MotionEvent e, int index) => e.GetToolType(index) switch
    {
        MotionEventToolType.Stylus => PointerType.Pen,
        MotionEventToolType.Mouse => PointerType.Mouse,
        _ => PointerType.Touch,
    };

    private static long Timestamp() => System.Diagnostics.Stopwatch.GetTimestamp();

    public void Dispose() => _disposed = true;
}
