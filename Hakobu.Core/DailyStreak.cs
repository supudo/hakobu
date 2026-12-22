namespace Hakobu.Core;

// The gentle streak of the daily puzzle (feature-ideas.md idea 6), the same rule as Mojiri's StudyStreak and Atelas'
// SessionStats. A streak is a run of days on which the daily puzzle was solved. One missed day between two solved
// days is a rest day and keeps the streak, as long as no other rest day of the same streak is within 7 days of it (at
// most one in any 7 days). Two missed days in a row end it. Rest days keep the streak but don't add to it: the count
// is the solved days. Today without a solve doesn't end the streak; when yesterday was missed it is a rest day until
// the end of today, if the rule allows one there.
// The app never says a streak was lost: an ended streak is simply not shown, and the next solve starts a new one.
// Separate from the "Daily habit" achievement's day streak (Services/AchievementBook), which counts days with any solve.
// Days after today (the clock was set back) are left out of the current streak and the calendar, never deleted.
public static class DailyStreak {
    public const int RestSpacingDays = 7;

    // The streak shown now: ending today, or still alive although today has no solve yet (the last solved day was
    // yesterday, or the day before with yesterday as a rest day). StreakRun.None when there is none.
    public static StreakRun Current(IReadOnlySet<DateOnly> days, DateOnly today) {
        if (days.Contains(today)) {
            return Chain(days, today);
        }
        var yesterday = today.AddDays(-1);
        if (days.Contains(yesterday)) {
            return Chain(days, yesterday);
        }
        if (days.Contains(today.AddDays(-2))) {
            var chain = Chain(days, today.AddDays(-2));
            // Yesterday is a rest day; the streak lives until the end of today.
            if (CanRest(chain.RestDays, yesterday)) {
                return chain with { RestDays = [yesterday, .. chain.RestDays], AliveUntil = today };
            }
        }
        return StreakRun.None;
    }

    // The longest streak ever, same rule. Only the last day of each run of solved days needs to be tried as the end:
    // a streak can always be extended by the next day.
    public static int Best(IReadOnlySet<DateOnly> days) {
        int best = 0;
        foreach (var day in days) {
            if (!days.Contains(day.AddDays(1))) {
                best = Math.Max(best, Chain(days, day).Days);
            }
        }
        return best;
    }

    // Every rest day up to today (the calendar does not mark them as missed): the rest days of each streak as it
    // stood on its last solved day, plus yesterday when it is today's rest day. A day that was a rest day when it
    // happened stays one, also when a later miss ended that streak.
    public static HashSet<DateOnly> RestDays(IReadOnlySet<DateOnly> days, DateOnly today) {
        var rest = new HashSet<DateOnly>(Current(days, today).RestDays);
        foreach (var end in days.Where(d => d <= today && !days.Contains(d.AddDays(1)))) {
            rest.UnionWith(Chain(days, end).RestDays);
        }
        return rest;
    }

    // What the banner and Home's tile show.
    public static StreakSummary Summary(DailyHistory history, DateOnly today) {
        var all = history.SolvedDays;
        var upToToday = all.Where(d => d <= today).ToHashSet();
        var current = Current(upToToday, today);
        int best = Math.Max(Best(all), current.Days);
        return new StreakSummary(current.Days, best, upToToday.Contains(today));
    }

    // The streak that ends on the solved day `end`, walking back day by day.
    private static StreakRun Chain(IReadOnlySet<DateOnly> days, DateOnly end) {
        int count = 0;
        var rest = new List<DateOnly>();
        var day = end;
        while (true) {
            if (days.Contains(day)) {
                count++;
            } else if (days.Contains(day.AddDays(-1)) && CanRest(rest, day)) {
                rest.Add(day);
            } else {
                break;
            }
            day = day.AddDays(-1);
        }
        // Without a solve it lives through the next day, and one more if that day can be a rest day.
        var next = end.AddDays(1);
        return new StreakRun(count, rest, day.AddDays(1), CanRest(rest, next) ? next.AddDays(1) : next);
    }

    private static bool CanRest(IEnumerable<DateOnly> rest, DateOnly day) =>
        rest.All(r => Math.Abs(r.DayNumber - day.DayNumber) >= RestSpacingDays);
}

// A streak: solved days, its rest days (newest first), its first day, and the last day on which a solve still
// continues it.
public sealed record StreakRun(int Days, IReadOnlyList<DateOnly> RestDays, DateOnly Start, DateOnly AliveUntil) {
    public static StreakRun None { get; } = new(0, [], DateOnly.MinValue, DateOnly.MinValue);
}

// The banner's numbers: the current streak (0: none, the calm invitation), the best streak, and whether today's
// puzzle is solved.
public sealed record StreakSummary(int Current, int Best, bool SolvedToday);

// How the calendar marks a day.
public enum DayMark {
    Plain,      // no pick known (before the first daily puzzle, nothing left that day), or a rest day
    Solved,     // solved that day
    Fewest,     // solved that day in the fewest pushes
    Missed,     // had a pick, not solved, and not a rest day
    Today,      // today, not solved yet
    Future,     // after today
}

// One day of the calendar. Level is the day's level (past days and today open it), or null.
public sealed record CalendarDay(DateOnly Date, DayMark Mark, LevelRef? Level, bool IsToday);

// The Daily screen's month calendar: only days the app knows about are marked.
public static class DailyCalendar {
    // Every day of the month, from the 1st. today is the daily puzzle's today (Debug builds may move it); todayPick is
    // today's level, or null when no open level is left.
    public static IReadOnlyList<CalendarDay> Month(DailyHistory history, int year, int month, DateOnly today, LevelRef? todayPick) {
        var solved = history.SolvedDays.Where(d => d <= today).ToHashSet();
        var rest = DailyStreak.RestDays(solved, today);
        int count = DateTime.DaysInMonth(year, month);
        var days = new List<CalendarDay>(count);
        for (int d = 1; d <= count; d++) {
            var date = new DateOnly(year, month, d);
            var entry = history[date];
            if (date > today) {
                days.Add(new CalendarDay(date, DayMark.Future, null, false));
                continue;
            }
            if (date == today) {
                var mark = entry?.Outcome switch {
                    DailyOutcome.Solved => DayMark.Solved,
                    DailyOutcome.Fewest => DayMark.Fewest,
                    _ => DayMark.Today,
                };
                days.Add(new CalendarDay(date, mark, todayPick ?? entry?.Level, true));
                continue;
            }
            if (entry == null) {
                days.Add(new CalendarDay(date, DayMark.Plain, null, false));
                continue;
            }
            var past = entry.Outcome switch {
                DailyOutcome.Solved => DayMark.Solved,
                DailyOutcome.Fewest => DayMark.Fewest,
                _ => rest.Contains(date) ? DayMark.Plain : DayMark.Missed,
            };
            days.Add(new CalendarDay(date, past, entry.Level, false));
        }
        return days;
    }

    // The months the calendar pages through: from the month of the first daily puzzle (at most a year back) to
    // today's month.
    public static (DateOnly First, DateOnly Last) Range(DailyHistory history, DateOnly today) {
        var last = new DateOnly(today.Year, today.Month, 1);
        var first = history.First is { } f && f < last ? new DateOnly(f.Year, f.Month, 1) : last;
        var limit = last.AddMonths(-12);
        return (first < limit ? limit : first, last);
    }
}
