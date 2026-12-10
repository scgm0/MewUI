using global::Android.App;

using Aprillz.MewUI.Input;
using Aprillz.MewUI.Platform;
using Aprillz.MewUI.Platform.Android;

namespace Aprillz.MewUI;

/// <summary>What the Android host needs from the application process.</summary>
public sealed class AndroidPlatformOptions
{
    public AndroidPlatformOptions(Activity activity)
    {
        ArgumentNullException.ThrowIfNull(activity);
        Activity = activity;
    }

    /// <summary>The activity whose content view becomes the MewUI window.</summary>
    public Activity Activity { get; }

    /// <summary>
    /// Frame rate this window asks the compositor for, in frames per second; 0 leaves it to the system.
    /// </summary>
    /// <remarks>
    /// Off by default: <c>ANativeWindow_setFrameRate</c> is a hint that some compositors act on in ways we cannot
    /// test here, and the frame rate is not what limits a MewUI frame anyway. Apps that want the panel's high
    /// refresh rate set 120 here (Android 11+).
    /// </remarks>
    public double FrameRate { get; init; }

    /// <summary>
    /// Presents frames with <c>eglSwapBuffersWithDamage</c> so the compositor only takes the areas a frame changed.
    /// </summary>
    /// <remarks>
    /// Off by default. Drivers that advertise <c>EGL_KHR_swap_buffers_with_damage</c> do not all composite the
    /// reported areas consistently - on some phones the whole window comes back black - so this is opt-in and
    /// falls back to a plain swap as soon as one damage swap fails.
    /// </remarks>
    public bool PresentWithDamage { get; init; }
}

/// <summary>A frame on this host, split into the three things it actually spends time on.</summary>
/// <param name="WorkItemsMs">Dispatcher work: layout invalidation, timers, queued callbacks.</param>
/// <param name="PulseMs">Deciding whether anything needs a frame at all.</param>
/// <param name="RenderMs">The window's own render, including the swap.</param>
/// <param name="TotalMs">The three added up.</param>
public readonly record struct FramePhases(double WorkItemsMs, double PulseMs, double RenderMs, double TotalMs);

/// <summary>
/// Registers the Android platform host: one full-screen window on a <c>SurfaceView</c>, frames paced by
/// the display's Choreographer, touch and hover from <c>MotionEvent</c>.
/// </summary>
public static class AndroidPlatform
{
    public static string PlatformIdentifier => AndroidPlatformHost.PlatformIdentifier;

    public static void Register(AndroidPlatformOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        // The screen is the only surface, so popups, menus, dialogs and drag previews have to live inside it.
        PopupManager.PreferNativePopups = false;
        WindowDragDropRouter.PreferNativePreviewWindow = false;
        Window.PreferNativeDialogWindows = false;

        Application.RegisterPlatformHost(
            () => new AndroidPlatformHost(options),
            PlatformSurfaceKind.Android,
            PlatformIdentifier,
            "sans-serif");
    }

    /// <summary>
    /// True while a host is already running in this process. An activity that is destroyed and recreated
    /// while the process lives must not start a second one; it calls <see cref="Reattach"/> instead.
    /// </summary>
    public static bool IsRunning => AndroidPlatformHost.Active != null;

    /// <summary>Puts the running window on <paramref name="activity"/>, keeping its content and state.</summary>
    public static void Reattach(Activity activity)
    {
        ArgumentNullException.ThrowIfNull(activity);

        if (AndroidPlatformHost.Active is not { } host)
        {
            throw new InvalidOperationException("No Android host is running in this process; call Register first.");
        }

        host.Reattach(activity);
    }

    /// <summary>
    /// Re-reads the window insets. Hiding the system bars does not always make Android dispatch a new
    /// set on older versions; call this after changing them so the content follows immediately.
    /// </summary>
    public static void RefreshInsets() => AndroidPlatformHost.Active?.RefreshInsets();

    /// <summary>
    /// The most recent frame split into dispatcher work, animation pulse and render. Every build has this,
    /// unlike <see cref="Window.LastFramePerformanceStats"/>, which only fills in when the framework itself
    /// renders the frame and the DevTools are on.
    /// </summary>
    public static FramePhases LastFramePhases => AndroidPlatformHost.Active?.LastFramePhases ?? default;

    /// <summary>Changes the frame rate the window asks the compositor for; 0 leaves it to the system.</summary>
    public static void SetFrameRate(double frameRate) => AndroidPlatformHost.Active?.SetFrameRate(frameRate);

    public static ApplicationBuilder UseAndroid(this ApplicationBuilder builder, AndroidPlatformOptions options)
    {
        ArgumentNullException.ThrowIfNull(builder);

        Register(options);

        return builder;
    }
}
