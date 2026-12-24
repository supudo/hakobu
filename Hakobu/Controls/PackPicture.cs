namespace Hakobu.Controls;

using Hakobu.Rendering;
using SkiaSharp;
using SkiaSharp.Views.Maui.Controls;

// A piece of pack art (Rendering/PackPictures) drawn to fill the view, cropped to its shape, never squeezed.
// The file follows the app's light or dark appearance and the board style, live: File is asked again when either
// changes. The bitmap is made off the UI thread at the view's pixel size; until it is ready the view is empty
// (its frame's background shows). Decoration: out of the accessibility tree.
public sealed class PackPicture : SKCanvasView {
    private readonly Func<bool, string?> _file;
    private bool _listening;

    // file: the art for the appearance (true: dark), or null for none.
    public PackPicture(Func<bool, string?> file) {
        _file = file;
        InputTransparent = true;
        AutomationProperties.SetIsInAccessibleTree(this, false);
        Loaded += (_, _) => Listen(true);
        Unloaded += (_, _) => Listen(false);
    }

    private void Listen(bool on) {
        if (on == _listening || Application.Current is not { } app) {
            return;
        }
        _listening = on;
        if (on) {
            app.RequestedThemeChanged += OnThemeChanged;
            AppSettings.Changed += OnSettingsChanged;
        } else {
            app.RequestedThemeChanged -= OnThemeChanged;
            AppSettings.Changed -= OnSettingsChanged;
        }
    }

    private void OnThemeChanged(object? sender, AppThemeChangedEventArgs e) => InvalidateSurface();

    // The board style may have changed (the free packs' _kami files).
    private void OnSettingsChanged() => Dispatcher.Dispatch(InvalidateSurface);

    protected override void OnPaintSurface(SkiaSharp.Views.Maui.SKPaintSurfaceEventArgs e) {
        base.OnPaintSurface(e);
        var canvas = e.Surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        bool dark = Application.Current?.RequestedTheme == AppTheme.Dark;
        if (_file(dark) is not { } path) {
            return;
        }
        int w = e.Info.Width, h = e.Info.Height;
        if (PackPictures.Ready(path, w, h) is { } image) {
            canvas.DrawImage(image, 0, 0, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
            return;
        }
        _ = DrawLaterAsync(path, w, h);
    }

    private async Task DrawLaterAsync(string path, int w, int h) {
        var image = await PackPictures.ImageAsync(path, w, h);
        if (image != null) {
            InvalidateSurface();
        }
    }
}
