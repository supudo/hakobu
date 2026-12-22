namespace Hakobu.Core;

using System.Globalization;

// A level of a pack, numbered by its position in the pack file from 0 (the app shows Index + 1).
public readonly record struct LevelRef(string Pack, int Index) {
    public override string ToString() => $"{Pack}/{Index}";
}

// One day of the daily puzzle: its date and its level, or null when no open level is left unsolved.
public sealed record DailyDay(DateOnly Date, LevelRef? Level);

// What the daily pick needs to know, all read by the app:
// - Today: the local date (the app may shift it in Debug builds).
// - Open: the levels the player can play now, the free pack and the owned packs, unlocked levels only, in catalog order.
// - Solved: every solved level.
// - Seed: a random number stored once per install, so two players do not get the same sequence.
// - OwnsEveryPack: whether there is no pack left to buy (tells the two "nothing left" states apart).
// - Stored: the record of the last pick (DailyRecord), or null.
public sealed record DailyInput(
    DateOnly Today,
    IReadOnlyList<LevelRef> Open,
    IReadOnlySet<LevelRef> Solved,
    int Seed,
    bool OwnsEveryPack,
    DailyRecord? Stored = null);

// The daily pick for today and the days ahead. Today is null when no open level is left unsolved (then
// OwnsEveryPack says which "nothing left" state to show). Ahead holds the next AheadDays days; a day ahead is null
// only when today's level is solved and no other open level is left.
public sealed record DailyResult(DateOnly Today, LevelRef? Pick, bool PickSolved, IReadOnlyList<DailyDay> Ahead, bool OwnsEveryPack) {
    public bool NothingLeft => Pick is null;

    // Today first (the pick made today), then the days ahead (picks promised to a widget that has no app to ask).
    public DailyRecord ToRecord() => new([new DailyDay(Today, Pick), .. Ahead]);
}

// What the app stores after a pick: the day it was made and the days ahead it showed. Stored as one line,
// "2026-12-22=hajime/3;2026-12-23=hajime/1;…" ("-" for a day with no level). Anything it cannot read is skipped.
public sealed record DailyRecord(IReadOnlyList<DailyDay> Days) {
    // The level the record holds for a date: the pick made that day, or one promised for it on an earlier day.
    public LevelRef? LevelFor(DateOnly date) {
        if (Days.Count == 0) {
            return null;
        }
        if (Days[0].Date == date) {
            return Days[0].Level;
        }
        return Days.Skip(1).FirstOrDefault(d => d.Date == date)?.Level;
    }

    // The record with the date's pick fixed as made that day (a promised level solved before the app made the day's
    // pick), keeping the days promised after it.
    public DailyRecord MadeOn(DateOnly date, LevelRef level) =>
        new([new DailyDay(date, level), .. Days.Where(d => d.Date > date)]);

    public string Serialize() => string.Join(';', Days.Select(d =>
        $"{d.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}={(d.Level is { } l ? $"{l.Pack}/{l.Index.ToString(CultureInfo.InvariantCulture)}" : "-")}"));

