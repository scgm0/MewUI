using global::Android.Content;
using global::Android.Runtime;
using global::Android.Views;

using Aprillz.MewUI.Native;

namespace Aprillz.MewUI.Platform.Android;

/// <summary>
/// The single view of the application. It hands the Java <c>Surface</c> to the platform host as an
/// <c>ANativeWindow*</c>, reports the surface coming and going, and forwards touch and hover.
/// </summary>
internal sealed class AndroidSurfaceView : SurfaceView, ISurfaceHolderCallback2
{
    private readonly AndroidPlatformHost _host;
    private nint _window;

    public AndroidSurfaceView(Context context, AndroidPlatformHost host) : base(context)
    {
        _host = host;
        Holder?.AddCallback(this);
        Holder?.SetFormat(global::Android.Graphics.Format.Rgba8888);
        Focusable = true;
        FocusableInTouchMode = true;
        KeepScreenOn = true;
        SetWillNotDraw(true); // drawn through the native window, not the View canvas
    }

    public void SurfaceCreated(ISurfaceHolder holder)
    {
        Attach(holder);
        _host.OnSurfaceReady();
    }

    public void SurfaceChanged(ISurfaceHolder holder, global::Android.Graphics.Format format, int width, int height)
    {
        // The buffer may have been reallocated: release the old wrapper and take a fresh one.
        Release();
        Attach(holder);
        _host.OnSurfaceReady();
    }

    public void SurfaceDestroyed(ISurfaceHolder holder)
    {
        Release();
        _host.OnSurfaceLost();
    }

    public void SurfaceRedrawNeeded(ISurfaceHolder holder) => _host.RunFrame();

    public void SurfaceRedrawNeededAsync(ISurfaceHolder holder, Java.Lang.IRunnable drawingFinished)
    {
        _host.RunFrame();
        drawingFinished.Run();
    }

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e == null)
        {
            return false;
        }

        switch (e.ActionMasked)
        {
            case MotionEventActions.HoverMove:
            case MotionEventActions.HoverEnter:
                _host.HandleHover(e);
                return true;
        }

        _host.HandleTouch(e);
        return true;
    }

    public override bool OnGenericMotionEvent(MotionEvent? e)
    {
        if (e == null)
        {
            return base.OnGenericMotionEvent(e);
        }

        if (e.ActionMasked == MotionEventActions.HoverMove)
        {
            _host.HandleHover(e);
            return true;
        }

        return base.OnGenericMotionEvent(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Holder?.RemoveCallback(this);
            Release();
        }

        base.Dispose(disposing);
    }

    private void Attach(ISurfaceHolder? holder)
    {
        var surface = holder?.Surface;
        if (surface?.Handle is not { } jobject || jobject == 0)
        {
            return;
        }

        _window = LibAndroid.ANativeWindow_fromSurface(JNIEnv.Handle, jobject);
        if (_window == 0)
        {
            return;
        }

        var metrics = Resources?.DisplayMetrics;
        double scale = metrics?.Density ?? 1;

        // 以窗口自己的尺寸为准：全面屏上 DisplayMetrics 比 Surface 高出一截（导航栏/挖孔），
        // 用错尺寸会让 ANativeWindow_lock 拿不到 buffer，画面全黑。
        int width = LibAndroid.ANativeWindow_getWidth(_window);
        int height = LibAndroid.ANativeWindow_getHeight(_window);
        if (width <= 0 || height <= 0)
        {
            width = metrics?.WidthPixels ?? 0;
            height = metrics?.HeightPixels ?? 0;
        }

        _host.Window?.Surface.Attach(_window, width, height, scale);
        _host.Window?.CreateSurface();
    }

    private void Release()
    {
        if (_window != 0)
        {
            LibAndroid.ANativeWindow_release(_window);
            _window = 0;
        }
    }
}
