using Android.App;
using Android.Content.PM;
using Android.OS;
using Android.Util;
using Android.Views;

namespace MewUISpike;

[Activity(
    Label = "MewUI Spike",
    MainLauncher = true,
    Theme = "@android:style/Theme.Material.NoActionBar.Fullscreen",
    // Rotation must not recreate the activity: the probe is about the surface coming and going,
    // not about process restarts.
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode
        | ConfigChanges.Density | ConfigChanges.KeyboardHidden | ConfigChanges.SmallestScreenSize)]
public sealed class MainActivity : Activity
{
    private const string Tag = "MewUISpike";

    private SpikeSurfaceView? _view;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        Log.Info(Tag, $"activity onCreate sdk={Build.VERSION.SdkInt} density={(Resources?.DisplayMetrics?.Density ?? 0):0.00} dpi={(Resources?.DisplayMetrics?.DensityDpi ?? 0)}");

        Window?.AddFlags(WindowManagerFlags.KeepScreenOn);
        _view = new SpikeSurfaceView(this);
        SetContentView(_view);
    }

    protected override void OnResume()
    {
        base.OnResume();
        Log.Info(Tag, "activity onResume");
        HideSystemBars();
    }

    protected override void OnPause()
    {
        Log.Info(Tag, "activity onPause");
        base.OnPause();
    }

    private void HideSystemBars()
    {
        if (Window?.DecorView is not { } decor)
        {
            return;
        }

        decor.SystemUiVisibility = (StatusBarVisibility)(
            (int)SystemUiFlags.LayoutStable
            | (int)SystemUiFlags.LayoutHideNavigation
            | (int)SystemUiFlags.LayoutFullscreen
            | (int)SystemUiFlags.HideNavigation
            | (int)SystemUiFlags.Fullscreen
            | (int)SystemUiFlags.ImmersiveSticky);
    }
}
