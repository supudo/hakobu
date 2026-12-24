namespace Hakobu.Services;

using System.Globalization;

// Draws an earned achievement as a PNG and opens the system share sheet with it (design/achievements, boards 03
// and 06, and the PNGs in share_cards/). Two sizes: square, 1080 × 1080, for posts and chats; story,
// 1080 × 1920, with everything 250 px clear of the top and bottom. The card is always on paper (it is seen
// outside the app): a halo, the badge, the happy mascot and sparks, the title, the description in the past tense,
// the date and the Hakobu footer. A general achievement is shu red on a matcha halo; a pack achievement takes the
// pack's accent, its background as the halo, and a pack chip. When the achievement has its large badge art
// (Rendering/PackPictures), that art is drawn from its vector in place of the drawn badge, with the art's gold and
// frame colour as the sparks on a neutral grey halo. Nothing is uploaded: the file stays in the cache folder and is
// replaced by the next share.
public static class ShareCard {
    private const int Width = 1080;
    private static readonly SKColor Paper = SKColor.Parse("#F7F4EA");
    private static readonly SKColor Ink = SKColor.Parse("#232A24");
    private static readonly SKColor Muted = SKColor.Parse("#4D5A4B");
    private static readonly SKColor Line = SKColor.Parse("#DCDBCF");
    private static readonly SKColor Cream = SKColor.Parse("#FFF3E6");
    private static readonly SKColor GeneralHalo = SKColor.Parse("#E4E9D6");
    private static readonly SKColor ArtHalo = SKColor.Parse("#EEECE6");   // neutral grey behind the large art
    private static readonly SKColor Shu = SKColor.Parse("#B5473A");
    private static readonly SKColor ShuEdge = SKColor.Parse("#86342A");
    private static readonly SKColor Hinoki = SKColor.Parse("#C9A46A");
    private static readonly Dictionary<string, SKTypeface> Fonts = [];

    // Sizes for each card: square, then story (board 06).
    private sealed record Spec(int Height, float Overline, float Badge, float Ring, float Edge, float Icon, float Mascot,
        float MascotDrop, float Title, float Description, float Chip, float Crate, float ChipText, float Date);

    private static readonly Spec Square = new(1080, 30, 360, 16, 14, 170, 190, 26, 84, 40, 64, 40, 32, 32);
    private static readonly Spec Story = new(1920, 35, 425, 19, 17, 200, 224, 31, 99, 47, 76, 46, 38, 38);

    private sealed record Faces(SKTypeface Rounded, SKTypeface Bold, SKTypeface Regular, SKTypeface Japanese, SKBitmap? AppIcon, SKPicture? Badge);

