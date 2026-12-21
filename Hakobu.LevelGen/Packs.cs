namespace Hakobu.LevelGen;

using Hakobu.Core;

// One band of a pack's levels: Count levels made with Settings.
public sealed record Tier(int Count, GeneratorSettings Settings);

public sealed record PackSpec(string Name, string File, int Seed, IReadOnlyList<Tier> Tiers);

// A pack filled from level generator output: Count levels of each of its difficulties (1–10).
public sealed record ImportSpec(string Name, string File, IReadOnlyList<(int Difficulty, int Count)> Bands);

// The generated packs, easiest first. Levels in a pack are ordered by GeneratedLevel.Score.
// A run is not exactly repeatable (threads race to fill each tier): the written .skbn files are the record.
public static class Packs {
    private static Tier T(int count, int rows, int cols, int boxes, int minPushes, int minChanges = 2, double walls = .16, int maxPushes = int.MaxValue) =>
        new(count, new GeneratorSettings {
            Rows = rows,
            Cols = cols,
            Boxes = boxes,
            MinPushes = minPushes,
            MaxPushes = maxPushes,
            MinBoxChanges = minChanges,
            WallDensity = walls,
        });

    public static readonly IReadOnlyList<PackSpec> All = new PackSpec[] {
        new("Hajime", "Hajime.skbn", 101, new[] {
            T(14, 6, 7, 2, 5, minChanges: 1, maxPushes: 10),
            T(14, 7, 7, 2, 8, maxPushes: 14),
            T(12, 7, 8, 3, 9, maxPushes: 16),
        }),
        new("Ocha", "Ocha.skbn", 151, new[] {
            T(14, 7, 7, 2, 10, maxPushes: 16),
            T(14, 7, 8, 3, 11, maxPushes: 18),
            T(12, 8, 8, 3, 14, maxPushes: 22),
        }),
        new("Niwa", "Niwa.skbn", 202, new[] {
            T(14, 7, 8, 2, 12, maxPushes: 18),
            T(14, 8, 8, 3, 13, maxPushes: 20),
            T(12, 8, 8, 3, 17),
        }),
        new("Minato", "Minato.skbn", 303, new[] {
            T(14, 8, 8, 3, 16, minChanges: 3, walls: .12),
            T(14, 8, 9, 3, 19, minChanges: 4, walls: .12),
            T(12, 9, 9, 3, 22, minChanges: 4, walls: .12),
        }),
        new("Yuki", "Yuki.skbn", 353, new[] {
            T(14, 9, 9, 3, 20, minChanges: 4, walls: .10),
            T(14, 9, 10, 3, 22, minChanges: 5, walls: .10),
            T(12, 10, 10, 3, 25, minChanges: 5, walls: .10),
        }),
        new("Hoshi", "Hoshi.skbn", 404, new[] {
            T(14, 8, 9, 4, 18, minChanges: 4),
            T(14, 9, 9, 4, 22, minChanges: 5),
            T(12, 9, 9, 4, 26, minChanges: 6),
        }),
        new("Mori", "Mori.skbn", 454, new[] {
            T(14, 9, 9, 4, 22, minChanges: 5, walls: .28),
            T(14, 9, 10, 4, 25, minChanges: 6, walls: .28),
            T(12, 10, 10, 4, 28, minChanges: 6, walls: .28),
        }),
        new("Kura", "Kura.skbn", 505, new[] {
            T(14, 9, 9, 4, 22, minChanges: 5, walls: .24),
            T(14, 9, 10, 4, 26, minChanges: 6, walls: .24),
            T(12, 10, 10, 4, 30, minChanges: 7, walls: .24),
        }),
        new("Tsuki", "Tsuki.skbn", 555, new[] {
            T(14, 9, 10, 5, 26, minChanges: 7, walls: .12),
            T(14, 10, 10, 5, 28, minChanges: 8, walls: .12),
            T(12, 10, 11, 5, 32, minChanges: 8, walls: .12),
        }),
        new("Yoru", "Yoru.skbn", 606, new[] {
            T(14, 9, 10, 5, 26, minChanges: 7),
            T(14, 10, 10, 5, 30, minChanges: 8),
            T(12, 10, 10, 5, 34, minChanges: 9),
        }),
        new("Kaze", "Kaze.skbn", 656, new[] {
            T(14, 10, 10, 5, 32, minChanges: 9, walls: .20),
            T(14, 10, 11, 5, 34, minChanges: 10, walls: .20),
            T(12, 11, 11, 5, 38, minChanges: 10, walls: .20),
        }),
        new("Oni", "Oni.skbn", 707, new[] {
            T(14, 10, 10, 5, 36, minChanges: 10, walls: .18),
            T(14, 10, 11, 6, 36, minChanges: 10, walls: .18),
            T(12, 11, 11, 6, 42, minChanges: 12, walls: .18),
        }),
    };

    // The shipped packs, easiest first, filled by "import" from the output of the external
    // level generator (only its levels are used).
    public static readonly IReadOnlyList<ImportSpec> Imported = new ImportSpec[] {
        // The free pack: 20 easy (difficulty 1 and 2), 10 medium (4) and 10 hard (6).
        new("Hajime", "Hajime.skbn", new[] { (1, 10), (2, 10), (4, 10), (6, 10) }),
        new("Niwa", "Niwa.skbn", new[] { (3, 40) }),
        new("Minato", "Minato.skbn", new[] { (3, 20), (4, 20) }),
        new("Yuki", "Yuki.skbn", new[] { (4, 40) }),
        new("Hoshi", "Hoshi.skbn", new[] { (5, 40) }),
        new("Mori", "Mori.skbn", new[] { (5, 20), (6, 20) }),
        new("Kura", "Kura.skbn", new[] { (6, 40) }),
        new("Tsuki", "Tsuki.skbn", new[] { (7, 40) }),
        new("Yoru", "Yoru.skbn", new[] { (7, 20), (8, 20) }),
        new("Kaze", "Kaze.skbn", new[] { (8, 40) }),
        new("Oni", "Oni.skbn", new[] { (9, 20), (10, 20) }),
    };
}
