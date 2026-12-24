namespace Hakobu.Core;

// The Statistics screen's numbers (feature-ideas.md idea 24), made from plain inputs, so the screen only formats them.
// Everything comes from data kept on the phone: per-pack results, a few counters and the daily puzzle history. There
// is no hints count: hints are free.

// One pack as the app sees it: its levels, solved levels, stars, and levels solved in the fewest pushes. Owned: free,
// or bought (only those are counted and listed).
public sealed record StatsPackInput(string Id, bool Owned, int Levels, int Solved, int Stars, int Fewest);

// The play counters. TotalMoves and TimePlayed began with the Statistics version: Since is the day they began, or null
// when they cover all play (a fresh install).
public sealed record StatsCounters(long TotalMoves, long Pushes, TimeSpan TimePlayed, int DaysPlayed, int Undos, int CleanSolves, DateOnly? Since);

// How the streak card reads (the gentle streak never says a streak was lost).
public enum StreakCardKind {
    Running,    // "6", "days · best 14"
    Longest,    // "14", "days · your longest so far"
    BestOnly,   // "BEST STREAK", "14", "days", "Today's puzzle starts a new one"
    None,       // "0", "days", "Solve today's puzzle to start a streak"
}

// A pack's completion row.
public sealed record StatsPack(string Id, int Solved, int Levels, int Stars, int StarsPossible) {
    public bool Complete => Levels > 0 && Solved >= Levels;

    // The bar's fill, 0 to 1.
    public double Share => Levels > 0 ? Math.Clamp((double)Solved / Levels, 0, 1) : 0;
}

public sealed record StatsSummary(
    int Solved,
    int Levels,
    int Fewest,
    int FewestPercent,
    int DailySolved,
    int DailyFewest,
    StreakCardKind StreakKind,
    int StreakCurrent,
    int StreakBest,
    long TotalMoves,
    long Pushes,
    TimeSpan TimePlayed,
    int DaysPlayed,
    int Undos,
    int CleanSolves,
    DateOnly? Since,
    IReadOnlyList<StatsPack> Packs,
    int ReverseSolved = 0) {
    // Reverse mode: the Levels solved card's quiet line ("{n} in reverse"), only once a level is solved in reverse.
    // Reverse solves never count in Solved, Fewest or the pack rows.
    public bool ShowReverse => ReverseSolved > 0;

    // Nothing solved yet: the screen shows one calm card in place of the eight.
    public bool IsNew => Solved == 0 && DaysPlayed == 0;

    // Time played as whole hours and the minutes after them.
    public int Hours => (int)Math.Floor(TimePlayed.TotalHours);

    public int Minutes => TimePlayed.Minutes;

    // The number the streak card shows: the current streak, or the best one when none is running.
    public int StreakShown => StreakKind == StreakCardKind.BestOnly ? StreakBest : StreakCurrent;

    // reverseSolved: levels of the owned packs solved in reverse mode.
    public static StatsSummary Make(IEnumerable<StatsPackInput> packs, StatsCounters counters, DailyHistory history, DateOnly today, int reverseSolved = 0) {
        var owned = packs.Where(p => p.Owned).ToList();
        int solved = owned.Sum(p => Math.Min(p.Solved, p.Levels));
        int levels = owned.Sum(p => p.Levels);
        int fewest = owned.Sum(p => Math.Min(p.Fewest, p.Levels));
        int percent = solved > 0 ? (int)Math.Round(100.0 * fewest / solved, MidpointRounding.AwayFromZero) : 0;

        // Days after today (the clock was set back) are left out, as the streak and the calendar do.
        var past = history.Entries.Where(e => e.Date <= today).ToList();
        int dailySolved = past.Count(e => e.IsSolved);
        int dailyFewest = past.Count(e => e.Outcome == DailyOutcome.Fewest);

        var streak = DailyStreak.Summary(history, today);
        var kind = streak.Current > 0
            ? (streak.Current >= streak.Best ? StreakCardKind.Longest : StreakCardKind.Running)
            : streak.Best > 0 ? StreakCardKind.BestOnly : StreakCardKind.None;

        var rows = owned.Select(p => new StatsPack(p.Id, Math.Min(p.Solved, p.Levels), p.Levels, p.Stars, p.Levels * GameRules.StarsForFewestPushes)).ToList();
        return new StatsSummary(solved, levels, fewest, percent, dailySolved, dailyFewest, kind, streak.Current, streak.Best,
            Math.Max(0, counters.TotalMoves), Math.Max(0, counters.Pushes), counters.TimePlayed < TimeSpan.Zero ? TimeSpan.Zero : counters.TimePlayed,
            counters.DaysPlayed, counters.Undos, counters.CleanSolves, counters.Since, rows, Math.Max(0, reverseSolved));
    }
}
