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
        _ = DeepLinks.RunPendingAsync();
    }
}
