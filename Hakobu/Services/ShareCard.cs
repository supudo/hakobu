namespace Hakobu.Services;

using System.Globalization;

// Draws an earned achievement as a 1080 × 1080 PNG and opens the system share sheet with it (pattern from
// Mojiri's ShareCard). The card always uses the light colours (it is seen outside the app): the pack theme's
// background for a pack achievement, Matcha for a general one. Nothing is uploaded: the file stays in the
// cache folder and is replaced by the next share.
public static class ShareCard {
    private const int Size = 1080;
    private static readonly Dictionary<string, SKTypeface> Fonts = [];

    public static async Task ShareAsync(AchievementState state) {
        try {
            await Art.LoadAsync();
            var rounded = await FontAsync("MPLUSRounded1c-ExtraBold.ttf", SKFontStyle.Bold);
            var bold = await FontAsync("AtkinsonHyperlegible-Bold.ttf", SKFontStyle.Bold);
            var regular = await FontAsync("AtkinsonHyperlegible-Regular.ttf", SKFontStyle.Normal);
            string folder = Path.Combine(FileSystem.CacheDirectory, "share");
            Directory.CreateDirectory(folder);
            foreach (var old in Directory.GetFiles(folder, "*.png")) {
                File.Delete(old);
            }
            string path = Path.Combine(folder, $"hakobu-{state.Achievement.Id}.png");
            await Task.Run(() => Render(state, path, rounded, bold, regular));
            var a = state.Achievement;
            // A short trip out of the app: the app icon is not switched under it (Services/AppIcons).
            AppIcons.ShortTrip();
            await Share.Default.RequestAsync(new ShareFileRequest {
                Title = string.Format(AppLanguages.Achievements_ShareTitleFormat, a.Title),
                File = new ShareFile(path, "image/png"),
            });
        } catch (Exception e) {
            System.Diagnostics.Debug.WriteLine($"Share failed: {e}");
        }
    }

    private static void Render(AchievementState state, string path, SKTypeface rounded, SKTypeface bold, SKTypeface regular) {
        var a = state.Achievement;
        var palette = (a.Pack?.Theme ?? Theming.PackThemes.Matcha).Light;
        SKColor C(string key) => Sheet.Res(key + "Light").ToSKColor();

        using var surface = SKSurface.Create(new SKImageInfo(Size, Size, SKColorType.Rgba8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        canvas.Clear(palette.Background.ToSKColor());

        // The card, with its 12 px edge below (the app's cards have a 3 pt edge)
        var card = new SKRect(72, 72, Size - 72, Size - 150);
        using (var edge = new SKPaint { Color = C("Hairline"), IsAntialias = true }) {
            canvas.DrawRoundRect(new SKRect(card.Left, card.Top + 12, card.Right, card.Bottom + 12), 64, 64, edge);
        }
        using (var fill = new SKPaint { Color = C("Surface"), IsAntialias = true }) {
            canvas.DrawRoundRect(card, 64, 64, fill);
        }

        // The badge: goal disc, darker edge below, light inner ring, cream icon
        float cx = Size / 2f, cy = card.Top + 210, r = 130;
        using (var p = new SKPaint { IsAntialias = true }) {
            p.Color = C("GoalEdge");
            canvas.DrawCircle(cx, cy + 10, r, p);
            p.Color = C("Goal");
            canvas.DrawCircle(cx, cy, r, p);
            p.Color = new SKColor(255, 255, 255, 64);
            p.Style = SKPaintStyle.Stroke;
            p.StrokeWidth = 12;
            canvas.DrawCircle(cx, cy, r - 6, p);
        }
        using (var icon = SvgCache.Render($"Art/icons/{a.Icon}.svg", 120, "share", SvgCache.Tint(new SKColor(0xFF, 0xF3, 0xE6)))) {
            if (icon != null) {
                canvas.DrawImage(icon, cx - 60, cy - 60, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
            }
        }

        float y = cy + r + 90;
        Text(canvas, AppLanguages.Achievements_Overline, bold, 34, C("Goal"), y);
        y += 84;
        foreach (var line in Wrap(a.Title, rounded, 72, card.Width - 120)) {
            Text(canvas, line, rounded, 72, C("Text"), y);
            y += 84;
        }
        y += 6;
        foreach (var line in Wrap(a.Description, regular, 40, card.Width - 140)) {
            Text(canvas, line, regular, 40, C("TextMuted"), y);
            y += 52;
        }
        if (state.Earned is DateTime earned) {
            Text(canvas, earned.ToLocalTime().ToString("d MMMM yyyy", CultureInfo.CurrentCulture), regular, 32, C("TextMuted"), card.Bottom - 48);
        }

        // Footer: the mascot and the name
        float fy = Size - 75;
        using (var mascot = SvgCache.Render("Art/mascot/mascot_happy_down_light.svg", 96)) {
            using var font = new SKFont(rounded, 52);
            float w = font.MeasureText("Hakobu");
            float left = (Size - (96 + 20 + w)) / 2;
            if (mascot != null) {
                canvas.DrawImage(mascot, left, fy - 48, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
            }
            using var paint = new SKPaint { Color = C("Text"), IsAntialias = true };
            canvas.DrawText("Hakobu", left + 116, fy + 18, SKTextAlign.Left, font, paint);
        }

        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        using var file = File.Create(path);
        data.SaveTo(file);
    }

    private static void Text(SKCanvas canvas, string text, SKTypeface face, float size, SKColor color, float y) {
        using var font = new SKFont(face, size);
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        canvas.DrawText(text, Size / 2f, y, SKTextAlign.Center, font, paint);
    }

    // Greedy word wrap to the width, at most three lines.
    private static List<string> Wrap(string text, SKTypeface face, float size, float width) {
        using var font = new SKFont(face, size);
        var lines = new List<string>();
        string line = "";
        foreach (var word in text.Split(' ')) {
            string next = line.Length == 0 ? word : line + " " + word;
            if (line.Length > 0 && font.MeasureText(next) > width) {
                lines.Add(line);
                line = word;
            } else {
                line = next;
            }
        }
        if (line.Length > 0) {
            lines.Add(line);
        }
        return lines.Take(3).ToList();
    }

    // The app's own font files (packaged with the app as MauiFont), or the system font when one can't be read.
    private static async Task<SKTypeface> FontAsync(string file, SKFontStyle fallback) {
        if (Fonts.TryGetValue(file, out var face)) {
            return face;
        }
        try {
            await using var stream = await FileSystem.OpenAppPackageFileAsync(file);
            using var memory = new MemoryStream();
            await stream.CopyToAsync(memory);
            memory.Position = 0;
            face = SKTypeface.FromStream(memory) ?? SKTypeface.FromFamilyName(null, fallback);
        } catch (Exception) {
            face = SKTypeface.FromFamilyName(null, fallback);
        }
        Fonts[file] = face;
        return face;
    }
}
