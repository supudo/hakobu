namespace Hakobu.Services;

using System.Globalization;

// The app's side of the daily puzzle (Hakobu.Core/DailyPick): it reads the player's open and solved levels and the
// owned packs, and keeps the two things the pick needs between runs in the default Preferences file (player
// progress, so it is in the backup):
// - daily_seed: a random number made once per install, so two players do not get the same sequence;
// - daily_record: the last pick (DailyRecord), so today's level stays until local midnight;
// - daily_history: one entry per day with a pick (DailyHistory: date, level, outcome), about a year, for the Daily
//   screen's gentle streak and calendar (Hakobu.Core/DailyStreak).
// Used by the Daily screen (Screens/Daily), Home's tile, the widget (Services/WidgetPublisher), the hakobu://daily link
// (Navigation/DeepLinks) and its shortcut.
public static class DailyPuzzle {
    private const string SeedKey = "daily_seed";
    private const string RecordKey = "daily_record";
    private const string HistoryKey = "daily_history";
    private const string DayOffsetKey = "debug_day_offset";

    // Debug builds can move the date the daily puzzle and the widget use ("Widget: next day" in Settings › About), so
    // the day change can be tested without changing the phone's date. Always 0 in Release.
    public static int DayOffset {
#if DEBUG
        get => Preferences.Default.Get(DayOffsetKey, 0);
        set => Preferences.Default.Set(DayOffsetKey, value);
#else
        get => 0;
        set { }
#endif
    }

    // Now, as the daily puzzle sees it (local time, moved by DayOffset).
    public static DateTime Now => DateTime.Now.AddDays(DayOffset);

    public static DateOnly Today => DateOnly.FromDateTime(Now);

    // Raised when the history changes (today's pick made, solved, or solved in the fewest pushes).
    public static event Action? Changed;

    // Today's level and the days ahead. Makes and stores today's pick when there is none yet, and writes today's
    // history entry. Read Preferences on the main thread, as everywhere else.
    public static async Task<DailyResult> GetAsync() {
        var (packs, open, solved) = await LevelsAsync();
        var today = Today;
        var stored = DailyRecord.Parse(Preferences.Default.Get(RecordKey, ""));
        // The history already has today with another level (the clock was set back, or the Debug day offset turned back):
        // today's pick is that day's level again, as if it had just been made, so the card and the calendar agree.
        if (History()[today] is { } known && stored?.LevelFor(today) != known.Level) {
            stored = new DailyRecord(new[] { new DailyDay(today, known.Level) });
        }
        var input = new DailyInput(today, open, solved, Seed(), packs.All(p => Purchases.Owns(p.Info)), stored);
        var result = DailyPick.Make(input);
        string record = result.ToRecord().Serialize();
        if (record != Preferences.Default.Get(RecordKey, "")) {
            Preferences.Default.Set(RecordKey, record);
        }
        if (result.Pick is { } pick) {
            // Today's pick can only be solved today: it is picked from unsolved levels and kept until midnight.
            var outcome = !result.PickSolved ? DailyOutcome.Unsolved : Outcome(pick);
            SetToday(new DailyEntry(result.Today, pick, outcome));
        }
        return result;
    }

    // The history of the daily puzzle (the streak and the calendar).
    public static DailyHistory History() => DailyHistory.Parse(Preferences.Default.Get(HistoryKey, ""));

    // A level was just solved (Play): when it is today's daily puzzle, today counts for the streak. Done at once, not
    // later through GetAsync, so a solve just before midnight is not lost. A level the widget promised for today,
    // solved before the app made today's pick, becomes today's pick (as GetAsync would have made it).
    public static void NoteSolved(string pack, int index) {
        var today = Today;
        var level = new LevelRef(pack, index);
        var record = DailyRecord.Parse(Preferences.Default.Get(RecordKey, ""));
        if (record == null || record.LevelFor(today) != level) {
            return;
        }
        if (record.Days[0].Date != today) {
            Preferences.Default.Set(RecordKey, record.MadeOn(today, level).Serialize());
        }
        SetToday(new DailyEntry(today, level, Outcome(level)));
    }

    // Solved, or solved in the fewest pushes (two stars).
    private static DailyOutcome Outcome(LevelRef level) =>
        Progress.Stars(level.Pack, level.Index) >= GameRules.StarsForFewestPushes ? DailyOutcome.Fewest : DailyOutcome.Solved;

    private static void SetToday(DailyEntry entry) {
        var history = History();
        if (history.Set(entry)) {
            Preferences.Default.Set(HistoryKey, history.Serialize());
            Changed?.Invoke();
        }
    }

    // Every pack, the open levels (owned packs, unlocked levels, in catalog order) and every solved level. Also used by
    // Surprise me (Services/Surprise).
    public static async Task<(IReadOnlyList<LevelPack> Packs, List<LevelRef> Open, HashSet<LevelRef> Solved)> LevelsAsync() {
        var packs = await LevelLibrary.GetAllAsync();
        var open = new List<LevelRef>();
        var solved = new HashSet<LevelRef>();
        foreach (var pack in packs) {
            bool owned = Purchases.Owns(pack.Info);
            for (int i = 0; i < pack.Levels.Count; i++) {
                if (Progress.IsSolved(pack.Id, i)) {
                    solved.Add(new LevelRef(pack.Id, i));
                }
                if (owned && Progress.IsUnlocked(pack.Id, i)) {
                    open.Add(new LevelRef(pack.Id, i));
                }
            }
        }
        return (packs, open, solved);
    }

    private static int Seed() {
        if (Preferences.Default.ContainsKey(SeedKey)) {
            return Preferences.Default.Get(SeedKey, 0);
        }
        int seed = Random.Shared.Next();
        Preferences.Default.Set(SeedKey, seed);
        return seed;
    }

    // "2026-12-22" (the widget snapshot's day keys).
    public static string DayKey(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
