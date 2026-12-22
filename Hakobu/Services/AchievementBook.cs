namespace Hakobu.Services;

using System.Globalization;

// One achievement. Pack is null for a general one. Achievement text is English only (decided 2026-12-21),
// so it lives here and not in the resx files.
public sealed record Achievement(string Id, string Icon, string Title, string Description, int Target, PackInfo? Pack);

// An achievement with the player's progress toward it and the time it was earned (null while locked).
public sealed record AchievementState(Achievement Achievement, int Progress, DateTime? Earned) {
    public bool IsEarned => Earned != null;
}

// Achievements (documentation/achievements.md; pattern from Mojiri's AchievementService):
// general ones over every owned pack, and five for each pack, shown once the pack is owned. Progress is
// always worked out again from Progress and a few counters; only the unlock time is stored, once, so an
// achievement stays earned when its condition later stops being true (a streak that ended).
// The first check unlocks what was already reached quietly: no pop-up for old progress.
public static class AchievementBook {
    private const string UnlockKeyPrefix = "ach_unlocked_";   // UTC ticks
    private const string ReadyKey = "ach_ready";
    private const string PushesKey = "ach_pushes";
    private const string UndosKey = "ach_undos";
    private const string CleanKey = "ach_clean";              // solves without undo
    private const string NoHintKey = "ach_no_hint";           // solves without a hint
    private const string NightKey = "ach_night";              // solves between midnight and 5 am
    private const string StreakDayKey = "ach_streak_day";     // yyyy-MM-dd of the last day with a solve
    private const string StreakKey = "ach_streak";            // days in a row, up to that day
    private const string BestStreakKey = "ach_best_streak";
    private const string SolveDaysKey = "ach_solve_days";     // different days with a solve (the review rule)

    private static readonly SemaphoreSlim Lock = new(1, 1);
    private static int _pushes, _undos;   // not yet written to Preferences

    // Raised after unlocks are stored (Home's tile, the Achievements screen).
    public static event Action? Changed;

    // ---------------------------------------------------------------------
    // Counters, fed by Play
    // ---------------------------------------------------------------------

    public static void AddPush() => _pushes++;

    public static void AddUndo() => _undos++;

    // A level was solved now; usedUndo / usedHint: during this attempt.
    public static void RecordSolve(bool usedUndo, bool usedHint) {
        Flush();
        var prefs = Preferences.Default;
        if (!usedUndo) {
            prefs.Set(CleanKey, prefs.Get(CleanKey, 0) + 1);
        }
        if (!usedHint) {
            prefs.Set(NoHintKey, prefs.Get(NoHintKey, 0) + 1);
        }
        var now = DateTime.Now;
        if (now.Hour < 5) {
            prefs.Set(NightKey, prefs.Get(NightKey, 0) + 1);
        }
        string today = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        string last = prefs.Get(StreakDayKey, "");
        if (last != today) {
            // Before this counter existed, a stored last day means at least one earlier day.
            prefs.Set(SolveDaysKey, prefs.Get(SolveDaysKey, last.Length > 0 ? 1 : 0) + 1);
            string yesterday = now.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            int streak = last == yesterday ? prefs.Get(StreakKey, 0) + 1 : 1;
            prefs.Set(StreakDayKey, today);
            prefs.Set(StreakKey, streak);
            prefs.Set(BestStreakKey, Math.Max(streak, prefs.Get(BestStreakKey, 0)));
        }
    }

    // Different days with a solve (Services/StoreReview).
    public static int SolveDays {
        get {
            var prefs = Preferences.Default;
            return prefs.Get(SolveDaysKey, prefs.Get(StreakDayKey, "").Length > 0 ? 1 : 0);
        }
    }

    // Writes the push and undo counts kept in memory (after a solve, when Play goes away).
    public static void Flush() {
        var prefs = Preferences.Default;
        if (_pushes > 0) {
            prefs.Set(PushesKey, prefs.Get(PushesKey, 0) + _pushes);
            _pushes = 0;
        }
        if (_undos > 0) {
            prefs.Set(UndosKey, prefs.Get(UndosKey, 0) + _undos);
            _undos = 0;
        }
    }

    // ---------------------------------------------------------------------
    // The catalog
    // ---------------------------------------------------------------------

    public static IReadOnlyList<Achievement> General { get; } = new Achievement[] {
        new("first_solve", "ic_box", "First carry", "Solve your first level", 1, null),
        new("solved_10", "ic_grid", "Getting the hang", "Solve 10 levels", 10, null),
        new("solved_50", "ic_grid", "Warehouse hand", "Solve 50 levels", 50, null),
        new("solved_100", "ic_medal", "Head mover", "Solve 100 levels", 100, null),
        new("solved_250", "ic_cup", "Hakobu master", "Solve 250 levels", 250, null),
        new("clean_hands", "ic_hand", "Clean hands", "Solve a level without using undo", 1, null),
        new("no_hint_10", "ic_eye", "On your own", "Solve 10 levels without a hint", 10, null),
        new("perfect_10", "ic_star", "Perfectionist", "Match the fewest pushes 10 times", 10, null),
        new("night_owl", "ic_moon", "Night owl", "Solve a level after midnight", 1, null),
        new("streak_7", "ic_streak", "Daily habit", "Keep a 7-day streak", 7, null),
        new("pushes_1000", "ic_dpad", "Heavy lifter", "Push 1,000 boxes", 1000, null),
        new("undos_1000", "ic_undo", "Second thoughts", "Undo 1,000 moves", 1000, null),
        new("first_pack", "ic_check", "Pack finished", "Solve every level in a pack", 1, null),
    };

