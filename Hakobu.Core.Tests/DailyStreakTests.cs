namespace Hakobu.Core.Tests;

using Hakobu.Core;

public class DailyStreakTests {
    // A Thursday: the week edges (Monday to Sunday) fall on Dec 21 and Dec 27.
    private static readonly DateOnly Today = new(2026, 12, 24);

    private static readonly LevelRef A = new("hajime", 3);
    private static readonly LevelRef B = new("ocha", 7);

    private static DateOnly Ago(int days) => Today.AddDays(-days);

    private static HashSet<DateOnly> Days(params int[] ago) => ago.Select(Ago).ToHashSet();

    // A history with these days solved and these days picked and not solved.
    private static DailyHistory History(int[] solved, int[]? unsolved = null, int[]? fewest = null) {
        var history = new DailyHistory();
        foreach (int d in solved) {
            history.Set(new DailyEntry(Ago(d), A, DailyOutcome.Solved));
        }
        foreach (int d in unsolved ?? []) {
            history.Set(new DailyEntry(Ago(d), B, DailyOutcome.Unsolved));
        }
        foreach (int d in fewest ?? []) {
            history.Set(new DailyEntry(Ago(d), A, DailyOutcome.Fewest));
        }
        return history;
    }

    [Fact]
    public void NoSolvedDays_NoStreak() {
        Assert.Equal(0, DailyStreak.Current(Days(), Today).Days);
        Assert.Equal(0, DailyStreak.Best(Days()));
    }

    [Fact]
    public void ConsecutiveDays_CountEveryDay() {
        Assert.Equal(4, DailyStreak.Current(Days(0, 1, 2, 3), Today).Days);
    }

    [Fact]
    public void TodayNotPlayedYet_KeepsYesterdaysStreak() {
        var run = DailyStreak.Current(Days(1, 2, 3), Today);
        Assert.Equal(3, run.Days);
        // Today may still be a rest day: a solve tomorrow keeps it too.
        Assert.Equal(Today.AddDays(1), run.AliveUntil);
    }

    [Fact]
    public void OneMissedDay_IsARestDay() {
        // Solved, missed one, solved: the streak holds and counts only the solved days.
        var run = DailyStreak.Current(Days(0, 1, 3, 4), Today);
        Assert.Equal(4, run.Days);
        Assert.Equal([Ago(2)], run.RestDays);
    }

    [Fact]
    public void YesterdayMissed_IsTodaysRestDay() {
        var run = DailyStreak.Current(Days(2, 3, 4), Today);
        Assert.Equal(3, run.Days);
        Assert.Contains(Ago(1), run.RestDays);
        Assert.Equal(Today, run.AliveUntil);
    }

    [Fact]
    public void TwoMissedDaysInARow_EndIt() {
        Assert.Equal(0, DailyStreak.Current(Days(3, 4, 5), Today).Days);
        // A solve after them starts again at 1.
        Assert.Equal(1, DailyStreak.Current(Days(0, 3, 4, 5), Today).Days);
    }

    [Fact]
    public void TwoRestDaysWithinSevenDays_EndIt() {
        // Missed Ago(2) and Ago(5): 3 days apart, so only the newer is a rest day.
        var run = DailyStreak.Current(Days(0, 1, 3, 4, 6, 7), Today);
        Assert.Equal(4, run.Days);
        Assert.Equal(Ago(4), run.Start);
    }

    [Fact]
    public void RestDaysSevenDaysApart_BothKeepIt() {
        // Missed Ago(1) and Ago(8): one in any 7 days.
        var run = DailyStreak.Current(Days(0, 2, 3, 4, 5, 6, 7, 9, 10), Today);
        Assert.Equal(9, run.Days);
        Assert.Equal([Ago(1), Ago(8)], run.RestDays);
    }

    [Fact]
    public void RestDay_AcrossTheWeekEdge() {
        // Sunday Dec 20 missed between Saturday and Monday: the 7-day spacing ignores calendar weeks.
        var days = new HashSet<DateOnly> { new(2026, 12, 18), new(2026, 12, 19), new(2026, 12, 21), new(2026, 12, 22), new(2026, 12, 23), new(2026, 12, 24) };
        var run = DailyStreak.Current(days, Today);
        Assert.Equal(6, run.Days);
        Assert.Equal([new DateOnly(2026, 12, 20)], run.RestDays);

        // A second missed day, Wednesday Dec 16, four days before the Sunday: within 7 days, so the streak starts after it.
        var withEarlier = new HashSet<DateOnly>(days) { new(2026, 12, 15), new(2026, 12, 17) };
        var longer = DailyStreak.Current(withEarlier, Today);
        Assert.Equal(new DateOnly(2026, 12, 17), longer.Start);
        Assert.Equal(7, longer.Days);
    }

