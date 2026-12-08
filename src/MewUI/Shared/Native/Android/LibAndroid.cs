using System.Runtime.InteropServices;

namespace Aprillz.MewUI.Native;

/// <summary>
/// The parts of <c>libandroid.so</c> a self-drawn surface needs: turning a Java <c>Surface</c> into an
/// <c>ANativeWindow*</c>, and the CPU path that locks the buffer instead of rendering into it with GLES.
/// The NDK marks these public API (android/native_window_jni.h, android/native_window.h).
/// </summary>
internal static class LibAndroid
{
    public const string LibraryName = "libandroid";

    /// <summary>Wraps a Java <c>Surface</c>. The result must be released with <see cref="ANativeWindow_release"/>.</summary>
    [DllImport(LibraryName)] public static extern nint ANativeWindow_fromSurface(nint jniEnv, nint surface);

    [DllImport(LibraryName)] public static extern void ANativeWindow_release(nint window);

    [DllImport(LibraryName)] public static extern int ANativeWindow_getWidth(nint window);

    [DllImport(LibraryName)] public static extern int ANativeWindow_getHeight(nint window);

    [DllImport(LibraryName)] public static extern int ANativeWindow_getFormat(nint window);

    [DllImport(LibraryName)] public static extern int ANativeWindow_setBuffersGeometry(nint window, int width, int height, int format);

    [DllImport(LibraryName)] public static extern int ANativeWindow_lock(nint window, out ANativeWindowBuffer buffer, nint dirtyBounds);

    [DllImport(LibraryName)] public static extern int ANativeWindow_unlockAndPost(nint window);

    /// <summary>The layout of a locked buffer, matching android/native_window.h.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct ANativeWindowBuffer
    {
        public int Width;
        public int Height;
        public int Stride;
        public int Format;
        public nint Bits;
        public uint Reserved0;
        public uint Reserved1;
        public uint Reserved2;
    }

    /// <summary>Buffer formats from android/native_window.h.</summary>
    public const int WINDOW_FORMAT_RGBA_8888 = 1;
    public const int WINDOW_FORMAT_RGBX_8888 = 2;
    public const int WINDOW_FORMAT_RGB_565 = 4;
}