    // A pack's five, the same pattern in every pack.
    public static IReadOnlyList<Achievement> ForPack(LevelPack pack) {
        var info = pack.Info;
        string name = info.Name;
        int count = pack.Levels.Count;
        return new Achievement[] {
            new($"{info.Id}_first", "ic_play", $"{name} begins", $"Solve a level in {name}", 1, info),
            new($"{info.Id}_half", "ic_sun", $"Halfway through {name}", $"Solve {count / 2} levels in {name}", count / 2, info),
            new($"{info.Id}_done", "ic_check", $"{name} complete", $"Solve every level in {name}", count, info),
            new($"{info.Id}_perfect", "ic_star", $"{name} perfected", $"Solve every level in {name} in its fewest pushes", count, info),
            new($"{info.Id}_summit", "ic_shield", $"{name} summit", $"Solve the last level of {name}", 1, info),
        };
    }

    // ---------------------------------------------------------------------
    // Progress and unlocks
    // ---------------------------------------------------------------------

    // Every achievement the player can see (general, then each owned pack's), with progress and unlock time.
    public static async Task<IReadOnlyList<AchievementState>> GetAsync() {
        var packs = (await LevelLibrary.GetAllAsync()).Where(p => Purchases.Owns(p.Info)).ToList();
        return Evaluate(packs);
    }

    // The first, quiet check (old progress unlocks without a pop-up). Later checks belong to Play, which shows them.
    public static async Task EnsureReadyAsync() {
        if (!Preferences.Default.Get(ReadyKey, false)) {
            await CheckAsync();
        }
    }

    // Stores what was newly reached and returns the ones to celebrate (none on the first, quiet check).
    public static async Task<IReadOnlyList<Achievement>> CheckAsync() {
        var packs = (await LevelLibrary.GetAllAsync()).Where(p => Purchases.Owns(p.Info)).ToList();
        await Lock.WaitAsync();
        try {
            var states = Evaluate(packs);
            var reached = states.Where(s => !s.IsEarned && s.Progress >= s.Achievement.Target).Select(s => s.Achievement).ToList();
            bool quiet = !Preferences.Default.Get(ReadyKey, false);
            long now = DateTime.UtcNow.Ticks;
            foreach (var a in reached) {
                Preferences.Default.Set(UnlockKeyPrefix + a.Id, now);
            }
            Preferences.Default.Set(ReadyKey, true);
            if (reached.Count > 0) {
                Changed?.Invoke();
            }
            return quiet ? Array.Empty<Achievement>() : reached;
        } catch (Exception e) {
            // Achievements are extras: never let them break play.
            System.Diagnostics.Debug.WriteLine($"Achievement check failed: {e}");
            return Array.Empty<Achievement>();
        } finally {
            Lock.Release();
        }
    }

    private static List<AchievementState> Evaluate(IReadOnlyList<LevelPack> packs) {
        var prefs = Preferences.Default;
        int solved = packs.Sum(Progress.SolvedCount);
        int perfect = packs.Sum(Progress.OptimalCount);
        int packsDone = packs.Count(p => Progress.SolvedCount(p) == p.Levels.Count);
        int streak = prefs.Get(BestStreakKey, 0);
        var list = new List<AchievementState>();
        foreach (var a in General) {
            int progress = a.Id switch {
                "clean_hands" => prefs.Get(CleanKey, 0),
                "no_hint_10" => prefs.Get(NoHintKey, 0),
                "perfect_10" => perfect,
                "night_owl" => prefs.Get(NightKey, 0),
                "streak_7" => streak,
                "pushes_1000" => prefs.Get(PushesKey, 0) + _pushes,
                "undos_1000" => prefs.Get(UndosKey, 0) + _undos,
                "first_pack" => packsDone,
                _ => solved,
            };
            list.Add(State(a, progress));
        }
        foreach (var pack in packs) {
            int done = Progress.SolvedCount(pack);
            foreach (var a in ForPack(pack)) {
                int progress = a.Id[(pack.Id.Length + 1)..] switch {
                    "perfect" => Progress.OptimalCount(pack),
                    "summit" => Progress.IsSolved(pack.Id, pack.Levels.Count - 1) ? 1 : 0,
                    _ => done,
                };
                list.Add(State(a, progress));
            }
        }
        return list;
    }

    private static AchievementState State(Achievement a, int progress) {
        long ticks = Preferences.Default.Get(UnlockKeyPrefix + a.Id, 0L);
        return new AchievementState(a, Math.Min(progress, a.Target), ticks > 0 ? new DateTime(ticks, DateTimeKind.Utc) : null);
    }
}
