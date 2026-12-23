namespace Hakobu;

using Hakobu.Screens;

public partial class App : Application {
    public App() {
        InitializeComponent();
        Purchases.MoveOutOfBackup();
        // The Statistics screen's move and time counters: the day they began (Services/AchievementBook).
        AchievementBook.StartCounters();
        ApplyAppearance();
        AppSettings.Changed += ApplyAppearance;
        RequestedThemeChanged += (_, _) => SystemBars.Apply();
    }

    protected override Window CreateWindow(IActivationState? activationState) {
        // Pages kept for an earlier window can't be shown in this one (Screens/PageCache).
        PageCache.Clear();
        var window = new Window(new AppShell()) { Title = "Hakobu" };
        // Sound effects (Services/Sfx): loaded once off the UI thread; nothing in the background.
        Sfx.Load();
        // Going to the background: the app icon follows the Settings choice (Android switches its launcher entry only
        // now, Services/AppIcons), and the app shortcuts and the widget are brought up to date
        // (Navigation/AppShortcuts, Services/WidgetPublisher). Coming back: the widget again (the day may have changed) and the
        // store's purchases.
        window.Stopped += (_, _) => {
            Sfx.Release();
            // The play counters kept in memory, in case the app is closed in the background.
            AchievementBook.Flush();
            _ = AppIcons.ApplyAsync();
            AppShortcuts.Request(TimeSpan.Zero);
            WidgetPublisher.Request(TimeSpan.Zero);
        };
        window.Resumed += (_, _) => {
            Sfx.Load();
            // The system's reduce-motion setting may have changed while the app was away.
            AppSettings.RefreshSystemMotion();
            WidgetPublisher.Request();
            // A pending purchase may have gone through, or a refund come in (Services/Purchases).
            Purchases.OnResumed();
        };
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
