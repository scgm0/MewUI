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
    private bool _presentsWithDamage;
    private static bool _reportedRenderer;

    /// <summary>
    /// How many frames ago the kept target was last drawn, for the case where the driver has no buffer age. A
    /// freshly created target holds nothing, so it reports 0 and the first frame covers the whole of it; after
    /// that its contents are the frame just presented, so 1 and only the changed areas are redrawn. Guessing 1
    /// from the start leaves everything outside the first frame's changed areas black - which is what a window
    /// that came back from the background showed.
    /// </summary>
    private int _keptAge;


    private EglWindowOpenGLWindowResources(
        FramebufferEglDevice device,
        nint context,
        nint eglSurface,
        int width,
        int height,
        bool tracksBufferAge,
        uint texture,
        uint fbo,
        bool presentsWithDamage)
        : base(device, context)
    {
        _eglSurface = eglSurface;
        _width = width;
        _height = height;
        _tracksBufferAge = tracksBufferAge;
        _texture = texture;
        _fbo = fbo;
        _presentsWithDamage = presentsWithDamage;
    }

    /// <summary>True when frames are kept in this class's own target; the window's own buffers never keep one.</summary>
    public override bool DrawsInPlace => _fbo != 0;

    public override bool TracksBufferAge => _tracksBufferAge || _fbo != 0;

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

        // EGL_EXT_buffer_age cannot be trusted for an Android window surface: the emulator advertises it and then
        // hands out buffers whose contents are not what the age claims, which shows up as large black areas after
        // the window comes back from the background. The kept-target path below is correct on every driver and
        // only costs one blit per frame, so it is the default; the buffer-age path stays behind a switch.
        bool bufferAge = Environment.GetEnvironmentVariable("MEWUI_EGL_BUFFER_AGE") == "1"
            && LibEgl.HasExtension(device.Display, "EGL_EXT_buffer_age");
        uint texture = 0;
        uint fbo = 0;
        try
        {
            if (!bufferAge)
            {
                (texture, fbo) = CreateFrameTarget(width, height);
            }

            // Once per process: a phone-only rendering problem is nearly always a driver one, and the log is the
            // only way to know which driver a report is about.
            if (!_reportedRenderer)
            {
                _reportedRenderer = true;
                Console.Error.WriteLine(
                    $"[MewUI] present: {GL.GetVendorString()} / {GL.GetRendererString()} / {GL.GetVersionString()}"
                    + $", damage {surface.PresentsWithDamage}, buffer age {bufferAge}");
            }

            return new EglWindowOpenGLWindowResources(
                device, context, eglSurface, width, height, bufferAge, texture, fbo, surface.PresentsWithDamage);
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
    {
        if (_tracksBufferAge
            && LibEgl.eglQuerySurface(Device.Display, _eglSurface, LibEgl.EGL_BUFFER_AGE_EXT, out int age))
        {
            return Math.Max(1, age);
        }

        return _fbo != 0 ? _keptAge : 0;
    }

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
            _keptAge = 1;
        }

        // Blocks until the display takes the frame (swap interval 1): that wait is the display pacing the app,
        // not work this code could avoid. The blit above wrote the whole of the window buffer, so the buffer holds
        // a complete frame and only the areas this frame changed need to reach the compositor; a driver without the
        // damage swap gets the plain one.
        bool swapped = false;
        if (_presentsWithDamage)
        {
            if (EglSwapWithDamage.TrySwap(Device.Display, _eglSurface, areas, out swapped))
            {
                if (!swapped)
                {
                    // A driver that refuses the damage swap cannot be trusted with the next one either: give the
                    // feature up for the rest of the session instead of presenting nothing every frame.
                    _presentsWithDamage = false;
                    Console.Error.WriteLine(
                        "[MewUI] present: eglSwapBuffersWithDamage failed; falling back to eglSwapBuffers");
                    swapped = LibEgl.eglSwapBuffers(Device.Display, _eglSurface);
                }
            }
            else
            {
                _presentsWithDamage = false;
                swapped = LibEgl.eglSwapBuffers(Device.Display, _eglSurface);
            }
        }
        else
        {
            swapped = LibEgl.eglSwapBuffers(Device.Display, _eglSurface);
        }

        if (!swapped)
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
