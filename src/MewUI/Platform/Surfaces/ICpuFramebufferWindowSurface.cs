namespace Aprillz.MewUI.Platform;

/// <summary>
/// A window surface whose pixels the CPU writes, like a mapped fbdev device or an Android
/// <c>ANativeWindow</c> locked for direct access. A graphics backend renders elsewhere and copies the
/// changed rows in with <see cref="CopyRows"/>, so this works with any backend that can read a frame back.
/// </summary>
internal interface ICpuFramebufferWindowSurface : IWindowSurface
{
    /// <summary>
    /// Copies BGRA rows (top-down, premultiplied, alpha ignored) into the surface rectangle at
    /// <paramref name="x"/>, <paramref name="y"/>. The surface does its own pixel-format layout.
    /// </summary>
    void CopyRows(ReadOnlySpan<byte> bgra, int strideBytes, int x, int y, int width, int height);

    /// <summary>Waits for the next vertical blank where the device reports it; returns at once otherwise.</summary>
    void WaitForVerticalBlank() { }

    /// <summary>
    /// Opens the frame's access to the buffer. Called once before the rows of a frame are copied, so a
    /// surface that has to lock a buffer (Android's ANativeWindow) locks once per frame instead of per row.
    /// </summary>
    void BeginFrame() { }

    /// <summary>Closes the frame's access and hands the buffer to the display.</summary>
    void EndFrame() { }
}
