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
}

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

    public static ApplicationBuilder UseAndroid(this ApplicationBuilder builder, AndroidPlatformOptions options)
    {
        ArgumentNullException.ThrowIfNull(builder);

        Register(options);

        return builder;
    }
}
