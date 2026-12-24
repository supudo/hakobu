namespace Hakobu.Core.Tests;

using Hakobu.Core;

public class StatsSummaryTests {
    private static readonly DateOnly Today = new(2026, 12, 24);

    private static readonly LevelRef A = new("hajime", 3);

    private static readonly StatsCounters NoCounters = new(0, 0, TimeSpan.Zero, 0, 0, 0, null);

    private static StatsPackInput Free(string id, int levels, int solved = 0, int stars = 0, int fewest = 0) => new(id, true, levels, solved, stars, fewest);

    private static DailyHistory History(int[] solved, int[]? fewest = null, int[]? unsolved = null) {
        var history = new DailyHistory();
        foreach (int d in solved) {
            history.Set(new DailyEntry(Today.AddDays(-d), A, DailyOutcome.Solved));
        }
        foreach (int d in fewest ?? []) {
            history.Set(new DailyEntry(Today.AddDays(-d), A, DailyOutcome.Fewest));
        }
        foreach (int d in unsolved ?? []) {
            history.Set(new DailyEntry(Today.AddDays(-d), A, DailyOutcome.Unsolved));
        }
        return history;
    }

    [Fact]
    public void EmptyInstall_IsNew_WithFreePacksAtZero() {
        var s = StatsSummary.Make([Free("hajime", 40), Free("ocha", 60)], NoCounters, new DailyHistory(), Today);
        Assert.True(s.IsNew);
        Assert.Equal(0, s.Solved);
        Assert.Equal(100, s.Levels);
        Assert.Equal(0, s.FewestPercent);
        Assert.Equal(0, s.DailySolved);
        Assert.Equal(StreakCardKind.None, s.StreakKind);
        Assert.Equal(0, s.StreakShown);
        Assert.Equal(2, s.Packs.Count);
        Assert.All(s.Packs, p => {
            Assert.Equal(0, p.Share);
            Assert.False(p.Complete);
        });
        Assert.Equal(80, s.Packs[0].StarsPossible);
    }

    [Fact]
    public void PartlyPlayedPack_CountsAndShares() {
        var s = StatsSummary.Make([Free("hajime", 40, solved: 40, stars: 54, fewest: 14), Free("ocha", 60, solved: 48, stars: 60, fewest: 12)],
            NoCounters, new DailyHistory(), Today);
        Assert.False(s.IsNew);
        Assert.Equal(88, s.Solved);
        Assert.Equal(100, s.Levels);
        Assert.Equal(26, s.Fewest);
        Assert.Equal(30, s.FewestPercent);   // 29.5 rounds up
        Assert.True(s.Packs[0].Complete);
        Assert.Equal(1, s.Packs[0].Share);
        Assert.False(s.Packs[1].Complete);
        Assert.Equal(.8, s.Packs[1].Share, 3);
        Assert.Equal(120, s.Packs[1].StarsPossible);
    }

    [Fact]
    public void OnlyFreeAndOwnedPacks_AreCountedAndListed() {
        var s = StatsSummary.Make([
            Free("hajime", 40, solved: 10),
            Free("ocha", 60),
            new StatsPackInput("niwa", true, 80, 5, 6, 1),
            new StatsPackInput("hoshi", false, 80, 3, 3, 0),   // solved before a refund: not counted
        ], NoCounters, new DailyHistory(), Today);
        Assert.Equal(["hajime", "ocha", "niwa"], s.Packs.Select(p => p.Id));
        Assert.Equal(180, s.Levels);
        Assert.Equal(15, s.Solved);
        Assert.Equal(1, s.Fewest);
    }

    [Fact]
    public void FewestShare_WithNoSolves_IsZero() {
        var s = StatsSummary.Make([Free("hajime", 40)], NoCounters with { TotalMoves = 30 }, new DailyHistory(), Today);
        Assert.Equal(0, s.FewestPercent);
        Assert.Equal(30, s.TotalMoves);
    }

