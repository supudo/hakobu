namespace Hakobu.Services;

using System.Globalization;

// The app's side of the daily puzzle (Hakobu.Core/DailyPick): it reads the player's open and solved levels and the
// owned packs, and keeps the two things the pick needs between runs in the default Preferences file (player
// progress, so it is in the backup):
// - daily_seed: a random number made once per install, so two players do not get the same sequence;
// - daily_record: the last pick (DailyRecord), so today's level stays until local midnight.
// Used by the widget (Services/WidgetPublisher), the hakobu://daily link (Navigation/DeepLinks) and its shortcut.
public static class DailyPuzzle {
    private const string SeedKey = "daily_seed";
    private const string RecordKey = "daily_record";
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

    // Today's level and the days ahead. Makes and stores today's pick when there is none yet. Read Preferences on the
    // main thread, as everywhere else.
    public static async Task<DailyResult> GetAsync() {
        var (packs, open, solved) = await LevelsAsync();
        var input = new DailyInput(Today, open, solved, Seed(), packs.All(p => Purchases.Owns(p.Info)),
            DailyRecord.Parse(Preferences.Default.Get(RecordKey, "")));
        var result = DailyPick.Make(input);
        string record = result.ToRecord().Serialize();
        if (record != Preferences.Default.Get(RecordKey, "")) {
            Preferences.Default.Set(RecordKey, record);
        }
        return result;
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
