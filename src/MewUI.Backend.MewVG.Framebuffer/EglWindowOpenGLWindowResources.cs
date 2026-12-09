using Aprillz.MewUI.Native;
using Aprillz.MewUI.Platform;

namespace Aprillz.MewUI.Rendering.OpenGL;

/// <summary>
/// Draws into the window through an EGL window surface and presents with <c>eglSwapBuffers</c>, so a frame never
/// leaves the GPU: no read-back, no CPU copy. When the driver reports buffer age the frame goes straight into the
/// window buffer and only what changed since that buffer was last shown is redrawn. Without it the window buffers
/// cannot be painted over (their contents after a swap are undefined), so the frame is drawn into a framebuffer
/// object this class keeps and blitted to the window whole - still a GPU copy, still no read-back - and only the
/// changed areas are redrawn into it.
/// </summary>
internal sealed unsafe class EglWindowOpenGLWindowResources : FramebufferOpenGLWindowResources
{
    private nint _eglSurface;
    private readonly bool _tracksBufferAge;
    private readonly int _width;
    private readonly int _height;
    private uint _texture;
    private uint _fbo;

    private EglWindowOpenGLWindowResources(
        FramebufferEglDevice device,
        nint context,
        nint eglSurface,
        int width,
        int height,
        bool tracksBufferAge,
        uint texture,
        uint fbo)
        : base(device, context)
    {
        _eglSurface = eglSurface;
        _width = width;
        _height = height;
        _tracksBufferAge = tracksBufferAge;
        _texture = texture;
        _fbo = fbo;
    }

    /// <summary>True when frames are kept in this class's own target; the window's own buffers never keep one.</summary>
    public override bool DrawsInPlace => _fbo != 0;

    public override bool TracksBufferAge => _tracksBufferAge;

    public override bool TargetIsTopDown => false;

    public static EglWindowOpenGLWindowResources Create(FramebufferEglDevice device, IEglWindowSurface surface)
    {
        nint nativeWindow = surface.NativeWindow;
        if (nativeWindow == 0)
        {
            throw new InvalidOperationException("EGL: the window surface has no native window to draw into.");
        }

        int width = Math.Max(1, surface.PixelWidth);
        int height = Math.Max(1, surface.PixelHeight);

        nint eglSurface = LibEgl.eglCreateWindowSurface(device.Display, device.Config, nativeWindow, null);
        if (eglSurface == LibEgl.EGL_NO_SURFACE)
        {
            throw new InvalidOperationException(
                $"EGL: eglCreateWindowSurface on {width}x{height} failed (0x{LibEgl.eglGetError():X}).");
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
        uint texture = 0;
        uint fbo = 0;
        try
        {
            if (!bufferAge)
            {
                (texture, fbo) = CreateFrameTarget(width, height);
            }

            return new EglWindowOpenGLWindowResources(device, context, eglSurface, width, height, bufferAge, texture, fbo);
        }
        catch
        {
            LibEgl.eglDestroyContext(device.Display, context);
            LibEgl.eglDestroySurface(device.Display, eglSurface);
            throw;
        }
    }

    private static (uint Texture, uint Fbo) CreateFrameTarget(int width, int height)
    {
        GL.GenTextures(1, out uint texture);
        GL.BindTexture(GL.GL_TEXTURE_2D, texture);
        GL.TexParameteri(GL.GL_TEXTURE_2D, GL.GL_TEXTURE_MIN_FILTER, (int)GL.GL_NEAREST);
        GL.TexParameteri(GL.GL_TEXTURE_2D, GL.GL_TEXTURE_MAG_FILTER, (int)GL.GL_NEAREST);
        GL.TexImage2D(GL.GL_TEXTURE_2D, 0, (int)GL.GL_RGBA, width, height, 0, GL.GL_RGBA, GL.GL_UNSIGNED_BYTE, 0);

        uint fbo = 0;
        OpenGLExt.GenFramebuffers(1, &fbo);
        OpenGLExt.BindFramebuffer(OpenGLExt.GL_FRAMEBUFFER, fbo);
        OpenGLExt.FramebufferTexture2D(OpenGLExt.GL_FRAMEBUFFER, OpenGLExt.GL_COLOR_ATTACHMENT0, GL.GL_TEXTURE_2D, texture, 0);
        CheckFrameTargetComplete(width, height);
        ClearFrameTarget();
        return (texture, fbo);
    }

    /// <summary>The window brings its own buffers, so a kept frame needs nothing acquired.</summary>
    public override void AcquireFrameTarget()
    {
    }

    public override int QueryBufferAge()
        => _tracksBufferAge && LibEgl.eglQuerySurface(Device.Display, _eglSurface, LibEgl.EGL_BUFFER_AGE_EXT, out int age)
            ? Math.Max(1, age)
            : 0;

    public override void BindFrameTarget() => OpenGLExt.BindFramebuffer(OpenGLExt.GL_FRAMEBUFFER, _fbo);

    public override void Present(IReadOnlyList<PixelArea>? areas)
    {
        if (_eglSurface == LibEgl.EGL_NO_SURFACE)
        {
            return;
        }

        if (_fbo != 0)
        {
            // The kept frame is complete; the window's buffer is not, so it gets the whole of it. Redrawing only the
            // changed areas already happened in the kept target, which is what makes this a plain blit.
            OpenGLExt.BindFramebuffer(OpenGLExt.GL_READ_FRAMEBUFFER, _fbo);
            OpenGLExt.BindFramebuffer(OpenGLExt.GL_DRAW_FRAMEBUFFER, 0);
            OpenGLExt.BlitFramebuffer(0, 0, _width, _height, 0, 0, _width, _height,
                GL.GL_COLOR_BUFFER_BIT, OpenGLExt.GL_NEAREST);
            OpenGLExt.BindFramebuffer(OpenGLExt.GL_FRAMEBUFFER, 0);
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
        if (_fbo != 0)
        {
            uint fbo = _fbo;
            OpenGLExt.DeleteFramebuffers(1, &fbo);
            _fbo = 0;
        }

        if (_texture != 0)
        {
            uint texture = _texture;
            GL.DeleteTextures(1, ref texture);
            _texture = 0;
        }

        if (_eglSurface != LibEgl.EGL_NO_SURFACE)
        {
            LibEgl.eglDestroySurface(Device.Display, _eglSurface);
            _eglSurface = LibEgl.EGL_NO_SURFACE;
        }
    }
}
