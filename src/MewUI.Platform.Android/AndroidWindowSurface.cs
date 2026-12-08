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
internal sealed class AndroidWindowSurface : ICpuFramebufferWindowSurface
{
    private nint _window;
    private nint _bits;
    private int _stride;
    private int _bufferHeight;
    private bool _locked;

    public nint Handle => _window;

    public int PixelWidth { get; private set; }

    public int PixelHeight { get; private set; }

    public double DpiScale { get; private set; } = 1;

    /// <summary>Binds a new native window; returns true when its size or scale differs from the last one.</summary>
    internal bool Attach(nint window, int pixelWidth, int pixelHeight, double dpiScale)
    {
        bool changed = _window != window
            || PixelWidth != pixelWidth
            || PixelHeight != pixelHeight
            || Math.Abs(DpiScale - dpiScale) > 0.001;

        _window = window;
        PixelWidth = Math.Max(0, pixelWidth);
        PixelHeight = Math.Max(0, pixelHeight);
        DpiScale = dpiScale > 0 ? dpiScale : 1;
        return changed;
    }

    internal void Detach()
    {
        EndFrame();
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

        LibAndroid.ANativeWindow_setBuffersGeometry(_window, PixelWidth, PixelHeight, LibAndroid.WINDOW_FORMAT_RGBA_8888);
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
    public unsafe void CopyRows(ReadOnlySpan<byte> bgra, int strideBytes, int x, int y, int width, int height)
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

        for (int row = 0; row < rows; row++)
        {
            var source = bgra.Slice(row * strideBytes, columns * 4);
            byte* destination = (byte*)_bits + ((long)(y + row) * _stride + x) * 4;
            for (int i = 0; i < columns; i++)
            {
                destination[i * 4 + 0] = source[i * 4 + 2];
                destination[i * 4 + 1] = source[i * 4 + 1];
                destination[i * 4 + 2] = source[i * 4 + 0];
                destination[i * 4 + 3] = 0xFF;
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
