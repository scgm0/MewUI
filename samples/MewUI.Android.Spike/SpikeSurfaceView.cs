using Android.Content;
using Android.Runtime;
using Android.Util;
using Android.Views;
using Aprillz.MewUI.Native;


namespace MewUISpike;

/// <summary>The few GLES entrypoints this probe draws with. A real backend resolves these through MewUI's GL facade.</summary>
internal static class SpikeGl
{
    private const string LibraryName = "libGLESv2";

    public const int GL_COLOR_BUFFER_BIT = 0x00004000;
    public const int GL_SCISSOR_TEST = 0x0C11;
    public const int GL_VERSION = 0x1F02;
    public const int GL_VENDOR = 0x1F00;
    public const int GL_RENDERER = 0x1F01;
    public const int GL_SHADING_LANGUAGE_VERSION = 0x8B8C;

    [System.Runtime.InteropServices.DllImport(LibraryName)] public static extern void glClearColor(float r, float g, float b, float a);
    [System.Runtime.InteropServices.DllImport(LibraryName)] public static extern void glClear(int mask);
    [System.Runtime.InteropServices.DllImport(LibraryName)] public static extern void glViewport(int x, int y, int width, int height);
    [System.Runtime.InteropServices.DllImport(LibraryName)] public static extern void glEnable(int cap);
    [System.Runtime.InteropServices.DllImport(LibraryName)] public static extern void glDisable(int cap);
    [System.Runtime.InteropServices.DllImport(LibraryName)] public static extern void glScissor(int x, int y, int width, int height);
    [System.Runtime.InteropServices.DllImport(LibraryName)] private static extern nint glGetString(int name);

    public static string GetString(int name) => System.Runtime.InteropServices.Marshal.PtrToStringUTF8(glGetString(name)) ?? "?";
}

/// <summary>
/// One SurfaceView, one EGL surface, one GLES context. Everything the probe wants to learn lives here:
/// can a managed SurfaceView get an ANativeWindow, does eglCreateWindowSurface succeed, does the
/// buffer survive a surface recreate, and do MotionEvents arrive with usable pointer ids.
/// </summary>
public sealed class SpikeSurfaceView : SurfaceView, ISurfaceHolderCallback2
{
    private new const string Tag = "MewUISpike";

    private nint _window;
    private nint _display;
    private nint _eglSurface;
    private nint _context;
    private int _width = 1;
    private int _height = 1;
    private long _frames;
    private float _touchX = -1;
    private float _touchY = -1;
    private int _touchPointers;
    private FrameTicker? _ticker;

    public SpikeSurfaceView(Context context) : base(context)
    {
        Holder?.AddCallback(this);
        Holder?.SetFormat(global::Android.Graphics.Format.Rgba8888);
        Focusable = true;
        FocusableInTouchMode = true;
        SetWillNotDraw(true);           // draw through EGL, not the View canvas
    }

    // ---- surface lifecycle -------------------------------------------------------------------

    public void SurfaceCreated(ISurfaceHolder holder)
    {
        Log.Info(Tag, "surfaceCreated");
        _window = AttachWindow(holder);
        if (_window == 0)
        {
            Log.Error(Tag, "ANativeWindow_fromSurface returned null");
            return;
        }

        CreateContext();
        StartFrames();
    }

    public void SurfaceChanged(ISurfaceHolder holder, global::Android.Graphics.Format format, int width, int height)
    {
        Log.Info(Tag, $"surfaceChanged {width}x{height} format={format}");
        _width = Math.Max(1, width);
        _height = Math.Max(1, height);

        // The window buffer may have been reallocated: release and re-acquire before the next frame.
        if (_window != 0)
        {
            LibAndroid.ANativeWindow_release(_window);
            _window = 0;
        }

        _window = AttachWindow(holder);
        RecreateSurface();
    }

    public void SurfaceDestroyed(ISurfaceHolder holder)
    {
        Log.Info(Tag, $"surfaceDestroyed after {_frames} frames");
        StopFrames();
        DestroySurface();
        DestroyContext();
        ReleaseWindow();
    }

    public void SurfaceRedrawNeeded(ISurfaceHolder holder) => RenderFrame();

