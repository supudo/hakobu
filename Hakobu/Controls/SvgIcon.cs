namespace Hakobu.Controls;

using Hakobu.Rendering;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

// A 24 × 24 handoff icon (round 2.2 stroke), tinted with Color. With Tinted off it draws any SVG
// under Resources/Raw/Art as it is, e.g. Folder "mascot", Source "mascot_idle_down_light".
public sealed class SvgIcon : SKCanvasView {
    public static readonly BindableProperty SourceProperty = BindableProperty.Create(
        nameof(Source), typeof(string), typeof(SvgIcon), "", propertyChanged: (b, _, _) => ((SvgIcon)b).InvalidateSurface());

    public static readonly BindableProperty ColorProperty = BindableProperty.Create(
        nameof(Color), typeof(Color), typeof(SvgIcon), Colors.Black, propertyChanged: (b, _, _) => ((SvgIcon)b).InvalidateSurface());

    // Icon name without folder or extension, e.g. "ic_undo".
    public string Source { get => (string)GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public string Folder { get; set; } = "icons";
    public bool Tinted { get; set; } = true;
    public Color Color { get => (Color)GetValue(ColorProperty); set => SetValue(ColorProperty, value); }

    public SvgIcon() {
        WidthRequest = HeightRequest = 24;
        InputTransparent = true;
        AutomationProperties.SetIsInAccessibleTree(this, false);
    }

    protected override void OnPaintSurface(SKPaintSurfaceEventArgs e) {
        base.OnPaintSurface(e);
        e.Surface.Canvas.Clear(SKColors.Transparent);
        if (string.IsNullOrEmpty(Source)) {
            return;
        }

        var path = $"Art/{Folder}/{Source}.svg";
        if (!SvgCache.IsLoaded(path)) {
            return;
        }

        var color = Color.ToSKColor();
        int px = Math.Min(e.Info.Width, e.Info.Height);
        var img = Tinted ? SvgCache.Image(path, px, color.ToString(), SvgCache.Tint(color)) : SvgCache.Image(path, px);
        if (img == null) {
            return;
        }

        e.Surface.Canvas.DrawImage(img, (e.Info.Width - px) / 2f, (e.Info.Height - px) / 2f, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
    }
}
