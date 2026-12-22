namespace Hakobu.Core;

// The moment a level is solved, as the in-app review rule sees it.
public sealed record ReviewMoment(
    int SolvedLevels,     // levels solved in all packs, this one included
    int SolveDays,        // different days with a solve, today included
    bool TwoStars,        // solved in the fewest pushes
    bool LastOfPack,      // the pack's last level
    bool UsedHint,        // in this attempt
    bool Restarted,       // in this attempt
    bool StuckWarning,    // the stuck-box warning showed in this attempt
    DateTime? LastAsked,
    DateTime Now);

// When the app may ask the store for a rating (the app's Services/StoreReview; feature-ideas.md item 11). Only after a
// happy moment: a player who has solved at least MinSolved levels on at least MinDays different days, a level solved
// with two stars or the last level of a pack, not asked in the last IntervalDays, and never in an attempt with a hint,
// a restart or a stuck-box warning. The stores apply their own limits on top.
public static class ReviewRule {
    public const int MinSolved = 10;
    public const int MinDays = 2;
    public const int IntervalDays = 60;

    public static bool ShouldAsk(ReviewMoment m) {
        if (m.LastAsked is { } last && m.Now - last < TimeSpan.FromDays(IntervalDays)) {
            return false;
        }
        if (m.UsedHint || m.Restarted || m.StuckWarning) {
            return false;
        }
        return m.SolvedLevels >= MinSolved && m.SolveDays >= MinDays && (m.TwoStars || m.LastOfPack);
    }
}
