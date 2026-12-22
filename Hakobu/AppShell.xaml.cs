namespace Hakobu;

using Hakobu.Screens;

public partial class AppShell : Shell {
    public AppShell() {
        InitializeComponent();
        // Home is the root; Level select and Play are pushed on top of it (Navigation.PushAsync).
        Items.Add(new ShellContent {
            Title = "Hakobu",
            Route = "home",
            ContentTemplate = new DataTemplate(typeof(Home)),
        });
    }

    // A link that waited for the player to leave a game runs after the next navigation (Navigation/DeepLinks).
    protected override void OnNavigated(ShellNavigatedEventArgs args) {
        base.OnNavigated(args);
        // The screen named in a crash report (Services/CrashLogger).
        CrashLogger.Screen = CurrentPage?.GetType().Name ?? "";
        // Delayed until the page transition has ended: the link may push the kept page that was just popped
        // (Screens/PageCache), and pushing it while it is still leaving shows nothing.
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(400), () => _ = DeepLinks.RunPendingAsync());
    }
}
