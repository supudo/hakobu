namespace Hakobu.Rendering;

using SkiaSharp;
using Svg.Skia;

// Loads SVG art from the app package once, and rasterises each picture once per pixel size (and tint).
// Nothing parses SVG while drawing a frame.
public static class SvgCache {
    private static readonly Dictionary<string, string> Sources = [];
    private static readonly Dictionary<string, SKPicture> Pictures = [];
    private static readonly Dictionary<(string key, int px), SKImage> Images = [];

    // Reads the SVG files into memory. Call once before drawing, from the UI thread: the files are read one
    // after another on the thread pool (a cold start keeps the UI thread busy; reading them all at once slowed
    // the first frame), and stored back on the caller's thread.
    public static async Task PreloadAsync(IEnumerable<string> paths) {
        var missing = paths.Where(p => !Sources.ContainsKey(p)).Distinct().ToList();
        if (missing.Count == 0) {
            return;
        }
        var texts = await Task.Run(async () => {
            var read = new string[missing.Count];
            for (int i = 0; i < missing.Count; i++) {
                await using var stream = await FileSystem.OpenAppPackageFileAsync(missing[i]);
                using var reader = new StreamReader(stream);
                read[i] = await reader.ReadToEndAsync();
            }
            return read;
        });
        for (int i = 0; i < missing.Count; i++) {
            Sources.TryAdd(missing[i], texts[i]);
        }
    }

    public static bool IsLoaded(string path) => Sources.ContainsKey(path);

    // The picture for an SVG. transform lets a caller derive a variant
    // (a tint, closed eyes) under its own variant key.
    public static SKPicture? Picture(string path, string variant = "", Func<string, string>? transform = null) {
        var key = path + "|" + variant;
        if (Pictures.TryGetValue(key, out var pic)) {
            return pic;
        }

        if (!Sources.TryGetValue(path, out var xml)) {
            return null;
        }

        if (transform != null) {
            xml = transform(xml);
        }

        var svg = new SKSvg();
        svg.FromSvg(xml);
        if (svg.Picture == null) {
            return null;
        }

        Pictures[key] = svg.Picture;
        return svg.Picture;
    }

    // The SVG drawn into a square bitmap of px pixels, cached. For small, fixed sizes (icons).
    public static SKImage? Image(string path, int px, string variant = "", Func<string, string>? transform = null) {
        px = Math.Max(1, px);
        var key = (path + "|" + variant, px);
        if (Images.TryGetValue(key, out var img)) {
            return img;
        }

        img = Render(path, px, variant, transform);
        if (img != null) {
            Images[key] = img;
        }

        return img;
    }

    // The SVG drawn into a new square bitmap of px pixels. The caller owns it.
    public static SKImage? Render(string path, int px, string variant = "", Func<string, string>? transform = null) {
        px = Math.Max(1, px);
        var pic = Picture(path, variant, transform);
        if (pic == null) {
            return null;
        }

        var info = new SKImageInfo(px, px, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        var bounds = pic.CullRect;
        canvas.Scale(px / bounds.Width, px / bounds.Height);
        canvas.Translate(-bounds.Left, -bounds.Top);
        canvas.DrawPicture(pic);
        return surface.Snapshot();
    }

    // Replaces the icon stroke colour (#232A24) with a tint.
    public static Func<string, string> Tint(SKColor color) {
        var hex = $"#{color.Red:X2}{color.Green:X2}{color.Blue:X2}";
        return xml => xml.Replace("#232A24", hex, StringComparison.OrdinalIgnoreCase);
    }
}