    public static async Task ShareAsync(AchievementState state, bool story) {
        try {
            await Art.LoadAsync();
            var faces = new Faces(
                await FontAsync("MPLUSRounded1c-ExtraBold.ttf", SKFontStyle.Bold),
                await FontAsync("AtkinsonHyperlegible-Bold.ttf", SKFontStyle.Bold),
                await FontAsync("AtkinsonHyperlegible-Regular.ttf", SKFontStyle.Normal),
                await FontAsync("MPLUSRounded1c-Medium.ttf", SKFontStyle.Normal),
                await AppIconAsync(),
                await BadgeArtAsync(state.Achievement));
            string folder = Path.Combine(FileSystem.CacheDirectory, "share");
            Directory.CreateDirectory(folder);
            foreach (var old in Directory.GetFiles(folder, "*.png")) {
                File.Delete(old);
            }
            var a = state.Achievement;
            string path = Path.Combine(folder, $"hakobu-{a.Id}-{(story ? "story" : "square")}.png");
            await Task.Run(() => Render(state, story ? Story : Square, story, path, faces));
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

    private static void Render(AchievementState state, Spec spec, bool story, string path, Faces faces) {
        var a = state.Achievement;
        var palette = a.Pack?.Theme.Light;
        SKColor accent = palette?.Accent.ToSKColor() ?? Shu;
        SKColor edge = palette != null ? Controls.AchievementBadge.EdgeOf(palette.Accent).ToSKColor() : ShuEdge;
        SKColor halo = palette?.Background.ToSKColor() ?? GeneralHalo;
        SKColor sparkA = palette?.Goal.ToSKColor() ?? Hinoki;   // the gold-like sparks
        SKColor sparkB = accent;
        if (faces.Badge != null) {
            // Around the large art: its gold and frame colour on a neutral halo (design round 2, decision 3).
            sparkA = Controls.AchievementBadge.ArtGold.ToSKColor();
            halo = ArtHalo;
        }

        using var surface = SKSurface.Create(new SKImageInfo(Width, spec.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        canvas.Clear(Paper);

        // The text below the badge, fitted first: its height moves the top part up on the story card.
        float textWidth = 900;
        float titleSize = spec.Title;
        var titleLines = Wrap(a.Title, faces.Rounded, titleSize, textWidth, 2);
        if (!story) {
            // The square card has room for one title line: shrink a long title before wrapping it.
            while (titleLines.Count > 1 && titleSize > 64) {
                titleSize -= 4;
                titleLines = Wrap(a.Title, faces.Rounded, titleSize, textWidth, 2);
            }
        }
        var descLines = Wrap(AchievementBook.SharedLine(a), faces.Regular, spec.Description, 860, 2);
        float titleStep = titleSize * 1.15f, descStep = spec.Description * 1.18f;
        float extra = (titleLines.Count - 1) * titleStep + (descLines.Count - 1) * descStep;

        // Positions from the design's PNGs (share_cards/), for one-line title and description.
        float overlineY, badgeY, titleY, footerY, dividerY;
        if (story) {
            overlineY = 515 - extra;
            badgeY = 912 - extra;
            titleY = 1347 - (titleLines.Count - 1) * titleStep;
            dividerY = 1562;
            footerY = 1632;
            titleY -= (descLines.Count - 1) * descStep;
        } else {
            overlineY = 100;
            badgeY = 335;
            titleY = 655;
            dividerY = 933;
            footerY = 992;
        }

        // Halo, sparks, badge, icon, mascot
        float r = spec.Badge / 2;
        float cx = Width / 2f;
        using (var p = new SKPaint { IsAntialias = true }) {
            p.Color = halo;
            canvas.DrawCircle(cx, badgeY - spec.Edge / 3, r * 1.42f, p);
        }
        float k = spec.Badge / 360f;
        (float Dx, float Dy, float Size, bool First)[] sparks = [(-363, -148, 44, true), (361, -113, 44, false), (-402, 53, 16, false), (418, 63, 18, true), (-310, 237, 22, true), (332, 218, 26, true)];
        foreach (var (dx, dy, size, first) in sparks) {
            DrawSpark(canvas, cx + dx * k, badgeY + dy * k, size * k, first ? sparkA : sparkB);
        }
        if (faces.Badge is { } art) {
            // The pack's large badge art, drawn from its vector at the card's size: its disc as wide as the drawn one.
            float side = (float)(spec.Badge / Controls.AchievementBadge.ArtDisc);
            var bounds = art.CullRect;
            canvas.Save();
            canvas.Translate(cx - side / 2, badgeY - side / 2);
            canvas.Scale(side / bounds.Width, side / bounds.Height);
            canvas.Translate(-bounds.Left, -bounds.Top);
            canvas.DrawPicture(art);
            canvas.Restore();
        } else {
            DrawBadge(canvas, a, spec, cx, badgeY, r, edge, accent);
        }
        int mascotPx = (int)spec.Mascot;
        using (var mascot = SvgCache.Render("Art/mascot/mascot_happy_down_light.svg", mascotPx)) {
            if (mascot != null) {
                float left = cx - r - mascotPx + 30 * k;
                float bottom = badgeY + r + spec.MascotDrop;
                canvas.DrawImage(mascot, left, bottom - mascotPx, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
            }
        }

        // Overline, over the halo's edge on the square card
        Text(canvas, AppLanguages.Achievements_Overline, faces.Bold, spec.Overline, Muted, Width / 2f, overlineY, spacing: .18f);

        // Title and description
        float y = titleY;
        foreach (var line in titleLines) {
            Text(canvas, line, faces.Rounded, titleSize, Ink, cx, y);
            y += titleStep;
        }
        y += story ? 85 - titleStep : 70 - titleStep;
        foreach (var line in descLines) {
            Text(canvas, line, faces.Regular, spec.Description, Muted, cx, y);
            y += descStep;
        }
        y -= descStep;

        // The pack chip and the date, on one centred row
        float rowY = y + (story ? 96 : 66);
        string date = state.Earned is DateTime earned ? earned.ToLocalTime().ToString("MMMM d, yyyy", CultureInfo.CurrentCulture) : "";
        using (var dateFont = new SKFont(faces.Regular, spec.Date)) {
            float dateWidth = date.Length > 0 ? dateFont.MeasureText(date) : 0;
            float chipWidth = 0;
            string chipText = "";
            using var chipFont = new SKFont(faces.Bold, spec.ChipText);
            if (a.Pack is { } pack) {
                chipText = string.Format(AppLanguages.Achievements_PackChipFormat, pack.Name);
                chipWidth = spec.Chip * .25f + spec.Crate + spec.Chip * .2f + chipFont.MeasureText(chipText) + spec.Chip * .4f;
            }
            float gap = chipWidth > 0 && dateWidth > 0 ? 28 : 0;
            float x = cx - (chipWidth + gap + dateWidth) / 2;
            if (a.Pack is { } info) {
                var chip = new SKRect(x, rowY - spec.Chip / 2, x + chipWidth, rowY + spec.Chip / 2);
                using (var p = new SKPaint { IsAntialias = true, Color = halo }) {
                    canvas.DrawRoundRect(chip, spec.Chip / 2, spec.Chip / 2, p);
                    p.Style = SKPaintStyle.Stroke;
                    p.StrokeWidth = 2;
                    p.Color = accent.WithAlpha(60);
                    canvas.DrawRoundRect(chip, spec.Chip / 2, spec.Chip / 2, p);
                }
                var theme = info.Theme.Light;
                DrawCrate(canvas, new SKRect(chip.Left + spec.Chip * .25f, rowY - spec.Crate / 2, chip.Left + spec.Chip * .25f + spec.Crate, rowY + spec.Crate / 2),
                    theme.Box.ToSKColor(), theme.BoxEdge.ToSKColor(), theme.Cord.ToSKColor());
                using var ink = new SKPaint { Color = Ink, IsAntialias = true };
                canvas.DrawText(chipText, chip.Left + spec.Chip * .25f + spec.Crate + spec.Chip * .2f, rowY + spec.ChipText * .36f, SKTextAlign.Left, chipFont, ink);
                x += chipWidth + gap;
            }
            if (date.Length > 0) {
                using var muted = new SKPaint { Color = Muted, IsAntialias = true };
                canvas.DrawText(date, x, rowY + spec.Date * .36f, SKTextAlign.Left, dateFont, muted);
            }
        }

        // Divider and footer: the app icon, "Hakobu" and the tagline
        using (var p = new SKPaint { Color = Line, StrokeWidth = 2, IsAntialias = true }) {
            canvas.DrawLine(90, dividerY, Width - 90, dividerY, p);
        }
        float iconSize = 76;
        if (faces.AppIcon != null) {
            var rect = new SKRect(90, footerY - iconSize / 2, 90 + iconSize, footerY + iconSize / 2);
            canvas.Save();
            canvas.ClipRoundRect(new SKRoundRect(rect, 16, 16), antialias: true);
            using var smooth = new SKPaint { IsAntialias = true };
            using var appIcon = SKImage.FromBitmap(faces.AppIcon);
            canvas.DrawImage(appIcon, rect, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None), smooth);
            canvas.Restore();
        }
        float fx = 90 + iconSize + 22;
        using (var name = new SKFont(faces.Rounded, 38))
        using (var ink = new SKPaint { Color = Ink, IsAntialias = true }) {
            canvas.DrawText("Hakobu", fx, footerY + 13, SKTextAlign.Left, name, ink);
            fx += name.MeasureText("Hakobu") + 22;
        }
        Mixed(canvas, AppLanguages.Achievements_ShareTagline, faces.Regular, faces.Japanese, 32, Muted, fx, footerY + 11);

        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        using var file = File.Create(path);
        data.SaveTo(file);
    }

    // The drawn badge: the accent disc with its edge, the light ring and the cream icon.
    private static void DrawBadge(SKCanvas canvas, Achievement a, Spec spec, float cx, float badgeY, float r, SKColor edge, SKColor accent) {
        using (var p = new SKPaint { IsAntialias = true }) {
            p.Color = edge;
            canvas.DrawCircle(cx, badgeY + spec.Edge, r, p);
            p.Color = accent;
            canvas.DrawCircle(cx, badgeY, r, p);
            p.Color = new SKColor(255, 255, 255, 56);
            p.Style = SKPaintStyle.Stroke;
            p.StrokeWidth = spec.Ring;
            canvas.DrawCircle(cx, badgeY, r - spec.Ring / 2, p);
        }
        int iconPx = (int)spec.Icon;
        using (var icon = SvgCache.Render($"Art/icons/{a.Icon}.svg", iconPx, "share", SvgCache.Tint(Cream))) {
            if (icon != null) {
                canvas.DrawImage(icon, cx - iconPx / 2f, badgeY - iconPx / 2f, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
            }
        }
    }

    // The achievement's large badge art, when there is one.
    private static async Task<SKPicture?> BadgeArtAsync(Achievement a) {
        await PackPictures.LoadAsync();
        return PackPictures.BadgeFile(a.Id) is { } file ? await PackPictures.PictureAsync(file) : null;
    }

    // Centred text; spacing is the letter tracking as a share of the size.
    private static void Text(SKCanvas canvas, string text, SKTypeface face, float size, SKColor color, float x, float y, float spacing = 0) {
        using var font = new SKFont(face, size);
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        if (spacing <= 0) {
            canvas.DrawText(text, x, y, SKTextAlign.Center, font, paint);
            return;
        }
        float track = size * spacing;
        float width = text.Sum(c => font.MeasureText(c.ToString())) + track * (text.Length - 1);
        float left = x - width / 2;
        foreach (char c in text) {
            string s = c.ToString();
            canvas.DrawText(s, left, y, SKTextAlign.Left, font, paint);
            left += font.MeasureText(s) + track;
        }
    }

    // Left-aligned text in two faces: characters the first face has no glyph for (運ぶ) use the second.
    private static void Mixed(SKCanvas canvas, string text, SKTypeface face, SKTypeface fallback, float size, SKColor color, float x, float y) {
        using var main = new SKFont(face, size);
        using var other = new SKFont(fallback, size);
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        int i = 0;
        while (i < text.Length) {
            bool has = main.ContainsGlyph(text[i]);
            int j = i;
            while (j < text.Length && (main.ContainsGlyph(text[j]) == has || text[j] == ' ')) {
                j++;
            }
            string run = text[i..j];
            var font = has ? main : other;
            canvas.DrawText(run, x, y, SKTextAlign.Left, font, paint);
            x += font.MeasureText(run);
            i = j;
        }
    }

    // A four-point star, size px across.
    private static void DrawSpark(SKCanvas canvas, float x, float y, float size, SKColor color) {
        float h = size / 2, w = size * .08f;
        using var builder = new SKPathBuilder();
        builder.MoveTo(x, y - h);
        builder.QuadTo(x + w, y - w, x + h, y);
        builder.QuadTo(x + w, y + w, x, y + h);
        builder.QuadTo(x - w, y + w, x - h, y);
        builder.QuadTo(x - w, y - w, x, y - h);
        builder.Close();
        using var path = builder.Detach();
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        canvas.DrawPath(path, paint);
    }

    // The small crate of the pack chip: the box, its darker edge below and the cord.
    private static void DrawCrate(SKCanvas canvas, SKRect rect, SKColor box, SKColor boxEdge, SKColor cord) {
        float radius = rect.Width * .22f;
        using var paint = new SKPaint { IsAntialias = true, Color = boxEdge };
        canvas.DrawRoundRect(new SKRect(rect.Left, rect.Top + rect.Height / 12, rect.Right, rect.Bottom + rect.Height / 12), radius, radius, paint);
        paint.Color = box;
        canvas.DrawRoundRect(rect, radius, radius, paint);
        paint.Color = cord;
        float t = rect.Width / 10;
        canvas.DrawRect(new SKRect(rect.MidX - t / 2, rect.Top, rect.MidX + t / 2, rect.Bottom), paint);
        canvas.DrawRect(new SKRect(rect.Left, rect.MidY - t / 2, rect.Right, rect.MidY + t / 2), paint);
    }

    // Greedy word wrap to the width, at most max lines (the last one ends in an ellipsis when cut).
    private static List<string> Wrap(string text, SKTypeface face, float size, float width, int max) {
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
        if (lines.Count > max) {
            lines = lines.Take(max).ToList();
            lines[^1] += "…";
        }
        return lines;
    }

    // The default app icon's picture (Resources/Raw/AppIcons), for the footer.
    private static async Task<SKBitmap?> AppIconAsync() {
        try {
            await using var stream = await FileSystem.OpenAppPackageFileAsync("AppIcons/appicon_default_preview.png");
            using var memory = new MemoryStream();
            await stream.CopyToAsync(memory);
            memory.Position = 0;
            return SKBitmap.Decode(memory);
        } catch (Exception) {
            return null;
        }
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