    public static DailyRecord? Parse(string? text) {
        if (string.IsNullOrWhiteSpace(text)) {
            return null;
        }
        var days = new List<DailyDay>();
        foreach (var part in text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) {
            int eq = part.IndexOf('=');
            if (eq < 0 || !DateOnly.TryParseExact(part[..eq], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) {
                continue;
            }
            string value = part[(eq + 1)..];
            if (value == "-") {
                days.Add(new DailyDay(date, null));
                continue;
            }
            int slash = value.LastIndexOf('/');
            if (slash <= 0 || !int.TryParse(value[(slash + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out int index)) {
                continue;
            }
            days.Add(new DailyDay(date, new LevelRef(value[..slash], index)));
        }
        return days.Count > 0 ? new DailyRecord(days) : null;
    }
}

// The daily puzzle's level (feature-ideas.md ideas 3 and 5): one of the player's own unsolved levels a day, so it
// needs no generator, no server and no leaderboard.
//
// The rule:
// 1. Candidates: the open levels that are not solved. In each pack only the first Window of them (in level order)
//    count, so a new player gets an early level (Hajime 1 to 3, not 38), and the pick follows the player's progress.
// 2. A day's number comes from mixing the install's seed with the date (SplitMix64). It chooses one pack evenly
//    among the packs that have a candidate (spread across packs), then one of that pack's candidates evenly.
// 3. Today's pick is made once and stored (DailyRecord): it stays until local midnight, even when the player solves
//    other levels, buys a pack or solves the pick itself (then today is "solved"). A stored pick is dropped only when
//    the level is neither open nor solved any more.
// 4. The days ahead (for a widget that must stay right for a week without the app) use the same rule from today's
//    progress, skipping today's level and each other. When that leaves nothing, a day may repeat a level, but never
//    the day before's. They are worked out again every time: only the day itself fixes its pick. When a day comes
//    and the app was not opened in between, the level a widget already showed for it is kept, if it is still open
//    and unsolved.
// 5. No open level left unsolved: no pick, and OwnsEveryPack tells "more packs in the Store" from "well done".
// Shared with the in-app daily puzzle (idea 5) later, so it knows nothing about widgets.
public static class DailyPick {
    // Candidates per pack: the first unsolved open levels, as many as GameRules opens at start.
    public const int Window = GameRules.OpenAtStart;

    // The days after today that a pick is made for.
    public const int AheadDays = 6;

    public static DailyResult Make(DailyInput input) {
        var today = input.Today;
        LevelRef? pick = StoredToday(input) ?? PickFor(today, input, []);
        bool solved = pick is { } p && input.Solved.Contains(p);

        var ahead = new List<DailyDay>(AheadDays);
        var taken = new HashSet<LevelRef>();
        if (pick is { } first) {
            taken.Add(first);
        }
        LevelRef? previous = pick;
        for (int d = 1; d <= AheadDays; d++) {
            var date = today.AddDays(d);
            var level = PickFor(date, input, taken)
                ?? (previous is { } prev ? PickFor(date, input, [prev]) : null)
                ?? PickFor(date, input, []);
            ahead.Add(new DailyDay(date, level));
            if (level is { } l) {
                taken.Add(l);
            }
            previous = level;
        }
        return new DailyResult(today, pick, solved, ahead, input.OwnsEveryPack);
    }

    // Today's pick from the stored record: the one made today, or one promised for today on an earlier day.
    private static LevelRef? StoredToday(DailyInput input) {
        if (input.Stored is not { Days.Count: > 0 } stored) {
            return null;
        }
        var open = input.Open.ToHashSet();
        var made = stored.Days[0];
        if (made.Date == input.Today) {
            // Made today: kept while it can still be shown (open, or solved: the solved state).
            if (made.Level is { } level && (open.Contains(level) || input.Solved.Contains(level))) {
                return level;
            }
            return null;
        }
        // Promised for today (a widget showed it since midnight): kept while it is still a fair pick.
        foreach (var day in stored.Days.Skip(1)) {
            if (day.Date == input.Today && day.Level is { } level && open.Contains(level) && !input.Solved.Contains(level)) {
                return level;
            }
        }
        return null;
    }

    // The pick for a date, from the unsolved open levels that are not excluded; null when there is none.
    private static LevelRef? PickFor(DateOnly date, DailyInput input, HashSet<LevelRef> excluded) {
        var packs = Candidates(input, excluded);
        if (packs.Count == 0) {
            return null;
        }
        ulong r = Mix(((ulong)(uint)input.Seed << 32) | (uint)date.DayNumber);
        var levels = packs[(int)(r % (ulong)packs.Count)];
        return levels[(int)((r >> 32) % (ulong)levels.Count)];
    }

    // Per pack (in the order the packs first appear in Open), its first Window unsolved, not excluded open levels.
    private static List<List<LevelRef>> Candidates(DailyInput input, HashSet<LevelRef> excluded) {
        var packs = new List<List<LevelRef>>();
        foreach (var group in input.Open.Distinct().GroupBy(l => l.Pack)) {
            var levels = group
                .Where(l => !input.Solved.Contains(l) && !excluded.Contains(l))
                .OrderBy(l => l.Index)
                .Take(Window)
                .ToList();
            if (levels.Count > 0) {
                packs.Add(levels);
            }
        }
        return packs;
    }

    // SplitMix64: the same number on every device and run (string.GetHashCode is not).
    private static ulong Mix(ulong x) {
        x += 0x9E3779B97F4A7C15;
        x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9;
        x = (x ^ (x >> 27)) * 0x94D049BB133111EB;
        return x ^ (x >> 31);
    }
}
