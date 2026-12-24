namespace Hakobu.Rendering;

using SkiaSharp;
using Svg.Skia;

// The pack art (banners, thumbnails, large badges) from Resources/Raw/Art, written by tools/make_pack_art.py.
// Art/pack_art.txt lists the files there are: a pack without its file keeps the drawn look. Nothing loads at
// start: a screen awaits LoadAsync when it first needs the list. Pictures are read, parsed and drawn off the UI
// thread, once per file and pixel size; the caches are only touched on the UI thread.
public static class PackPictures {
    private const string Manifest = "Art/pack_art.txt";

    // How wide a banner may be shown. Everything that matters stands in its central 4:3 (x 200 to 1400 of 1600), from
    // the top (Oni's mask, Hoshi's constellation) down to the ground line at y 648 and the contact shadows: a wider
    // place cuts the floor below y 696 and no more (1600 / 696 = 2.3).
    public const double BannerWidest = 2.3;

    private static readonly HashSet<string> Files = [];
    private static readonly Dictionary<string, Task<SKPicture?>> Pictures = [];
    private static readonly Dictionary<(string path, int w, int h), Task<SKImage?>> Images = [];
    private static Task? _loading;

    // One file at a time: parsing many at once on the thread pool slowed the screen being built (Store with 13 packs'
    // art on the Galaxy A51, as SvgCache found for the icons).
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public static bool IsLoaded => _loading?.IsCompletedSuccessfully == true;

    public static Task LoadAsync() => _loading ??= ReadManifestAsync();

    private static async Task ReadManifestAsync() {
        try {
            var text = await Task.Run(async () => {
                await using var stream = await FileSystem.OpenAppPackageFileAsync(Manifest);
                using var reader = new StreamReader(stream);
                return await reader.ReadToEndAsync();
            });
            foreach (var line in text.Split('\n')) {
                var file = line.Trim();
                if (file.Length > 0 && !file.StartsWith('#')) {
                    Files.Add("Art/" + file);
                }
            }
        } catch (Exception e) {
            // No list: every pack keeps the drawn look.
            System.Diagnostics.Debug.WriteLine($"Pack art list not read: {e.Message}");
        }
    }

    // A pack's banner or thumbnail for the appearance, or null when the pack has none. kami: the free packs under
    // the Kami board style take the _kami files when they exist, the normal ones when they don't. A missing dark
    // file falls back to the light one.
    public static string? PackFile(string packId, string kind, bool dark, bool kami) {
        string stem = $"Art/packs/pack_{packId}_{kind}";
        string[] tries = kami
            ? [stem + "_kami" + (dark ? "_dark" : ""), stem + "_kami", stem + (dark ? "_dark" : ""), stem]
            : [stem + (dark ? "_dark" : ""), stem];
        foreach (var path in tries) {
            if (Files.Contains(path + ".svg")) {
                return path + ".svg";
            }
        }
        return null;
    }

    public static bool HasPack(string packId, string kind) => PackFile(packId, kind, false, false) != null;

    // The large badge of a pack achievement ("hoshi_summit"), or null when there is none.
    public static string? BadgeFile(string achievementId) {
        string path = $"Art/badges/badge_{achievementId}.svg";
        return Files.Contains(path) ? path : null;
    }

    // The parsed picture of a file, for drawing at any size (the share cards).
    public static Task<SKPicture?> PictureAsync(string path) {
        if (!Pictures.TryGetValue(path, out var task)) {
            task = Task.Run(() => Parse(path));
            Pictures[path] = task;
        }
        return task;
    }

    private static async Task<SKPicture?> Parse(string path) {
        await Gate.WaitAsync();
        try {
            return await ParseNow(path);
        } finally {
            Gate.Release();
        }
    }

    private static async Task<SKPicture?> ParseNow(string path) {
        try {
            await using var stream = await FileSystem.OpenAppPackageFileAsync(path);
            using var reader = new StreamReader(stream);
            var svg = new SKSvg();
            svg.FromSvg(await reader.ReadToEndAsync());
            return svg.Picture;
        } catch (Exception e) {
            System.Diagnostics.Debug.WriteLine($"Pack art {path} not read: {e.Message}");
            return null;
        }
    }

    // The file drawn into a w × h bitmap, cached. A picture of another shape is cropped, never squeezed: a banner
    // narrower than its 16:9 loses its sides (down to the central 4:3), a wider one the floor at its bottom (up to
    // BannerWidest); anything else is cut around its centre.
    public static Task<SKImage?> ImageAsync(string path, int w, int h) {
        w = Math.Max(1, w);
        h = Math.Max(1, h);
        var key = (path, w, h);
        if (!Images.TryGetValue(key, out var task)) {
            var picture = PictureAsync(path);
            task = Task.Run(async () => {
                var parsed = await picture;
                await Gate.WaitAsync();
                try {
                    return Draw(parsed, w, h, path.Contains("_banner"));
                } finally {
                    Gate.Release();
                }
            });
            Images[key] = task;
        }
        return task;
    }

    // The cached bitmap when it is ready (to draw at once, with no frame of the fallback).
    public static SKImage? Ready(string path, int w, int h) =>
        Images.TryGetValue((path, Math.Max(1, w), Math.Max(1, h)), out var task) && task.IsCompletedSuccessfully ? task.Result : null;

    private static SKImage? Draw(SKPicture? picture, int w, int h, bool banner) {
        if (picture == null) {
            return null;
        }
        var source = picture.CullRect;
        var crop = Crop(source, (float)w / h, banner);
        using var surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        canvas.Scale(w / crop.Width, h / crop.Height);
        canvas.Translate(-crop.Left, -crop.Top);
        canvas.ClipRect(crop);
        canvas.DrawPicture(picture);
        return surface.Snapshot();
    }

    // The part of the picture shown at this aspect (width / height).
    public static SKRect Crop(SKRect source, float aspect, bool banner) {
        float sourceAspect = source.Width / source.Height;
        if (aspect < sourceAspect) {
            // Narrower: cut the sides. A banner keeps at least its central 4:3.
            float width = source.Height * (banner ? Math.Max(aspect, 4f / 3f) : aspect);
            float height = width / aspect;
            float left = source.MidX - width / 2;
            float top = source.MidY - height / 2;
            return new SKRect(left, top, left + width, top + height);
        } else {
            // Wider: a banner keeps its top and loses floor; anything else is cut top and bottom alike.
            float height = source.Width / aspect;
            float top = banner ? source.Top : source.MidY - height / 2;
            return new SKRect(source.Left, top, source.Right, top + height);
        }
    }
}
