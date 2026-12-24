namespace Hakobu.Services;

// The player's progress, kept in Preferences: per level the best result and the fewest pushes the
// solver found, and per pack the game in progress (level, moves made, time). Levels are numbered by
// their position in the pack file, from 0.
//
// Stars (not defined by the design handoff): one for solving a level, two for solving it in the fewest
// pushes. Unlocking (LevelSelect.dc.html): the first three levels are open, and solving a level opens the
// next three. The numbers are Hakobu.Core/GameRules, which How to play quotes.
public static class Progress {
    private const string BestKeyPrefix = "best_";          // "moves,pushes"
    private const string OptimalKeyPrefix = "optimal_";    // fewest pushes, or GaveUp
    private const string SavedLevelKeyPrefix = "saved_level_";
    private const string SavedMovesKeyPrefix = "saved_moves_"; // LURD
    private const string SavedTimeKeyPrefix = "saved_time_";   // seconds

    public const int UnlockAhead = GameRules.UnlockAhead;

    // Stored as the fewest pushes when the solver could not finish a level, so it is not tried again.
    private const int GaveUp = -2;

    // Levels with more boxes than this are not given to the solver in the background: it cannot
    // finish them in its budget (Chuchubi and Aenigma have levels with 9 to 26 boxes).
    public const int SolverMaxBoxes = 10;

    public sealed record Result(int Moves, int Pushes);

    public sealed record SavedGame(int Index, string Moves, TimeSpan Time);

    // Raised when a result or a fewest-pushes count is stored.
    public static event Action? Changed;

    public static Result? Best(string pack, int index) {
        var text = Preferences.Default.Get(Key(BestKeyPrefix, pack, index), "");
        var parts = text.Split(',');
        return parts.Length == 2 && int.TryParse(parts[0], out int m) && int.TryParse(parts[1], out int p) ? new Result(m, p) : null;
    }

    public static bool IsSolved(string pack, int index) => Best(pack, index) != null;

    // Keeps the better result: fewer pushes, then fewer moves.
    public static void RecordSolved(string pack, int index, int moves, int pushes) {
        var best = Best(pack, index);
        if (best == null || pushes < best.Pushes || (pushes == best.Pushes && moves < best.Moves)) {
            Preferences.Default.Set(Key(BestKeyPrefix, pack, index), $"{moves},{pushes}");
        }
        Changed?.Invoke();
    }

    public static int? FewestPushes(string pack, int index) {
        int value = Preferences.Default.Get(Key(OptimalKeyPrefix, pack, index), -1);
        return value >= 0 ? value : null;
    }

    public static void SetFewestPushes(string pack, int index, int pushes) {
        Preferences.Default.Set(Key(OptimalKeyPrefix, pack, index), pushes);
        Changed?.Invoke();
    }

    public static int Stars(string pack, int index) {
        var best = Best(pack, index);
        if (best == null) {
            return 0;
        }
        return FewestPushes(pack, index) is int fewest && best.Pushes <= fewest ? GameRules.StarsForFewestPushes : GameRules.StarsForSolve;
    }

    public static bool IsUnlocked(string pack, int index) {
        if (index < GameRules.OpenAtStart) {
            return true;
        }
        for (int i = index - UnlockAhead; i < index; i++) {
            if (IsSolved(pack, i)) {
                return true;
            }
        }
        return false;
    }

    public static int SolvedCount(LevelPack pack) => Enumerable.Range(0, pack.Levels.Count).Count(i => IsSolved(pack.Id, i));

    public static int StarCount(LevelPack pack) => Enumerable.Range(0, pack.Levels.Count).Sum(i => Stars(pack.Id, i));

    public static int OptimalCount(LevelPack pack) => Enumerable.Range(0, pack.Levels.Count).Count(i => Stars(pack.Id, i) == GameRules.StarsForFewestPushes);

    // The level to offer next: the game in progress, else the first unlocked unsolved level, else the last one played.
    public static int NextLevel(LevelPack pack) {
        if (Saved(pack.Id) is { } saved && saved.Index < pack.Levels.Count) {
            return saved.Index;
        }
        for (int i = 0; i < pack.Levels.Count; i++) {
            if (!IsSolved(pack.Id, i) && IsUnlocked(pack.Id, i)) {
                return i;
            }
        }
        return Math.Clamp(AppSettings.LastLevelIndex(pack.Id), 0, pack.Levels.Count - 1);
    }

    // ---------------------------------------------------------------------
    // The game in progress (one per pack)
    // ---------------------------------------------------------------------

    public static SavedGame? Saved(string pack) {
        int index = Preferences.Default.Get(SavedLevelKeyPrefix + pack, -1);
        if (index < 0) {
            return null;
        }
        var moves = Preferences.Default.Get(SavedMovesKeyPrefix + pack, "");
        var seconds = Preferences.Default.Get(SavedTimeKeyPrefix + pack, 0.0);
        return new SavedGame(index, moves, TimeSpan.FromSeconds(seconds));
    }

    public static void Save(string pack, int index, string moves, TimeSpan time) {
        Preferences.Default.Set(SavedLevelKeyPrefix + pack, index);
        Preferences.Default.Set(SavedMovesKeyPrefix + pack, moves);
        Preferences.Default.Set(SavedTimeKeyPrefix + pack, time.TotalSeconds);
    }

