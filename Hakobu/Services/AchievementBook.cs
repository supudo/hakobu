namespace Hakobu.Services;

using System.Globalization;

// One achievement. Pack is null for a general one. Titles and descriptions come from the resx files (Ach_*);
// each pack's five titles are its own (documentation/stores/iap.md, section 5).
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
    // The Statistics screen's two counters (Screens/Stats), begun with that version; player progress, so they are in the
    // default Preferences file and the backup.
    private const string MovesKey = "stats_moves";            // every step, walks and pushes, not undos
    private const string TimeKey = "stats_time";              // seconds with Play's clock running
    private const string SinceKey = "stats_since";            // yyyy-MM-dd they began, or "all" (a fresh install)
    private const string SinceAll = "all";

    private static readonly SemaphoreSlim Lock = new(1, 1);
    private static int _pushes, _undos, _moves;   // not yet written to Preferences
    private static double _seconds;

    // Raised after unlocks are stored (Home's tile, the Achievements screen).
    public static event Action? Changed;

    // ---------------------------------------------------------------------
    // Counters, fed by Play
    // ---------------------------------------------------------------------

    public static void AddPush() => _pushes++;

    public static void AddUndo() => _undos++;

    // A step forward (a walk or a push, also a redone one).
    public static void AddMove() => _moves++;

    // Time with Play's clock running, added once: Play adds the clock's increase since it last counted.
    public static void AddPlayTime(TimeSpan time) {
        if (time > TimeSpan.Zero) {
            _seconds += time.TotalSeconds;
        }
    }

    // Marks the day the move and time counters began, once, at the first start of the version that has them. With no
    // play before (a fresh install) they cover all play, and the Statistics screen shows no "since" note.
    public static void StartCounters() {
        var prefs = Preferences.Default;
        if (prefs.ContainsKey(SinceKey)) {
            return;
        }
        bool played = prefs.Get(PushesKey, 0) > 0 || prefs.Get(UndosKey, 0) > 0 || prefs.Get(StreakDayKey, "").Length > 0;
        prefs.Set(SinceKey, played ? DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : SinceAll);
    }

    // The counters the Statistics screen shows, with what is not yet written.
    public static StatsCounters Counters() {
        var prefs = Preferences.Default;
        DateOnly? since = DateOnly.TryParseExact(prefs.Get(SinceKey, SinceAll), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? day : null;
        return new StatsCounters(
            prefs.Get(MovesKey, 0L) + _moves,
            prefs.Get(PushesKey, 0) + _pushes,
            TimeSpan.FromSeconds(prefs.Get(TimeKey, 0.0) + _seconds),
            SolveDays,
            prefs.Get(UndosKey, 0) + _undos,
            prefs.Get(CleanKey, 0),
            since);
    }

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

    // Writes the counts kept in memory (after a solve, when Play goes away, when the app is left).
    public static void Flush() {
        var prefs = Preferences.Default;
        if (_moves > 0) {
            prefs.Set(MovesKey, prefs.Get(MovesKey, 0L) + _moves);
            _moves = 0;
        }
        if (_seconds > 0) {
            prefs.Set(TimeKey, prefs.Get(TimeKey, 0.0) + _seconds);
            _seconds = 0;
        }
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

    // Catalog order (the design's): the level counts climb from 1 to every level, then the habits.
    // Icons from design/achievements/icons (07_badge_icons).
    public static IReadOnlyList<Achievement> General { get; } = new Achievement[] {
        new("first_solve", "ic_ach_flag", AppLanguages.Ach_FirstSolve_Title, AppLanguages.Ach_FirstSolve_Desc, 1, null),
        new("solved_10", "ic_box", AppLanguages.Ach_Solved10_Title, AppLanguages.Ach_Solved10_Desc, 10, null),
        new("solved_50", "ic_ach_two_crates", AppLanguages.Ach_Solved50_Title, AppLanguages.Ach_Solved50_Desc, 50, null),
        new("solved_100", "ic_ach_three_crates", AppLanguages.Ach_Solved100_Title, AppLanguages.Ach_Solved100_Desc, 100, null),
        new("solved_250", "ic_grid", AppLanguages.Ach_Solved250_Title, AppLanguages.Ach_Solved250_Desc, 250, null),
        new("solved_500", "ic_ach_five_hundred", AppLanguages.Ach_Solved500_Title, AppLanguages.Ach_Solved500_Desc, 500, null),
        new("solved_all", "ic_ach_all_levels", AppLanguages.Ach_SolvedAll_Title,
            Format(AppLanguages.Ach_SolvedAll_DescFormat, PackCatalog.TotalLevels), PackCatalog.TotalLevels, null),
        new("clean_hands", "ic_hand", AppLanguages.Ach_CleanHands_Title, AppLanguages.Ach_CleanHands_Desc, 1, null),
        new("no_hint_10", "ic_ach_nohint", AppLanguages.Ach_NoHint10_Title, AppLanguages.Ach_NoHint10_Desc, 10, null),
        new("perfect_10", "ic_ach_fewest", AppLanguages.Ach_Perfect10_Title, AppLanguages.Ach_Perfect10_Desc, 10, null),
        new("night_owl", "ic_ach_night", AppLanguages.Ach_NightOwl_Title, AppLanguages.Ach_NightOwl_Desc, 1, null),
        new("streak_7", "ic_ach_streak", AppLanguages.Ach_Streak7_Title, AppLanguages.Ach_Streak7_Desc, 7, null),
        new("pushes_1000", "ic_ach_push", AppLanguages.Ach_Pushes1000_Title, AppLanguages.Ach_Pushes1000_Desc, 1000, null),
        new("undos_1000", "ic_ach_undo", AppLanguages.Ach_Undos1000_Title, AppLanguages.Ach_Undos1000_Desc, 1000, null),
        new("first_pack", "ic_ach_complete", AppLanguages.Ach_FirstPack_Title, AppLanguages.Ach_FirstPack_Desc, 1, null),
    };

    // A pack's five, the same ids, goals and descriptions in every pack; the titles are the pack's own
    // (Ach_<Name>_<Type>_Title). The ids never change, so stored unlocks stay.
    public static IReadOnlyList<Achievement> ForPack(LevelPack pack) {
        var info = pack.Info;
        string name = info.Name;
        int count = pack.Levels.Count;
        return new Achievement[] {
            new($"{info.Id}_first", "ic_ach_pack_start", PackTitle(info, "First"), Format(AppLanguages.Ach_PackFirst_DescFormat, name), 1, info),
            new($"{info.Id}_half", "ic_ach_half", PackTitle(info, "Half"), Format(AppLanguages.Ach_PackHalf_DescFormat, count / 2, name), count / 2, info),
            new($"{info.Id}_done", "ic_ach_complete", PackTitle(info, "Done"), Format(AppLanguages.Ach_PackDone_DescFormat, name), count, info),
            new($"{info.Id}_perfect", "ic_ach_perfect", PackTitle(info, "Perfect"), Format(AppLanguages.Ach_PackPerfect_DescFormat, name), count, info),
            new($"{info.Id}_summit", "ic_ach_summit", PackTitle(info, "Summit"), Format(AppLanguages.Ach_PackSummit_DescFormat, name), 1, info),
        };
    }

    // What the share card says: the description in the past tense ("Solved a level after midnight").
    public static string SharedLine(Achievement a) {
        if (a.Pack is { } pack) {
            string type = a.Id[(pack.Id.Length + 1)..];
            string? format = AppLanguages.ResourceManager.GetString($"Ach_Pack{char.ToUpperInvariant(type[0])}{type[1..]}_SharedFormat", AppLanguages.Culture);
            return format == null ? a.Description : type == "half" ? Format(format, a.Target, pack.Name) : Format(format, pack.Name);
        }
        string key = "Ach_" + string.Concat(a.Id.Split('_').Select(p => char.ToUpperInvariant(p[0]) + p[1..])) + "_Shared";
        string? line = AppLanguages.ResourceManager.GetString(key, AppLanguages.Culture);
        return line == null ? a.Description : a.Id == "solved_all" ? Format(line, a.Target) : line;
    }

    // A pack without its own titles in the resx files shows its name.
    private static string PackTitle(PackInfo info, string type) =>
        AppLanguages.ResourceManager.GetString($"Ach_{info.Name}_{type}_Title", AppLanguages.Culture) ?? info.Name;

    private static string Format(string format, params object[] args) => string.Format(CultureInfo.CurrentCulture, format, args);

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