    public void SurfaceRedrawNeededAsync(ISurfaceHolder holder, Java.Lang.IRunnable drawingFinished)
    {
        RenderFrame();
        drawingFinished.Run();
    }

    // ---- EGL ---------------------------------------------------------------------------------

    private static nint AttachWindow(ISurfaceHolder holder)
    {
        var surface = holder?.Surface;
        if (surface?.Handle is not { } jobject || jobject == 0)
        {
            return 0;
        }

        var window = LibAndroid.ANativeWindow_fromSurface(JNIEnv.Handle, jobject);
        Log.Info(Tag, $"ANativeWindow_fromSurface -> 0x{window:X} ({LibAndroid.ANativeWindow_getWidth(window)}x{LibAndroid.ANativeWindow_getHeight(window)})");
        return window;
    }

    private void CreateContext()
    {
        _display = LibEglAndroid.eglGetDisplay(LibEglAndroid.EGL_DEFAULT_DISPLAY);
        if (_display == 0)
        {
            Log.Error(Tag, "eglGetDisplay failed");
            return;
        }

        if (LibEglAndroid.eglInitialize(_display, out int major, out int minor) == 0)
        {
            Log.Error(Tag, $"eglInitialize failed 0x{LibEglAndroid.eglGetError():X}");
            return;
        }

        Log.Info(Tag, $"EGL {major}.{minor}");

        int[] configAttribs =
        [
            LibEglAndroid.EGL_SURFACE_TYPE, LibEglAndroid.EGL_WINDOW_BIT,
            LibEglAndroid.EGL_RENDERABLE_TYPE, LibEglAndroid.EGL_OPENGL_ES2_BIT,
            LibEglAndroid.EGL_RED_SIZE, 8,
            LibEglAndroid.EGL_GREEN_SIZE, 8,
            LibEglAndroid.EGL_BLUE_SIZE, 8,
            LibEglAndroid.EGL_ALPHA_SIZE, 8,
            LibEglAndroid.EGL_NONE,
        ];

        // eglChooseConfig fills an array; reading back element 0 is what gives the usable config handle.
        nint[] configs = new nint[1];
        if (LibEglAndroid.eglChooseConfig(_display, configAttribs, configs, 1, out int count) == 0 || count == 0)
        {
            Log.Error(Tag, $"eglChooseConfig failed 0x{LibEglAndroid.eglGetError():X}");
            return;
        }

        _eglConfig = configs[0];

        int[] contextAttribs = [LibEglAndroid.EGL_CONTEXT_CLIENT_VERSION, 3, LibEglAndroid.EGL_NONE];
        _context = LibEglAndroid.eglCreateContext(_display, _eglConfig, 0, contextAttribs);
        Log.Info(Tag, $"eglCreateContext -> 0x{_context:X} (err 0x{LibEglAndroid.eglGetError():X})");

        RecreateSurface();
    }

    private nint _eglConfig;

    private void RecreateSurface()
    {
        if (_display == 0 || _context == 0 || _window == 0)
        {
            return;
        }

        if (_eglSurface != 0)
        {
            LibEglAndroid.eglMakeCurrent(_display, 0, 0, 0);
            LibEglAndroid.eglDestroySurface(_display, _eglSurface);
            _eglSurface = 0;
        }

        _eglSurface = LibEglAndroid.eglCreateWindowSurface(_display, _eglConfig, _window, [LibEglAndroid.EGL_NONE]);
        int error = LibEglAndroid.eglGetError();
        if (_eglSurface == 0 || error != 0x3000)
        {
            Log.Error(Tag, $"eglCreateWindowSurface -> 0x{_eglSurface:X} err 0x{error:X}");
            return;
        }

        if (LibEglAndroid.eglMakeCurrent(_display, _eglSurface, _eglSurface, _context) == 0)
        {
            Log.Error(Tag, $"eglMakeCurrent failed 0x{LibEglAndroid.eglGetError():X}");
            return;
        }

        SpikeGl.glViewport(0, 0, _width, _height);
        Log.Info(Tag, $"EGL surface ready {_width}x{_height} GL_VERSION={SpikeGl.GetString(SpikeGl.GL_VERSION)} GL_RENDERER={SpikeGl.GetString(SpikeGl.GL_RENDERER)} GLSL={SpikeGl.GetString(SpikeGl.GL_SHADING_LANGUAGE_VERSION)}");
    }

