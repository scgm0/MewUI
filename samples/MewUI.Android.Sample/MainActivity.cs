using global::Android.App;
using global::Android.Content.PM;
using global::Android.Util;
using global::Android.Views;

using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace MewUI.Android.Sample;

[Activity(
    Label = "MewUI",
    MainLauncher = true,
    Theme = "@android:style/Theme.Material.NoActionBar.Fullscreen",
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode
        | ConfigChanges.Density | ConfigChanges.KeyboardHidden | ConfigChanges.SmallestScreenSize)]
public sealed class MainActivity : Activity
{
    private const string Tag = "MewUIAndroid";

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        int sdk = (int)global::Android.OS.Build.VERSION.SdkInt;
        double density = Resources?.DisplayMetrics?.Density ?? 0;
        Log.Info(Tag, $"onCreate sdk={sdk} density={density:0.00}");

        Window?.AddFlags(WindowManagerFlags.KeepScreenOn);

        // Platform first: it owns the surface view and the frame clock. Backend second: it must match the
        // platform's surface kind or registration fails with a clear error.
        AndroidPlatform.Register(new AndroidPlatformOptions(this));
        MewVGAndroidBackend.Register();

        var builder = Aprillz.MewUI.Application.Create();
        builder.Options.ThemeMode = ThemeVariant.Dark;

        _ = builder
            .BuildMainWindow(() => new DemoWindow().Content(BuildContent()))
            .RunAsync();
    }

    protected override void OnResume()
    {
        base.OnResume();
        HideSystemBars();
    }

    private void HideSystemBars()
    {
        if (Window is not { } window)
        {
            return;
        }

        if (OperatingSystem.IsAndroidVersionAtLeast(30) && window.InsetsController is { } controller)
        {
            controller.SystemBarsBehavior = (int)WindowInsetsControllerBehavior.ShowTransientBarsBySwipe;
            controller.Hide(WindowInsets.Type.SystemBars());
            return;
        }

        if (window.DecorView is not { } decor)
        {
            return;
        }

#pragma warning disable CA1422 // API 24-29 fallback; 30+ uses the insets controller below.
        decor.SystemUiFlags = SystemUiFlags.LayoutStable
            | SystemUiFlags.LayoutHideNavigation
            | SystemUiFlags.LayoutFullscreen
            | SystemUiFlags.HideNavigation
            | SystemUiFlags.Fullscreen
            | SystemUiFlags.ImmersiveSticky;
#pragma warning restore CA1422
    }

    private static TextBlock NewCaption(string text)
        => new TextBlock().Text(text).FontSize(16);

    /// <summary>A tree that needs no text or images: panels, corners and a button that answers a tap.</summary>
    private Control BuildContent()
    {
        var title = new TextBlock().Text("MewUI on Android").FontSize(20);

        var accent = new Border()
            .Height(140)
            .CornerRadius(18)
            .Background(Color.FromArgb(255, 216, 138, 60));

        var counter = 0;
        var secondary = new Border()
            .Height(90)
            .CornerRadius(14)
            .Background(Color.FromArgb(255, 46, 74, 96));

        var button = new Aprillz.MewUI.Controls.Button()
            .Height(56)
            .CornerRadius(12)
            .Background(Color.FromArgb(255, 58, 62, 78))
            .Content(NewCaption("Tap me"));
        button.Click += () =>
        {
            // A tap cycles the swatches: proof that touch reaches the control tree and that the next
            // frame is drawn, without needing any text on screen.
            counter++;
            accent.Background((counter % 3) switch
            {
                1 => Color.FromArgb(255, 90, 170, 150),
                2 => Color.FromArgb(255, 170, 90, 140),
                _ => Color.FromArgb(255, 216, 138, 60),
            });
            secondary.Background((counter % 3) switch
            {
                1 => Color.FromArgb(255, 96, 60, 120),
                2 => Color.FromArgb(255, 60, 110, 120),
                _ => Color.FromArgb(255, 46, 74, 96),
            });
        };

        return new Border()
            .Padding(24)
            .Background(Color.FromArgb(255, 22, 24, 31))
            .Child(new StackPanel()
                .Vertical()
                .Spacing(14)
                .Children(title, accent, secondary, button));
    }
}
