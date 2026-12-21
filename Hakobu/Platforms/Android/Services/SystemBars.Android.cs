namespace Hakobu.Services;

using Android.Content.Res;
using AndroidX.Core.View;

public static partial class SystemBars {
    // How far the in-app dialog's scrim covers the bars, 0 to 1 (Controls/Sheet).
    private static double _dim;

    public static partial void Dim(double amount) {
        _dim = Math.Clamp(amount, 0, 1);
        Apply();
    }

    public static partial void Apply() {
        if (Platform.CurrentActivity is { } activity) {
            ApplyToWindow(activity.Window, activity.Resources?.Configuration);
        }
    }

    // Status and navigation bars in the page colour, icons dark on light and light on dark.
    public static void ApplyToWindow(Android.Views.Window? window, Configuration? config) {
        if (window is null) {
            return;
        }

        // The app's theme (the Appearance setting may override the phone's); the configuration before the app is up
        bool dark = Application.Current is { } app
            ? app.RequestedTheme == AppTheme.Dark
            : (config?.UiMode & UiMode.NightMask) == UiMode.NightYes;
        // BackgroundLight / BackgroundDark in Resources/Styles/HakobuColors.xaml, under the scrim
        // (ScrimLight rgba(18,23,19,.45), ScrimDark rgba(0,0,0,.6)) as far as it is shown
        var page = Blend(dark ? 0x12_17_13 : 0xCC_D5_BA, dark ? 0x00_00_00 : 0x12_17_13, (dark ? .6 : .45) * _dim);
        // Window background in the page colour: shows between splash and the first page instead of black or white
        window.SetBackgroundDrawable(new Android.Graphics.Drawables.ColorDrawable(page));
        if (!OperatingSystem.IsAndroidVersionAtLeast(35)) {
#pragma warning disable CA1422 // obsolete on API 35+, guarded above
            window.SetStatusBarColor(page);
            window.SetNavigationBarColor(page);
#pragma warning restore CA1422
        }
        if (WindowCompat.GetInsetsController(window, window.DecorView) is { } insets) {
            insets.AppearanceLightStatusBars = !dark;
            insets.AppearanceLightNavigationBars = !dark;
        }
    }

    private static Android.Graphics.Color Blend(int under, int over, double alpha) {
        static int Mix(int a, int b, double t) => (int)Math.Round(a + (b - a) * t);
        int r = Mix(under >> 16 & 0xFF, over >> 16 & 0xFF, alpha);
        int g = Mix(under >> 8 & 0xFF, over >> 8 & 0xFF, alpha);
        int b = Mix(under & 0xFF, over & 0xFF, alpha);
        return Android.Graphics.Color.Rgb(r, g, b);
    }
}