    private void DestroySurface()
    {
        if (_display == 0)
        {
            return;
        }

        LibEglAndroid.eglMakeCurrent(_display, 0, 0, 0);
        if (_eglSurface != 0)
        {
            LibEglAndroid.eglDestroySurface(_display, _eglSurface);
            _eglSurface = 0;
        }
    }

    private void DestroyContext()
    {
        if (_display == 0)
        {
            return;
        }

        if (_context != 0)
        {
            LibEglAndroid.eglDestroyContext(_display, _context);
            _context = 0;
        }

        LibEglAndroid.eglReleaseThread();
    }

    private void ReleaseWindow()
    {
        if (_window != 0)
        {
            LibAndroid.ANativeWindow_release(_window);
            _window = 0;
        }
    }

    // ---- frames ------------------------------------------------------------------------------

    private void StartFrames()
    {
        if (_ticker != null)
        {
            return;
        }

        _ticker = new FrameTicker(this);
        Android.Views.Choreographer.Instance?.PostFrameCallback(_ticker);
    }

    private void StopFrames()
    {
        if (_ticker == null)
        {
            return;
        }

        Android.Views.Choreographer.Instance?.RemoveFrameCallback(_ticker);
        _ticker = null;
    }

    private void RenderFrame()
    {
        if (_display == 0 || _eglSurface == 0)
        {
            return;
        }

        float t = _frames / 60f;
        float baseColor = Math.Abs(MathF.Sin(t * 0.5f)) * 0.35f + 0.08f;
        SpikeGl.glClearColor(baseColor * 0.4f, baseColor * 0.7f, baseColor, 1f);
        SpikeGl.glClear(SpikeGl.GL_COLOR_BUFFER_BIT);

        // A quad drawn with the scissor test: proves raster work, not just the clear.
        int quad = Math.Min(_width, _height) / 3;
        int x = _touchX < 0 ? _width / 3 : (int)Math.Clamp(_touchX - quad / 2f, 0, _width - quad);
        int y = _touchY < 0 ? _height / 3 : (int)Math.Clamp(_touchY - quad / 2f, 0, _height - quad);
        SpikeGl.glEnable(SpikeGl.GL_SCISSOR_TEST);
        SpikeGl.glScissor(x, y, quad, quad);
        SpikeGl.glClearColor(0.95f, 0.62f, 0.25f, 1f);
        SpikeGl.glClear(SpikeGl.GL_COLOR_BUFFER_BIT);
        SpikeGl.glDisable(SpikeGl.GL_SCISSOR_TEST);

        LibEglAndroid.eglSwapBuffers(_display, _eglSurface);
        _frames++;
        if (_frames % 60 == 0)
        {
            Log.Info(Tag, $"frames={_frames} {_width}x{_height}");
        }
    }

    private sealed class FrameTicker(SpikeSurfaceView view) : Java.Lang.Object, Android.Views.Choreographer.IFrameCallback
    {
        public void DoFrame(long frameTimeNanos)
        {
            view.RenderFrame();
            Android.Views.Choreographer.Instance?.PostFrameCallback(this);
        }
    }

    // ---- input -------------------------------------------------------------------------------

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e == null)
        {
            return false;
        }

        int action = (int)e.ActionMasked;
        int index = e.ActionIndex;
        int pointerId = e.GetPointerId(index);
        float x = e.GetX(index);
        float y = e.GetY(index);

        if (action is (int)MotionEventActions.Down or (int)MotionEventActions.Move or (int)MotionEventActions.PointerDown)
        {
            _touchX = x;
            _touchY = y;
        }

        _touchPointers = e.PointerCount;
        Log.Info(Tag, $"touch action={e.ActionMasked} index={index} id={pointerId} at=({x:0.#},{y:0.#})" + $" pointers={e.PointerCount} tool={e.GetToolType(0)}");

        return true;
    }

    public override bool OnKeyDown(Keycode keyCode, KeyEvent? e)
    {
        Log.Info(Tag, $"keyDown {keyCode} repeat={e?.RepeatCount ?? 0}");
        return base.OnKeyDown(keyCode, e);
    }
}