    [Fact]
    public void Best_KeepsTheLongestEnded() {
        var days = Days(0, 1, 10, 11, 12, 13, 14);
        Assert.Equal(2, DailyStreak.Current(days, Today).Days);
        Assert.Equal(5, DailyStreak.Best(days));
    }

    [Fact]
    public void Summary_StartsAgainQuietly() {
        var history = History(solved: [0, 5, 6, 7]);
        var summary = DailyStreak.Summary(history, Today);
        Assert.Equal(1, summary.Current);
        Assert.Equal(3, summary.Best);
        Assert.True(summary.SolvedToday);
    }

    [Fact]
    public void Summary_None_WhenNothingSolved() {
        var summary = DailyStreak.Summary(History(solved: [], unsolved: [0, 1]), Today);
        Assert.Equal(new StreakSummary(0, 0, false), summary);
    }

    [Fact]
    public void ClockSetBack_IgnoresDaysAfterToday() {
        // Days solved after "today" (the clock went back, or a Debug day offset was turned off) do not count now, and
        // are kept for the best streak and for when the clock catches up.
        var history = History(solved: [-4, -3, -2, 1, 2]);
        var summary = DailyStreak.Summary(history, Today);
        Assert.Equal(2, summary.Current);
        Assert.Equal(3, summary.Best);
        Assert.False(summary.SolvedToday);
        Assert.NotNull(history[Ago(-4)]);
    }

    [Fact]
    public void DayOffset_MovesTodayWithIt() {
        // The Debug day offset gives the rule a later today: the days solved on the shifted dates make the streak.
        var history = History(solved: [0]);
        for (int offset = 1; offset <= 5; offset++) {
            history.Set(new DailyEntry(Today.AddDays(offset), A, DailyOutcome.Solved));
        }
        Assert.Equal(6, DailyStreak.Summary(history, Today.AddDays(5)).Current);
        // Skipping one shifted day holds it, skipping two more starts again.
        Assert.Equal(6, DailyStreak.Summary(history, Today.AddDays(7)).Current);
        Assert.Equal(0, DailyStreak.Summary(history, Today.AddDays(8)).Current);
        Assert.Equal(6, DailyStreak.Summary(history, Today.AddDays(8)).Best);
    }

    [Fact]
    public void Calendar_MarksOnlyKnownDays() {
        var history = History(solved: [1], unsolved: [3, 4, 2], fewest: [5]);
        var month = DailyCalendar.Month(history, 2026, 12, Today, A);
        DayMark Mark(int ago) => month[Ago(ago).Day - 1].Mark;

        Assert.Equal(31, month.Count);
        Assert.Equal(DayMark.Today, Mark(0));
        Assert.Equal(DayMark.Solved, Mark(1));
        Assert.Equal(DayMark.Missed, Mark(2));
        Assert.Equal(DayMark.Missed, Mark(3));
        Assert.Equal(DayMark.Missed, Mark(4));
        Assert.Equal(DayMark.Fewest, Mark(5));
        Assert.Equal(DayMark.Plain, Mark(6));     // before the first daily puzzle
        Assert.Equal(DayMark.Future, Mark(-1));
        Assert.Equal(A, month[Today.Day - 1].Level);
        Assert.Equal(B, month[Ago(2).Day - 1].Level);
        Assert.Null(month[Ago(6).Day - 1].Level);
    }

    [Fact]
    public void Calendar_RestDayIsNotMissed() {
        var history = History(solved: [0, 2, 3], unsolved: [1, 5]);
        var month = DailyCalendar.Month(history, 2026, 12, Today, A);
        Assert.Equal(DayMark.Plain, month[Ago(1).Day - 1].Mark);
        Assert.Equal(B, month[Ago(1).Day - 1].Level);   // still opens its level
        Assert.Equal(DayMark.Missed, month[Ago(5).Day - 1].Mark);
        Assert.Equal(DayMark.Solved, month[Today.Day - 1].Mark);
        Assert.True(month[Today.Day - 1].IsToday);
    }