    [Fact]
    public void DailyNumbers_NoHistory() {
        var s = StatsSummary.Make([Free("hajime", 40, solved: 1)], NoCounters, new DailyHistory(), Today);
        Assert.Equal(0, s.DailySolved);
        Assert.Equal(0, s.DailyFewest);
        Assert.Equal(StreakCardKind.None, s.StreakKind);
    }

    [Fact]
    public void DailyNumbers_WithRestDay_KeepTheStreak() {
        // Solved 0, 1, 3, 4 (2 is a rest day), 5 in the fewest pushes; 2 picked and not solved.
        var history = History([0, 1, 3, 4], fewest: [5], unsolved: [2]);
        var s = StatsSummary.Make([Free("hajime", 40, solved: 6)], NoCounters, history, Today);
        Assert.Equal(5, s.DailySolved);
        Assert.Equal(1, s.DailyFewest);
        Assert.Equal(5, s.StreakCurrent);
        Assert.Equal(StreakCardKind.Longest, s.StreakKind);
    }

    [Fact]
    public void Streak_Running_BelowBest() {
        // An old run of 4, then two missed days, then 2 now (today not solved yet).
        var history = History([1, 2, 10, 11, 12, 13]);
        var s = StatsSummary.Make([Free("hajime", 40, solved: 6)], NoCounters, history, Today);
        Assert.Equal(StreakCardKind.Running, s.StreakKind);
        Assert.Equal(2, s.StreakShown);
        Assert.Equal(4, s.StreakBest);
    }

    [Fact]
    public void Streak_NoneRunning_ShowsBest() {
        var history = History([10, 11, 12]);
        var s = StatsSummary.Make([Free("hajime", 40, solved: 3)], NoCounters, history, Today);
        Assert.Equal(StreakCardKind.BestOnly, s.StreakKind);
        Assert.Equal(0, s.StreakCurrent);
        Assert.Equal(3, s.StreakShown);
    }

    [Fact]
    public void DaysAfterToday_AreLeftOut() {
        var history = new DailyHistory();
        history.Set(new DailyEntry(Today.AddDays(3), A, DailyOutcome.Fewest));
        var s = StatsSummary.Make([Free("hajime", 40, solved: 1)], NoCounters, history, Today);
        Assert.Equal(0, s.DailySolved);
        Assert.Equal(0, s.DailyFewest);
    }

    [Fact]
    public void TimePlayed_SplitsIntoHoursAndMinutes() {
        var counters = NoCounters with { TimePlayed = TimeSpan.FromMinutes(11 * 60 + 20) + TimeSpan.FromSeconds(40), Since = Today };
        var s = StatsSummary.Make([Free("hajime", 40, solved: 1)], counters, new DailyHistory(), Today);
        Assert.Equal(11, s.Hours);
        Assert.Equal(20, s.Minutes);
        Assert.Equal(Today, s.Since);

        var brief = StatsSummary.Make([Free("hajime", 40, solved: 1)], NoCounters with { TimePlayed = TimeSpan.FromMinutes(20) }, new DailyHistory(), Today);
        Assert.Equal(0, brief.Hours);
        Assert.Equal(20, brief.Minutes);
    }

    [Fact]
    public void SolveDaysWithoutOwnedSolves_IsNotNew() {
        var s = StatsSummary.Make([Free("hajime", 40)], NoCounters with { DaysPlayed = 2 }, new DailyHistory(), Today);
        Assert.False(s.IsNew);
    }

    [Fact]
    public void ReverseSolves_ShowOnlyWhenThereAreSome() {
        var none = StatsSummary.Make([Free("hajime", 40, solved: 5)], NoCounters, new DailyHistory(), Today);
        Assert.Equal(0, none.ReverseSolved);
        Assert.False(none.ShowReverse);

        var some = StatsSummary.Make([Free("hajime", 40, solved: 5)], NoCounters, new DailyHistory(), Today, reverseSolved: 3);
        Assert.Equal(3, some.ReverseSolved);
        Assert.True(some.ShowReverse);
        Assert.Equal(5, some.Solved);   // reverse solves are not counted as levels solved
    }
}