    public static void ClearSaved(string pack) {
        Preferences.Default.Remove(SavedLevelKeyPrefix + pack);
        Preferences.Default.Remove(SavedMovesKeyPrefix + pack);
        Preferences.Default.Remove(SavedTimeKeyPrefix + pack);
    }

    // Fills in the fewest pushes of every level that lacks it, off the UI thread (a few hundred
    // milliseconds for most levels; several seconds for the hardest). Levels the solver can't finish within its budget stay unknown, and
    // are marked so they are not tried again.
    public static Task FillFewestPushesAsync(LevelPack pack, CancellationToken cancel = default) => Task.Run(() => {
        for (int i = 0; i < pack.Levels.Count && !cancel.IsCancellationRequested; i++) {
            if (Preferences.Default.Get(Key(OptimalKeyPrefix, pack.Id, i), -1) != -1) {
                continue;
            }
            var level = pack.Levels[i];
            var pushes = level.BoxCount <= SolverMaxBoxes ? Solver.SolvePushes(new GameState(level), 200_000, cancel) : null;
            if (cancel.IsCancellationRequested) {
                break;
            }
            int index = i;
            int value = pushes?.Count ?? GaveUp;
            MainThread.BeginInvokeOnMainThread(() => SetFewestPushes(pack.Id, index, value));
        }
    }, cancel);

    // ---------------------------------------------------------------------
    // Reverse mode (Hakobu.Core/ReverseMode): results and the game in progress, kept apart from the normal ones under
    // their own key prefix, in the default Preferences file (so in the backup). They never change the normal stars,
    // the solved count, unlocks, the daily puzzle or achievements.
    // ---------------------------------------------------------------------

    private const string ReverseBestKeyPrefix = "rev_best_";        // "moves,pulls"
    private const string ReverseSavedLevelKeyPrefix = "rev_saved_level_";
    private const string ReverseSavedMovesKeyPrefix = "rev_saved_moves_";
    private const string ReverseSavedTimeKeyPrefix = "rev_saved_time_";

    // Reverse mode opens for a level solved in the normal game that has a reverse (a stored solution).
    public static bool CanReverse(LevelPack pack, int index) =>
        IsSolved(pack.Id, index) && !string.IsNullOrEmpty(pack.Levels[index].Solution);

    // The best reverse result (Pushes are the pulls), or null.
    public static Result? ReverseBest(string pack, int index) {
        var text = Preferences.Default.Get(Key(ReverseBestKeyPrefix, pack, index), "");
        var parts = text.Split(',');
        return parts.Length == 2 && int.TryParse(parts[0], out int m) && int.TryParse(parts[1], out int p) ? new Result(m, p) : null;
    }

    // Keeps the better reverse result: fewer pulls, then fewer moves.
    public static void RecordReverseSolved(string pack, int index, int moves, int pulls) {
        var best = ReverseBest(pack, index);
        if (best == null || pulls < best.Pushes || (pulls == best.Pushes && moves < best.Moves)) {
            Preferences.Default.Set(Key(ReverseBestKeyPrefix, pack, index), $"{moves},{pulls}");
        }
        Changed?.Invoke();
    }

    // The fewest pulls equal the level's fewest pushes: the solver's, else the stored solution's.
    public static int? FewestPulls(LevelPack pack, int index) {
        var solution = pack.Levels[index].Solution;
        return FewestPushes(pack.Id, index) ?? (string.IsNullOrEmpty(solution) ? null : solution.Count(char.IsUpper));
    }

    public static int ReverseStars(LevelPack pack, int index) {
        var best = ReverseBest(pack.Id, index);
        if (best == null) {
            return 0;
        }
        return FewestPulls(pack, index) is int fewest && best.Pushes <= fewest ? GameRules.StarsForFewestPushes : GameRules.StarsForSolve;
    }

    public static int ReverseSolvedCount(LevelPack pack) => Enumerable.Range(0, pack.Levels.Count).Count(i => ReverseBest(pack.Id, i) != null);

    // The reverse game in progress (one per pack, apart from the normal one, so Continue stays the normal game).
    public static SavedGame? ReverseSaved(string pack) {
        int index = Preferences.Default.Get(ReverseSavedLevelKeyPrefix + pack, -1);
        if (index < 0) {
            return null;
        }
        var moves = Preferences.Default.Get(ReverseSavedMovesKeyPrefix + pack, "");
        var seconds = Preferences.Default.Get(ReverseSavedTimeKeyPrefix + pack, 0.0);
        return new SavedGame(index, moves, TimeSpan.FromSeconds(seconds));
    }

    public static void SaveReverse(string pack, int index, string moves, TimeSpan time) {
        Preferences.Default.Set(ReverseSavedLevelKeyPrefix + pack, index);
        Preferences.Default.Set(ReverseSavedMovesKeyPrefix + pack, moves);
        Preferences.Default.Set(ReverseSavedTimeKeyPrefix + pack, time.TotalSeconds);
    }

    public static void ClearReverseSaved(string pack) {
        Preferences.Default.Remove(ReverseSavedLevelKeyPrefix + pack);
        Preferences.Default.Remove(ReverseSavedMovesKeyPrefix + pack);
        Preferences.Default.Remove(ReverseSavedTimeKeyPrefix + pack);
    }

    private static string Key(string prefix, string pack, int index) => $"{prefix}{pack}_{index}";
}
