using Aprillz.MewUI.Platform;
using Aprillz.MewUI.Rendering.MewVG;

namespace Aprillz.MewUI;

/// <summary>
/// Runs the MewVG framebuffer factory on Android. Nothing in the renderer changes: it renders into an
/// offscreen EGL/GLES3 context and hands rows to the window surface, which is
/// <see cref="ICpuFramebufferWindowSurface"/> on both Linux fbdev and Android's locked window buffer.
/// A GLES window-surface backend (rendering straight into <c>eglCreateWindowSurface</c>) is the next step.
/// </summary>
public static class MewVGAndroidBackend
{
    public static string BackendIdentifier => MewVGFramebufferGraphicsFactory.BackendIdentifier;

    public static void Register()
    {
        AndroidSonames.Install();
        Application.RegisterGraphicsFactory(
            static () => new MewVGFramebufferGraphicsFactory(),
            PlatformSurfaceKind.Android,
            "MewVG.Android");
    }

    public static ApplicationBuilder UseMewVGAndroid(this ApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        Register();

        return builder;
    }
}
