namespace Hakobu;

public partial class App : Application {
    public App() {
        InitializeComponent();
        ApplyAppearance();
        AppSettings.Changed += ApplyAppearance;
        RequestedThemeChanged += (_, _) => SystemBars.Apply();
    }

    protected override Window CreateWindow(IActivationState? activationState) {
        var window = new Window(new AppShell()) { Title = "Hakobu" };
#if WINDOWS
        // A phone-shaped window by default, so the desktop build matches the mockups.
        window.Width = 430;
        window.Height = 900;
#endif
        return window;
    }

    private void ApplyAppearance() {
        UserAppTheme = AppSettings.Appearance switch {
            Appearance.Light => AppTheme.Light,
            Appearance.Dark => AppTheme.Dark,
            _ => AppTheme.Unspecified,
        };
        SystemBars.Apply();
    }
}
