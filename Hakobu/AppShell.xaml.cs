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
}
