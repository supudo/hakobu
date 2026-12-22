namespace Hakobu.Core;

using System.Globalization;

// How a day's daily puzzle went: picked and not solved that day, solved, or solved in the fewest pushes.
public enum DailyOutcome {
    Unsolved,
    Solved,
    Fewest,
}

// One day of the daily puzzle history: the date, its level and how it went.
public sealed record DailyEntry(DateOnly Date, LevelRef Level, DailyOutcome Outcome) {
    public bool IsSolved => Outcome != DailyOutcome.Unsolved;
}

// The daily puzzle's history (the Daily screen's streak and calendar): one entry per day that had a pick. A day's
// entry is written when the app makes or reads that day's pick, and changed only on that day, so solving a past
// day's level later (a replay from the calendar) changes nothing. About a year is kept (KeepDays).
// Stored as one line, newest first: "2026-12-22=hajime/3:s;2026-12-21=ocha/0:u;…" (u unsolved, s solved, f fewest
// pushes). Anything it cannot read is skipped.
public sealed class DailyHistory {
    // The days kept, counted back from the newest entry.
    public const int KeepDays = 400;

    private readonly SortedDictionary<DateOnly, DailyEntry> _days = [];

    public DailyHistory() {
    }

    public DailyHistory(IEnumerable<DailyEntry> entries) {
        foreach (var entry in entries) {
            _days[entry.Date] = entry;
        }
        Trim();
    }

    public int Count => _days.Count;

    // Oldest first.
    public IEnumerable<DailyEntry> Entries => _days.Values;

    public DailyEntry? this[DateOnly date] => _days.TryGetValue(date, out var entry) ? entry : null;

    // The days on which the daily puzzle was solved (the streak counts them).
    public IReadOnlySet<DateOnly> SolvedDays => _days.Values.Where(e => e.IsSolved).Select(e => e.Date).ToHashSet();

    // The first day with a pick, or null.
    public DateOnly? First => _days.Count > 0 ? _days.Keys.First() : null;

    // Writes the day's entry. A day's outcome never goes back (solved stays solved, the fewest pushes stay), and a
    // solved day keeps its level. True when something changed.
    public bool Set(DailyEntry entry) {
        if (_days.TryGetValue(entry.Date, out var old)) {
            if (old == entry) {
                return false;
            }
            if (old.IsSolved && (entry.Level != old.Level || entry.Outcome <= old.Outcome)) {
                return false;
            }
        }
        _days[entry.Date] = entry;
        Trim();
        return true;
    }

    public string Serialize() => string.Join(';', _days.Values.Reverse().Select(e =>
        $"{e.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}={e.Level.Pack}/{e.Level.Index.ToString(CultureInfo.InvariantCulture)}:{Code(e.Outcome)}"));

    public static DailyHistory Parse(string? text) {
        var history = new DailyHistory();
        if (string.IsNullOrWhiteSpace(text)) {
            return history;
        }
        foreach (var part in text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) {
            int eq = part.IndexOf('=');
            int colon = part.LastIndexOf(':');
            if (eq < 0 || colon < eq || !DateOnly.TryParseExact(part[..eq], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) {
                continue;
            }
            string level = part[(eq + 1)..colon];
            int slash = level.LastIndexOf('/');
            if (slash <= 0 || !int.TryParse(level[(slash + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out int index)) {
                continue;
            }
            DailyOutcome? outcome = part[(colon + 1)..] switch {
                "u" => DailyOutcome.Unsolved,
                "s" => DailyOutcome.Solved,
                "f" => DailyOutcome.Fewest,
                _ => null,
            };
            if (outcome is { } o) {
                history._days[date] = new DailyEntry(date, new LevelRef(level[..slash], index), o);
            }
        }
        history.Trim();
        return history;
    }

    private static string Code(DailyOutcome outcome) => outcome switch {
        DailyOutcome.Solved => "s",
        DailyOutcome.Fewest => "f",
        _ => "u",
    };

    private void Trim() {
        if (_days.Count == 0) {
            return;
        }
        var oldest = _days.Keys.Last().AddDays(-(KeepDays - 1));
        foreach (var date in _days.Keys.Where(d => d < oldest).ToList()) {
            _days.Remove(date);
        }
    }
}