    [Fact]
    public void Calendar_RestDayOfAnEndedStreak_StaysRest() {
        // Solved 12..10, rest 9, solved 8..4, missed 3 (a second miss within 7 days: the old streak ends there, the
        // new one rests on 3), solved 2, missed 1, today not played. 9 was a rest day while that streak lasted: not missed.
        var history = History(solved: [12, 11, 10, 8, 7, 6, 5, 4, 2], unsolved: [9, 3, 1]);
        var month = DailyCalendar.Month(history, 2026, 12, Today, A);
        Assert.Equal(DayMark.Plain, month[Ago(9).Day - 1].Mark);
        Assert.Equal(DayMark.Plain, month[Ago(3).Day - 1].Mark);
        // Yesterday can't be today's rest day (3 is within 7 days): missed, and the streak has ended.
        Assert.Equal(DayMark.Missed, month[Ago(1).Day - 1].Mark);
        Assert.Equal(0, DailyStreak.Summary(history, Today).Current);
    }

    [Fact]
    public void Calendar_TwoMissedDays_AreMissed() {
        var history = History(solved: [4, 5], unsolved: [2, 3]);
        var month = DailyCalendar.Month(history, 2026, 12, Today, A);
        Assert.Equal(DayMark.Missed, month[Ago(2).Day - 1].Mark);
        Assert.Equal(DayMark.Missed, month[Ago(3).Day - 1].Mark);
    }

    [Fact]
    public void Calendar_YesterdayMissed_IsTodaysRestDay() {
        var history = History(solved: [2, 3], unsolved: [1]);
        var month = DailyCalendar.Month(history, 2026, 12, Today, A);
        Assert.Equal(DayMark.Plain, month[Ago(1).Day - 1].Mark);
    }

    [Fact]
    public void Calendar_Range_FromFirstMonthToToday() {
        var history = History(solved: [60]);
        var (first, last) = DailyCalendar.Range(history, Today);
        Assert.Equal(new DateOnly(2026, 10, 1), first);
        Assert.Equal(new DateOnly(2026, 12, 1), last);
        Assert.Equal((last, last), DailyCalendar.Range(new DailyHistory(), Today));
    }

    [Fact]
    public void History_RoundTrips() {
        var history = History(solved: [1], unsolved: [2], fewest: [0]);
        var text = history.Serialize();
        Assert.StartsWith("2026-12-24=hajime/3:f;", text);
        var back = DailyHistory.Parse(text);
        Assert.Equal(history.Entries, back.Entries);
        Assert.Equal(0, DailyHistory.Parse("nonsense;2026-13-01=a/1:s;2026-12-01=a/x:s;2026-12-02=a/1:z").Count);
    }

    [Fact]
    public void History_SolvedDayNeverGoesBack() {
        var history = new DailyHistory();
        Assert.True(history.Set(new DailyEntry(Today, A, DailyOutcome.Unsolved)));
        Assert.False(history.Set(new DailyEntry(Today, A, DailyOutcome.Unsolved)));
        Assert.True(history.Set(new DailyEntry(Today, A, DailyOutcome.Solved)));
        Assert.False(history.Set(new DailyEntry(Today, A, DailyOutcome.Unsolved)));
        Assert.False(history.Set(new DailyEntry(Today, B, DailyOutcome.Unsolved)));
        Assert.True(history.Set(new DailyEntry(Today, A, DailyOutcome.Fewest)));
        Assert.False(history.Set(new DailyEntry(Today, A, DailyOutcome.Solved)));
        Assert.Equal(DailyOutcome.Fewest, history[Today]!.Outcome);

        // An unsolved day may change its level (the pick was dropped).
        Assert.True(history.Set(new DailyEntry(Ago(1), A, DailyOutcome.Unsolved)));
        Assert.True(history.Set(new DailyEntry(Ago(1), B, DailyOutcome.Unsolved)));
    }

    [Fact]
    public void History_KeepsAboutAYear() {
        var history = new DailyHistory();
        for (int d = 0; d < 500; d++) {
            history.Set(new DailyEntry(Ago(d), A, DailyOutcome.Solved));
        }
        Assert.Equal(DailyHistory.KeepDays, history.Count);
        Assert.Equal(Ago(DailyHistory.KeepDays - 1), history.First);
    }

    [Fact]
    public void Record_LevelFor_MadeOrPromised() {
        var record = new DailyRecord([new DailyDay(Ago(1), A), new DailyDay(Today, B), new DailyDay(Today.AddDays(1), A)]);
        Assert.Equal(A, record.LevelFor(Ago(1)));
        Assert.Equal(B, record.LevelFor(Today));
        Assert.Null(record.LevelFor(Today.AddDays(5)));

        var made = record.MadeOn(Today, B);
        Assert.Equal(Today, made.Days[0].Date);
        Assert.Equal(B, made.LevelFor(Today));
        Assert.Equal(A, made.LevelFor(Today.AddDays(1)));
        Assert.Equal(2, made.Days.Count);
    }
}
