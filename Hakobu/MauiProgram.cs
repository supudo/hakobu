namespace Hakobu;

using Microsoft.Extensions.Logging;
using Microsoft.Maui.LifecycleEvents;
using SkiaSharp.Views.Maui.Controls.Hosting;

public static class MauiProgram {
    public static MauiApp CreateMauiApp() {
        // First, so a crash while the app starts is written down too (Services/CrashLogger).
        CrashLogger.Install();
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .UseSkiaSharp()
            // App icon shortcuts (Navigation/AppShortcuts): a tap goes through Navigation/DeepLinks. iOS hands quick
            // actions to the SceneDelegate instead.
            .ConfigureEssentials(essentials => essentials.OnAppAction(action => DeepLinks.Open(action.Id)))
            .ConfigureLifecycleEvents(events => {
#if IOS
                // StoreKit's transaction observer from the start, so purchases that finish outside the app (Ask to Buy,
                // interrupted purchases, Family Sharing, the App Store page) are delivered (Services/Purchases.StoreKit).
                events.AddiOS(ios => ios.FinishedLaunching((_, _) => {
                    Purchases.StartObserving();
                    return true;
                }));
#endif
            })
            .ConfigureFonts(fonts => {
                // M PLUS Rounded 1c (titles, Undo) and Atkinson Hyperlegible (body, counters), SIL OFL.
                fonts.AddFont("MPLUSRounded1c-Medium.ttf", "RoundedMedium");
                fonts.AddFont("MPLUSRounded1c-Bold.ttf", "RoundedBold");
                fonts.AddFont("MPLUSRounded1c-ExtraBold.ttf", "RoundedExtraBold");
                fonts.AddFont("AtkinsonHyperlegible-Regular.ttf", "Atkinson");
                fonts.AddFont("AtkinsonHyperlegible-Bold.ttf", "AtkinsonBold");
                fonts.AddFont("AtkinsonHyperlegible-Italic.ttf", "AtkinsonItalic");
                fonts.AddFont("AtkinsonHyperlegible-BoldItalic.ttf", "AtkinsonBoldItalic");
            });

#if DEBUG
        builder.Logging.AddDebug();
#endif

        return builder.Build();
    }
}
