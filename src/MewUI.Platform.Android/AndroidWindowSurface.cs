using System.Runtime.InteropServices;

using Aprillz.MewUI.Native;
using Aprillz.MewUI.Platform;

namespace Aprillz.MewUI.Platform.Android;

/// <summary>
/// The drawing surface of an Android window: an <c>ANativeWindow*</c> borrowed from the view's
/// <c>Surface</c>. A graphics backend renders offscreen and hands rows over through
/// <see cref="CopyRows"/>, which locks the buffer, swaps the byte order (the backend produces BGRA,
/// Android expects RGBA) and posts.
/// </summary>
internal sealed class AndroidWindowSurface : ICpuFramebufferWindowSurface, IEglWindowSurface
{
    private nint _window;
    private nint _bits;
    private int _stride;
    private int _bufferHeight;
    private bool _locked;

    public nint Handle => _window;

    /// <summary>
    /// Asks the compositor to pace this window at <paramref name="frameRate"/> frames per second (Android 11+).
    /// A no-op on older devices and after the window goes away.
    /// </summary>
    public void SetFrameRate(double frameRate) => AndroidFrameRate.Request(_window, frameRate);

    /// <summary>
    /// Whether the backend may present with <c>eglSwapBuffersWithDamage</c>. Set from the platform options; off
    /// unless the app asks for it, because a phone whose driver gets the damage wrong shows a black screen.
    /// </summary>
    public bool PresentsWithDamage { get; set; }

    /// <summary>The window is also drawable by GL: the backend creates an EGL window surface from this handle.</summary>
    public nint NativeWindow => _window;

    public int PixelWidth { get; private set; }

    public int PixelHeight { get; private set; }

    public double DpiScale { get; private set; } = 1;

    /// <summary>
    /// Bumped every time a window is bound or dropped. The native window address can come back the same after
    /// the system frees and reallocates it, and the window size is often unchanged too, so identity has to carry
    /// something else: otherwise a returning window reuses GL resources made for the window that just went away,
    /// and the app comes back to a black screen.
    /// </summary>
    private ulong _generation = 1;

    public PlatformDisplayIdentity DisplayIdentity => new(_generation, 0, _window);

    /// <summary>Binds a new native window; returns true when its size or scale differs from the last one.</summary>
    internal bool Attach(nint window, int pixelWidth, int pixelHeight, double dpiScale)
    {
        bool changed = _window != window
            || PixelWidth != pixelWidth
            || PixelHeight != pixelHeight
            || Math.Abs(DpiScale - dpiScale) > 0.001;

        _generation++;
        _window = window;
        PixelWidth = Math.Max(0, pixelWidth);
        PixelHeight = Math.Max(0, pixelHeight);
        DpiScale = dpiScale > 0 ? dpiScale : 1;
        return changed;
    }

    internal void Detach()
    {
        EndFrame();
        _generation++;
        _window = 0;
        PixelWidth = 0;
        PixelHeight = 0;
    }

    /// <summary>
    /// Locks the window buffer for the frame. Android hands out one of a few buffers per lock, so locking
    /// per row would scatter a frame across buffers (it shows up as stripes); one lock per frame keeps it whole.
    /// </summary>
    public unsafe void BeginFrame()
    {
        if (_window == 0 || _locked)
        {
            return;
        }

        if (LibAndroid.ANativeWindow_lock(_window, out var buffer, 0) != 0 || buffer.Bits == 0)
        {
            return;
        }

        _bits = buffer.Bits;
        _stride = buffer.Stride;
        _bufferHeight = buffer.Height;
        _locked = true;
    }

    /// <summary>Copies BGRA rows into the locked buffer as RGBA_8888, top-down, opaque.</summary>
    /// <summary>The window buffer is RGBA_8888 and GLES reads frames back as RGBA, so rows are copied as they are.</summary>
    public bool WantsRgbaChannels => true;

    public unsafe void CopyRows(ReadOnlySpan<byte> rgba, int strideBytes, int x, int y, int width, int height)
    {
        if (!_locked || _bits == 0)
        {
            return;
        }

        int rows = Math.Min(height, Math.Max(0, Math.Min(_bufferHeight, PixelHeight) - y));
        int columns = Math.Min(width, Math.Max(0, Math.Min(_stride, PixelWidth) - x));
        if (rows <= 0 || columns <= 0)
        {
            return;
        }

        int bytes = columns * 4;
        for (int row = 0; row < rows; row++)
        {
            var source = rgba.Slice(row * strideBytes, bytes);
            byte* destination = (byte*)_bits + ((long)(y + row) * _stride + x) * 4;
            fixed (byte* start = source)
            {
                Buffer.MemoryCopy(start, destination, bytes, bytes);
            }

            // The window has no compositing of its own: whatever alpha the frame has, the buffer is opaque.
            // Scanning the alpha byte is a quarter of the work of writing all four, and a frame that is
            // already opaque - every frame the game draws - is left alone after that scan.
            bool opaque = true;
            for (int offset = 3; offset < bytes; offset += 4)
            {
                if (destination[offset] != 0xFF)
                {
                    opaque = false;
                    break;
                }
            }

            if (!opaque)
            {
                for (int offset = 3; offset < bytes; offset += 4)
                {
                    destination[offset] = 0xFF;
                }
            }
        }
    }

    /// <summary>Hands the frame to the display.</summary>
    public void EndFrame()
    {
        if (!_locked)
        {
            return;
        }

        _locked = false;
        _bits = 0;
        LibAndroid.ANativeWindow_unlockAndPost(_window);
    }
}
