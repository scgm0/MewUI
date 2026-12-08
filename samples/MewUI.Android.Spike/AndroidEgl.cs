using System.Runtime.InteropServices;

namespace MewUISpike;

/// <summary>
/// EGL entrypoints as the NDK exports them. On Android the libraries carry no version suffix, unlike
/// the Linux ones MewUI's framebuffer backend loads (libEGL.so.1, libGLESv2.so.2).
/// </summary>
internal static class AndroidEgl
{
    public const string LibraryName = "libEGL";

    public const int EGL_DEFAULT_DISPLAY = 0;
    public const int EGL_NO_CONTEXT = 0;
    public const int EGL_NO_SURFACE = 0;

    public const int EGL_SURFACE_TYPE = 0x3033;
    public const int EGL_WINDOW_BIT = 0x0004;
    public const int EGL_RENDERABLE_TYPE = 0x3040;
    public const int EGL_OPENGL_ES2_BIT = 0x0004;
    public const int EGL_RED_SIZE = 0x3024;
    public const int EGL_GREEN_SIZE = 0x3023;
    public const int EGL_BLUE_SIZE = 0x3022;
    public const int EGL_ALPHA_SIZE = 0x3021;
    public const int EGL_DEPTH_SIZE = 0x3025;
    public const int EGL_NONE = 0x3038;
    public const int EGL_CONTEXT_CLIENT_VERSION = 0x3098;

    [DllImport(LibraryName)] public static extern nint eglGetDisplay(nint nativeDisplay);
    [DllImport(LibraryName)] public static extern int eglInitialize(nint display, out int major, out int minor);
    [DllImport(LibraryName)] public static extern int eglChooseConfig(nint display, int[] attribs, nint[] configs, int configSize, out int numConfig);
    [DllImport(LibraryName)] public static extern nint eglCreateWindowSurface(nint display, nint config, nint window, int[] attribs);
    [DllImport(LibraryName)] public static extern nint eglCreateContext(nint display, nint config, nint shareContext, int[] attribs);
    [DllImport(LibraryName)] public static extern int eglMakeCurrent(nint display, nint draw, nint read, nint context);
    [DllImport(LibraryName)] public static extern int eglSwapBuffers(nint display, nint surface);
    [DllImport(LibraryName)] public static extern int eglGetError();
    [DllImport(LibraryName)] public static extern int eglDestroySurface(nint display, nint surface);
    [DllImport(LibraryName)] public static extern int eglDestroyContext(nint display, nint context);
    [DllImport(LibraryName)] public static extern int eglReleaseThread();
    [DllImport(LibraryName)] public static extern int eglQuerySurface(nint display, nint surface, int attribute, out int value);
}

/// <summary>GLES 2/3 entrypoints. The probe only clears and scissors; shader work comes with MewVG.</summary>
internal static class AndroidGL
{
    public const string LibraryName = "libGLESv2";

    public const int GL_COLOR_BUFFER_BIT = 0x00004000;
    public const int GL_DEPTH_BUFFER_BIT = 0x00000100;
    public const int GL_SCISSOR_TEST = 0x0C11;

    [DllImport(LibraryName)] public static extern void glClearColor(float r, float g, float b, float a);
    [DllImport(LibraryName)] public static extern void glClear(int mask);
    [DllImport(LibraryName)] public static extern void glViewport(int x, int y, int width, int height);
    [DllImport(LibraryName)] public static extern void glEnable(int cap);
    [DllImport(LibraryName)] public static extern void glDisable(int cap);
    [DllImport(LibraryName)] public static extern void glScissor(int x, int y, int width, int height);

    public const int GL_VERSION = 0x1F02;
    public const int GL_RENDERER = 0x1F01;
    public const int GL_VENDOR = 0x1F00;
    public const int GL_SHADING_LANGUAGE_VERSION = 0x8B8C;

    [DllImport(LibraryName)] private static extern nint glGetString(int name);

    public static string GetString(int name) => Marshal.PtrToStringUTF8(glGetString(name)) ?? "?";
}

/// <summary>The native window behind an Android <c>Surface</c>.</summary>
internal static class NativeWindow
{
    public const string LibraryName = "android";

    [DllImport(LibraryName)] public static extern nint ANativeWindow_fromSurface(nint jniEnv, nint surface);
    [DllImport(LibraryName)] public static extern void ANativeWindow_release(nint window);
    [DllImport(LibraryName)] public static extern int ANativeWindow_getWidth(nint window);
    [DllImport(LibraryName)] public static extern int ANativeWindow_getHeight(nint window);
}
