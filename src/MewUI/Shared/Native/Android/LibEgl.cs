using System.Runtime.InteropServices;

namespace Aprillz.MewUI.Native;

/// <summary>
/// EGL entrypoints as Android exports them. The library names carry no version suffix here, unlike the
/// Linux ones (<c>libEGL.so.1</c>, <c>libGLESv2.so.2</c>), and a window surface is made from an
/// <c>ANativeWindow*</c> rather than a GBM device.
/// </summary>
internal static class LibEglAndroid
{
    public const string LibraryName = "libEGL";

    public const int EGL_NO_SURFACE = 0;
    public const int EGL_NO_CONTEXT = 0;
    public const int EGL_SUCCESS = 0x3000;
    public const int EGL_DEFAULT_DISPLAY = 0;

    public const int EGL_NONE = 0x3038;
    public const int EGL_SURFACE_TYPE = 0x3033;
    public const int EGL_WINDOW_BIT = 0x0004;
    public const int EGL_RENDERABLE_TYPE = 0x3040;
    public const int EGL_RED_SIZE = 0x3024;
    public const int EGL_GREEN_SIZE = 0x3023;
    public const int EGL_BLUE_SIZE = 0x3022;
    public const int EGL_ALPHA_SIZE = 0x3021;
    public const int EGL_DEPTH_SIZE = 0x3025;
    public const int EGL_STENCIL_SIZE = 0x3026;
    public const int EGL_WIDTH = 0x3057;
    public const int EGL_HEIGHT = 0x3056;

    public const int EGL_OPENGL_ES_API = 0x30A0;
    public const int EGL_OPENGL_ES2_BIT = 0x0004;
    public const int EGL_OPENGL_ES3_BIT = 0x0040;
    public const int EGL_CONTEXT_CLIENT_VERSION = 0x3098;

    [DllImport(LibraryName)] public static extern nint eglGetDisplay(nint nativeDisplay);

    [DllImport(LibraryName)] public static extern int eglInitialize(nint display, out int major, out int minor);

    [DllImport(LibraryName)] public static extern int eglTerminate(nint display);

    [DllImport(LibraryName)]
    public static extern int eglChooseConfig(
        nint display,
        [MarshalAs(UnmanagedType.LPArray)] int[] attribList,
        [MarshalAs(UnmanagedType.LPArray)] nint[] configs,
        int configSize,
        out int numConfig);

    [DllImport(LibraryName)]
    public static extern nint eglCreateWindowSurface(
        nint display,
        nint config,
        nint window,
        [MarshalAs(UnmanagedType.LPArray)] int[]? attribList);

    [DllImport(LibraryName)]
    public static extern nint eglCreateContext(
        nint display,
        nint config,
        nint shareContext,
        [MarshalAs(UnmanagedType.LPArray)] int[]? attribList);

    [DllImport(LibraryName)] public static extern int eglDestroyContext(nint display, nint context);

    [DllImport(LibraryName)] public static extern int eglDestroySurface(nint display, nint surface);

    [DllImport(LibraryName)] public static extern int eglMakeCurrent(nint display, nint draw, nint read, nint context);

    [DllImport(LibraryName)] public static extern int eglSwapBuffers(nint display, nint surface);

    [DllImport(LibraryName)] public static extern int eglSwapInterval(nint display, int interval);

    [DllImport(LibraryName)] public static extern int eglGetError();

    [DllImport(LibraryName)] public static extern int eglBindAPI(uint api);

    [DllImport(LibraryName)] public static extern nint eglGetCurrentContext();

    [DllImport(LibraryName)] public static extern int eglQuerySurface(nint display, nint surface, int attribute, out int value);

    [DllImport(LibraryName)] public static extern int eglReleaseThread();
}
