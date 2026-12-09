namespace Aprillz.MewUI.Platform;

/// <summary>
/// A window surface that owns a native window handle an EGL window surface can be created from, so a GL
/// backend draws straight into the buffers the compositor scans out. Without it a backend renders into its
/// own framebuffer object and then reads the frame back on the CPU, which costs two full-screen passes per
/// frame - exactly what a 1080x2340 phone screen cannot afford.
/// </summary>
internal interface IEglWindowSurface : IWindowSurface
{
    /// <summary>
    /// Native window the EGL surface is created from: on Android, the <c>ANativeWindow*</c> borrowed from the
    /// view's <c>Surface</c>. Zero while the window has no surface.
    /// </summary>
    nint NativeWindow { get; }
}
