namespace Hakobu;

using Microsoft.Extensions.Logging;
using SkiaSharp.Views.Maui.Controls.Hosting;

public static class MauiProgram {
    public static MauiApp CreateMauiApp() {
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .UseSkiaSharp()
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
