using Aprillz.MewUI.Native;
using Aprillz.MewUI.Platform;

namespace Aprillz.MewUI.Rendering.OpenGL;

/// <summary>
/// Draws into the window's own buffers through an EGL window surface and presents with <c>eglSwapBuffers</c>:
/// the frame never leaves the GPU, so there is no read-back and no CPU copy between drawing and the screen.
/// </summary>
internal sealed class EglWindowOpenGLWindowResources : FramebufferOpenGLWindowResources
{
    private nint _eglSurface;
    private readonly bool _tracksBufferAge;

    private EglWindowOpenGLWindowResources(FramebufferEglDevice device, nint context, nint eglSurface, bool tracksBufferAge)
        : base(device, context)
    {
        _eglSurface = eglSurface;
        _tracksBufferAge = tracksBufferAge;
    }

    // The swap chain owns the buffers, so a frame cannot be drawn over the previous one: it is drawn whole,
    // unless the driver tells how old the buffer handed to this frame is (EGL_EXT_buffer_age), in which case a
    // retained frame only redraws what changed since then - and the swap still costs nothing extra.
    public override bool DrawsInPlace => false;

    public override bool TracksBufferAge => _tracksBufferAge;

    public override bool TargetIsTopDown => false;

    public static EglWindowOpenGLWindowResources Create(FramebufferEglDevice device, IEglWindowSurface surface)
    {
        nint nativeWindow = surface.NativeWindow;
        if (nativeWindow == 0)
        {
            throw new InvalidOperationException("EGL: the window surface has no native window to draw into.");
        }

        nint eglSurface = LibEgl.eglCreateWindowSurface(device.Display, device.Config, nativeWindow, null);
        if (eglSurface == LibEgl.EGL_NO_SURFACE)
        {
            throw new InvalidOperationException(
                $"EGL: eglCreateWindowSurface on {surface.PixelWidth}x{surface.PixelHeight} failed (0x{LibEgl.eglGetError():X}).");
        }

        nint context = LibEgl.eglCreateContext(device.Display, device.Config, device.WorkerContext,
            FramebufferEglDevice.ContextAttributes(device.IsGles));
        if (context == LibEgl.EGL_NO_CONTEXT)
        {
            int error = LibEgl.eglGetError();
            LibEgl.eglDestroySurface(device.Display, eglSurface);
            throw new InvalidOperationException($"EGL: window context creation failed (0x{error:X}).");
        }

        if (!LibEgl.eglMakeCurrent(device.Display, eglSurface, eglSurface, context))
        {
            int error = LibEgl.eglGetError();
            LibEgl.eglDestroyContext(device.Display, context);
            LibEgl.eglDestroySurface(device.Display, eglSurface);
            throw new InvalidOperationException($"EGL: eglMakeCurrent on the window surface failed (0x{error:X}).");
        }

        // Present at the display's pace instead of running ahead of it.
        LibEgl.eglSwapInterval(device.Display, 1);

        bool bufferAge = LibEgl.HasExtension(device.Display, "EGL_EXT_buffer_age");
        return new EglWindowOpenGLWindowResources(device, context, eglSurface, bufferAge);
    }

    /// <summary>The window brings its own buffers, so a frame needs no target of its own.</summary>
    public override void AcquireFrameTarget()
    {
    }

    public override int QueryBufferAge()
        => _tracksBufferAge && LibEgl.eglQuerySurface(Device.Display, _eglSurface, LibEgl.EGL_BUFFER_AGE_EXT, out int age)
            ? Math.Max(1, age)
            : 0;

    public override void BindFrameTarget() => OpenGLExt.BindFramebuffer(OpenGLExt.GL_FRAMEBUFFER, 0);

    public override void Present(IReadOnlyList<PixelArea>? areas)
    {
        if (_eglSurface == LibEgl.EGL_NO_SURFACE)
        {
            return;
        }

        // Blocks until the display takes the frame (swap interval 1): that wait is the display pacing the app,
        // not work this code could avoid.
        if (!LibEgl.eglSwapBuffers(Device.Display, _eglSurface))
        {
            // The window went away under us (the activity is being torn down): the next frame gets a new surface.
            Console.Error.WriteLine($"[MewUI] eglSwapBuffers failed (0x{LibEgl.eglGetError():X}); waiting for a new window surface.");
        }
    }

    public override void MakeCurrent()
    {
        if (_eglSurface != LibEgl.EGL_NO_SURFACE
            && LibEgl.eglMakeCurrent(Device.Display, _eglSurface, _eglSurface, NativeContext))
        {
            return;
        }

        // The window is gone (or never bound): fall back to the offscreen surface so cleanup still runs.
        base.MakeCurrent();
    }

    protected override void DeleteFrameTargets()
    {
        if (_eglSurface != LibEgl.EGL_NO_SURFACE)
        {
            LibEgl.eglDestroySurface(Device.Display, _eglSurface);
            _eglSurface = LibEgl.EGL_NO_SURFACE;
        }
    }
}
