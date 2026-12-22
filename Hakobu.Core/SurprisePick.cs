namespace Hakobu.Core;

// What Surprise me needs to know, all read by the app:
// - Open: the levels the player can play now, the free packs and the owned packs, unlocked levels only, in catalog
//   order (the same list DailyPick gets).
// - Solved: every solved level.
// - Daily: today's daily puzzle, or null.
// - LastPlayed: the level the player played last (and so just left), or null.
public sealed record SurpriseInput(
    IReadOnlyList<LevelRef> Open,
    IReadOnlySet<LevelRef> Solved,
    LevelRef? Daily = null,
    LevelRef? LastPlayed = null);

// Surprise me (feature-ideas.md item 9): one of the player's open, unsolved levels, picked at random each time.
//
// The rule:
// 1. Candidates: as DailyPick, the open levels that are not solved, and in each pack only the first Window of them (in
//    level order), so a new player lands on an early level, not on a pack's hardest one.
// 2. Today's daily puzzle and the level played last are left out, so Surprise me does not spoil the daily puzzle and
//    always goes somewhere new. Left out before the window is taken, so the next level of the pack moves into it.
// 3. When that leaves nothing, the daily puzzle comes back first, then the level played last: a player with one
//    unsolved level left still gets it.
// 4. One pack is chosen evenly among the packs that have a candidate, then one of its candidates evenly.
// 5. No open level left unsolved: no pick (the app opens Packs, where the Store shows more).
public static class SurprisePick {
    // Candidates per pack: the same window as the daily puzzle.
    public const int Window = DailyPick.Window;

    public static LevelRef? Make(SurpriseInput input, Random? random = null) {
        random ??= Random.Shared;
        var avoid = new HashSet<LevelRef>();
        if (input.LastPlayed is { } last) {
            avoid.Add(last);
        }
        if (input.Daily is { } daily) {
            avoid.Add(daily);
        }
        var packs = Candidates(input, avoid);
        if (packs.Count == 0 && input.Daily is { } d) {
            avoid.Remove(d);
            packs = Candidates(input, avoid);
        }
        if (packs.Count == 0 && avoid.Count > 0) {
            packs = Candidates(input, []);
        }
        if (packs.Count == 0) {
            return null;
        }
        var levels = packs[random.Next(packs.Count)];
        return levels[random.Next(levels.Count)];
    }

    // Per pack (in the order the packs first appear in Open), its first Window unsolved open levels that are not avoided.
    private static List<List<LevelRef>> Candidates(SurpriseInput input, HashSet<LevelRef> avoid) {
        var packs = new List<List<LevelRef>>();
        foreach (var group in input.Open.Distinct().GroupBy(l => l.Pack)) {
            var levels = group
                .Where(l => !input.Solved.Contains(l) && !avoid.Contains(l))
                .OrderBy(l => l.Index)
                .Take(Window)
                .ToList();
            if (levels.Count > 0) {
                packs.Add(levels);
            }
        }
        return packs;
    }
}
