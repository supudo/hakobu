namespace Hakobu.Rendering;

using Hakobu.Theming;

// A still picture of a level's board, for the daily puzzle widget (Services/WidgetPublisher; design/daily-widgets,
// README decision 5). Drawn with BoardView's own drawing (DrawGround, TileRect, MascotRect and the same tile and
// mascot art), at a whole-pixel tile size, centred in the frame with Air dp of air on every side, transparent
// around the board, never stretched. The solved picture shows the boxes on their goals (the level's stored solution
// played through) and the happy mascot.
//
// It runs where the app's screens do not: in a widget update on a background thread, or in an Android broadcast
// receiver with no page open. So it reads the level packs and the SVG art itself, synchronously from the app package
// (PackageFiles), keeps its own caches, and draws under one lock. Never throws: null when the board can't be drawn.
public static class BoardPicture {
    // Room kept inside the frame, in dp (pt on iOS).
    public const float Air = 6;

    // Tiles are never larger than BoardView's phone maximum.
    private const float MaxTile = 48;

    private static readonly Lock Gate = new();
    private static readonly Dictionary<string, IReadOnlyList<Level>> Packs = [];
    private static readonly Dictionary<string, SKPicture?> Svgs = [];

    // The board of a level (index from 0) of a pack file (PackInfo.File) as PNG bytes: width × height pixels, density
    // pixels per dp; bottomFree dp at the bottom are left empty (the small widget's chip in the solved state).
    public static byte[]? Png(string packFile, int index, string themeId, bool dark, bool solved, int width, int height,
        float density, float bottomFree = 0) {
        try {
            lock (Gate) {
                var levels = Levels(packFile);
                if (index < 0 || index >= levels.Count || width < 8 || height < 8) {
                    return null;
                }
                return Draw(levels[index], PackThemes.Get(themeId).Id, dark, solved, width, height, density, bottomFree);
            }
        } catch (Exception e) {
            System.Diagnostics.Debug.WriteLine($"Board picture not drawn: {e}");
            return null;
        }
    }

    private static byte[]? Draw(Level level, string theme, bool dark, bool solved, int width, int height, float density, float bottomFree) {
        float air = Air * density;
        var area = new SKRect(air, air, width - air, height - air - bottomFree * density);
        float tile = MathF.Floor(Math.Min(Math.Min(area.Width / level.Cols, area.Height / level.Rows), MaxTile * density));
        if (tile < 2) {
            return null;
        }
        float ox = MathF.Round(area.Left + (area.Width - tile * level.Cols) / 2);
        float oy = MathF.Round(area.Top + (area.Height - tile * level.Rows) / 2);

        var (boxes, player) = solved ? SolvedPosition(level) : (level.StartBoxes, level.Start);
        int px = (int)tile;
        var images = new List<SKImage>();
        SKImage? Image(string path, int size) {
            var image = Render(path, size);
            if (image != null) {
                images.Add(image);
            }
            return image;
        }
        try {
            using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
            var canvas = surface.Canvas;
            canvas.Clear(SKColors.Transparent);
            BoardView.DrawGround(canvas, level, tile, ox, oy, dark,
                Image(BoardView.TileFile(theme, dark, "floor_a"), px), Image(BoardView.TileFile(theme, dark, "floor_b"), px),
                Image(BoardView.TileFile(theme, dark, "wall"), px), Image(BoardView.TileFile(theme, dark, "goal"), px));

            var sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None);
            var box = Image(BoardView.TileFile(theme, dark, "box"), px);
            var boxOnGoal = Image(BoardView.TileFile(theme, dark, "box_on_goal"), px);
            foreach (var p in boxes) {
                if ((level.IsGoal(p) ? boxOnGoal : box) is { } image) {
                    canvas.DrawImage(image, BoardView.TileRect(tile, ox, oy, p.C, p.R), sampling);
                }
            }
            var mascotRect = BoardView.MascotRect(BoardView.TileRect(tile, ox, oy, player.C, player.R), tile);
            if (Image(BoardView.MascotFile(solved ? "happy" : "idle", Dir.Down, dark), (int)mascotRect.Width) is { } mascot) {
                canvas.DrawImage(mascot, mascotRect, sampling);
            }

            using var snapshot = surface.Snapshot();
            using var data = snapshot.Encode(SKEncodedImageFormat.Png, 100);
            return data.ToArray();
        } finally {
            foreach (var image in images) {
                image.Dispose();
            }
        }
    }

    // Where the boxes and the player end: the stored solution played through, or (without one) every box on a goal.
    private static (IReadOnlyList<Pos> Boxes, Pos Player) SolvedPosition(Level level) {
        if (level.Solution is { Length: > 0 } solution) {
            var game = new GameState(level);
            game.Replay(solution);
            if (game.IsSolved) {
                return (game.Boxes.ToArray(), game.Player);
            }
        }
        return (level.Goals.ToArray(), level.Start);
    }

    private static IReadOnlyList<Level> Levels(string packFile) {
        if (!Packs.TryGetValue(packFile, out var levels)) {
            var text = PackageFiles.ReadText($"Levels/{packFile}");
            levels = text == null ? Array.Empty<Level>() : LevelParser.ParseSkbn(text, new List<string>());
            Packs[packFile] = levels;
        }
        return levels;
    }

    private static SKImage? Render(string path, int px) {
        if (!Svgs.TryGetValue(path, out var picture)) {
            picture = null;
            if (PackageFiles.ReadText(path) is { } xml) {
                var svg = new Svg.Skia.SKSvg();
                svg.FromSvg(xml);
                picture = svg.Picture;
            }
            Svgs[path] = picture;
        }
        if (picture == null || px < 1) {
            return null;
        }
        using var surface = SKSurface.Create(new SKImageInfo(px, px, SKColorType.Rgba8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        var bounds = picture.CullRect;
        canvas.Scale(px / bounds.Width, px / bounds.Height);
        canvas.Translate(-bounds.Left, -bounds.Top);
        canvas.DrawPicture(picture);
        return surface.Snapshot();
    }
}

// Reads a file of the app package (MauiAsset, Resources/Raw) synchronously, from any thread; null when it is not
// there. FileSystem.OpenAppPackageFileAsync is async, and a widget update has no page to wait on.
public static class PackageFiles {
    public static string? ReadText(string path) {
        try {
#if ANDROID
            using var stream = Android.App.Application.Context.Assets!.Open(path);
#elif IOS || MACCATALYST
            using var stream = File.OpenRead(Path.Combine(Foundation.NSBundle.MainBundle.ResourcePath ?? "", path));
#else
            using var stream = File.OpenRead(Path.Combine(AppContext.BaseDirectory, path));
#endif
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        } catch (Exception) {
            // Missing (Android throws Java's FileNotFoundException) or unreadable
            return null;
        }
    }
}
