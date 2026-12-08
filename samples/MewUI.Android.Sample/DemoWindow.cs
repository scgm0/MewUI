using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace MewUI.Android.Sample;

/// <summary>The one top-level window: full screen, dark, no system chrome of its own.</summary>
internal sealed class DemoWindow : Window
{
    public DemoWindow()
    {
        Title = "MewUI on Android";
        Background = Color.FromArgb(255, 22, 24, 31);
    }
}
