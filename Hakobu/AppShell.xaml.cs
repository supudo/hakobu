namespace Hakobu;

using Hakobu.Screens;

public partial class AppShell : Shell {
    public AppShell() {
        InitializeComponent();
        // Only the gameplay screen exists in this phase.
        Items.Add(new ShellContent {
            Title = "Play",
            Route = "play",
            ContentTemplate = new DataTemplate(typeof(Play)),
        });
    }
}
