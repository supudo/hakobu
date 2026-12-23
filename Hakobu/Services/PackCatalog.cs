namespace Hakobu.Services;

using Hakobu.Theming;

// A level pack the app knows about: its file in Resources/Raw/Levels, look and store details.
// Free packs come with the app; the others unlock with their own purchase or with the All packs bundle.
// Every pack file ships inside the app, so a purchase only unlocks it (nothing to download).
public sealed record PackInfo(
    string Id,
    string File,
    string Name,
    string Author,        // "" when the author is not known
    int Difficulty,       // 1 Beginner … 5 Expert
    string ThemeId,
    string Icon,
    string? ProductId,    // null for a free pack
    string Price,         // shown until the store's localized price is known
    int LevelCount) {     // the planned number of levels (documentation/stores/iap.md), also before the file ships
    public bool IsFree => ProductId == null;

    // A free pack takes the board style picked in Settings; a paid pack has its own look.
    public PackTheme Theme => PackThemes.Get(IsFree ? AppSettings.BoardStyle : ThemeId);
}

// Every pack is Hakobu's own, made by Hakobu.LevelGen, easiest first (documentation/stores/iap.md): two free packs,
// Hajime (50 levels: 20 easy, 10 medium, 20 hard) and Ocha (60 levels), then the ten paid ones (80 levels each).
// A pack shows up in the app once its file is in Resources/Raw/Levels.
// Every level is solvable by Solver within its normal budget, so hints and stars work everywhere.
public static class PackCatalog {
    public const string AllPacksProductId = "pack_all";
    public const string AllPacksPrice = "€9.99";

    public static readonly IReadOnlyList<PackInfo> All = new PackInfo[] {
        new("hajime", "Hajime.skbn", "Hajime", "", 1, "matcha", "ic_play", null, "", 50),
        new("ocha", "Ocha.skbn", "Ocha", "", 2, "matcha", "ic_cup", null, "", 60),
        new("niwa", "Niwa.skbn", "Niwa", "", 2, "niwa", "ic_leaf", "pack_niwa", "€1.99", 80),
        new("minato", "Minato.skbn", "Minato", "", 2, "matcha", "ic_globe", "pack_minato", "€1.99", 80),
        new("yuki", "Yuki.skbn", "Yuki", "", 3, "kami", "ic_sun", "pack_yuki", "€1.99", 80),
        new("hoshi", "Hoshi.skbn", "Hoshi", "", 3, "hoshi", "ic_star", "pack_hoshi", "€1.99", 80),
        new("mori", "Mori.skbn", "Mori", "", 3, "niwa", "ic_shield", "pack_mori", "€1.99", 80),
        new("kura", "Kura.skbn", "Kura", "", 4, "kami", "ic_box", "pack_kura", "€1.99", 80),
        new("tsuki", "Tsuki.skbn", "Tsuki", "", 4, "hoshi", "ic_moon", "pack_tsuki", "€1.99", 80),
        new("yoru", "Yoru.skbn", "Yoru", "", 4, "yoru", "ic_streak", "pack_yoru", "€1.99", 80),
        new("kaze", "Kaze.skbn", "Kaze", "", 5, "hoshi", "ic_swipe", "pack_kaze", "€1.99", 80),
        new("oni", "Oni.skbn", "Oni", "", 5, "yoru", "ic_medal", "pack_oni", "€1.99", 80),
    };

    // Every level in the catalog, owned or not, shipped or not (the "Every box home" achievement).
    public static int TotalLevels => All.Sum(p => p.LevelCount);

    public static IEnumerable<PackInfo> Paid => All.Where(p => !p.IsFree);

    public static PackInfo Get(string id) => All.FirstOrDefault(p => p.Id == id) ?? All[0];

    public static string DifficultyName(int difficulty) => difficulty switch {
        1 => AppLanguages.Difficulty_Beginner,
        2 => AppLanguages.Difficulty_Easy,
        3 => AppLanguages.Difficulty_Medium,
        4 => AppLanguages.Difficulty_Hard,
        _ => AppLanguages.Difficulty_Expert,
    };

    // The pack's one-line tagline (Pack_<Name>_Tagline in the resx files), or "" when it has none.
    public static string Tagline(PackInfo pack) =>
        AppLanguages.ResourceManager.GetString($"Pack_{pack.Name}_Tagline", AppLanguages.Culture) ?? "";

    // "by David W. Skinner · Easy", or just "Expert" when the author is not known.
    public static string Byline(PackInfo pack) => pack.Author.Length > 0
        ? string.Format(AppLanguages.Pack_BylineFormat, pack.Author, DifficultyName(pack.Difficulty))
        : DifficultyName(pack.Difficulty);
}
