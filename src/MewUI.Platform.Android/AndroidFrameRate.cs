using System.Runtime.InteropServices;

namespace Aprillz.MewUI.Platform.Android;

/// <summary>
/// Asks the compositor for a frame rate through <c>ANativeWindow_setFrameRate</c> (Android 11+). The window says how
/// fast it wants frames to go and SurfaceFlinger picks a display mode that matches; without it the app is paced at
/// whatever the panel defaults to, which on most phones is 60 Hz however quickly a frame is ready.
/// </summary>
/// <remarks>
/// The entry point only exists from API 30, so it is looked up once instead of bound with <c>DllImport</c>: on an
/// older device the lookup simply finds nothing and the rate stays with the system.
/// </remarks>
internal static class AndroidFrameRate
{
    /// <summary>FRAME_RATE_COMPATIBILITY_DEFAULT: the frame rate is a hint, not a fixed cadence.</summary>
    private const int CompatibilityDefault = 0;

    private delegate void SetFrameRate(nint window, float frameRate, int compatibility);

    private static SetFrameRate? _setFrameRate;
    private static bool _resolved;
    private static bool _requested;

    internal static void Request(nint window, double frameRate)
    {
        if (window == 0 || frameRate <= 0 || Resolve() is not { } setFrameRate)
        {
            return;
        }

        setFrameRate(window, (float)frameRate, CompatibilityDefault);
        if (!_requested)
        {
            _requested = true;
            Console.Error.WriteLine($"[MewUI] present: asked for {frameRate:0} fps");
        }
    }

    private static SetFrameRate? Resolve()
    {
        if (_resolved)
        {
            return _setFrameRate;
        }

        _resolved = true;

        if (NativeLibrary.TryLoad("libandroid.so", out nint library)
            && NativeLibrary.TryGetExport(library, "ANativeWindow_setFrameRate", out nint address))
        {
            _setFrameRate = Marshal.GetDelegateForFunctionPointer<SetFrameRate>(address);
            Console.Error.WriteLine("[MewUI] present: ANativeWindow_setFrameRate available");
        }

        return _setFrameRate;
    }
}
