namespace Hakobu.Services;

// Apple Game Center (iOS) and Google Play Games Services v2 (Android): achievements and leaderboards
// (documentation/achievements.md). The app's own AchievementBook stays the source of truth; this mirrors it.
// After sign-in and after every achievement check, Sync reports what changed since the last report: unlocks,
// steps of the incremental achievements, and the two leaderboard totals. What fails (offline, signed out) is
// sent again at the next sync. Windows has no game service: everything here does nothing.
//
// Ids: Apple ids are ours, chosen when the achievement or leaderboard is made in App Store Connect:
// "hakobu.ach.<achievement id>" and "hakobu.lb.<board>". Google generates its ids in Play Console; they go into
// Platforms/Android/Resources/values/games-ids.xml as "achievement_<achievement id>" and "leaderboard_<board>"
// (see documentation/stores/game-services-setup.md). An achievement without an id on that platform is skipped.
public static partial class GameServices {
    public const string StarsBoard = "stars";     // total stars in every owned pack
    public const string SolvedBoard = "solved";   // total levels solved

    private const string SentKeyPrefix = "gs_sent_";   // the progress last reported for an achievement or board
    private static readonly SemaphoreSlim Lock = new(1, 1);

    // Signed in to the platform's game service.
    public static bool IsSignedIn { get; private set; }

    // Raised when IsSignedIn changes (the Achievements screen shows the sync line or a sign-in button).
    public static event Action? Changed;

    // The platform has a game service and it is set up (Android: the Play Games project id is filled in).
    public static bool IsAvailable => PlatformAvailable();

    // "Game Center" or "Google Play Games".
    public static string ServiceName => DeviceInfo.Platform == DevicePlatform.Android ? "Google Play Games" : "Game Center";

    // At start: signs in silently where the platform allows it, then reports what is pending.
    public static async Task StartAsync() {
        if (!IsAvailable) {
            return;
        }
        await SetSignedInAsync(await PlatformSignInAsync(interactive: false));
    }

    // The player asked to sign in (the Achievements screen's button).
    public static async Task SignInAsync() {
        if (!IsAvailable) {
            return;
        }
        await SetSignedInAsync(await PlatformSignInAsync(interactive: true));
    }

    private static async Task SetSignedInAsync(bool signedIn) {
        if (signedIn != IsSignedIn) {
            IsSignedIn = signedIn;
            Changed?.Invoke();
        }
        if (signedIn) {
            await SyncAsync();
        }
    }

    // Reports unlocks, incremental steps and the leaderboard totals that changed since the last report.
    public static async Task SyncAsync() {
        if (!IsAvailable || !IsSignedIn) {
            return;
        }
        await Lock.WaitAsync();
        try {
            var states = await AchievementBook.GetAsync();
            foreach (var s in states) {
                // Earned: the full target; in progress: the steps (incremental ones only, target > 1).
                int value = s.IsEarned ? s.Achievement.Target : s.Achievement.Target > 1 ? s.Progress : 0;
                string key = SentKeyPrefix + s.Achievement.Id;
                if (value == 0 || value <= Preferences.Default.Get(key, 0)) {
                    continue;
                }
                if (await PlatformReportAsync(s.Achievement.Id, value, s.Achievement.Target, s.IsEarned)) {
                    Preferences.Default.Set(key, value);
                }
            }
            var packs = (await LevelLibrary.GetAllAsync()).Where(p => Purchases.Owns(p.Info)).ToList();
            await SubmitAsync(StarsBoard, packs.Sum(Progress.StarCount));
            await SubmitAsync(SolvedBoard, packs.Sum(Progress.SolvedCount));
        } catch (Exception e) {
            // The game service is an extra: never let it break play.
            System.Diagnostics.Debug.WriteLine($"Game service sync failed: {e}");
        } finally {
            Lock.Release();
        }
    }

    private static async Task SubmitAsync(string board, long score) {
        string key = SentKeyPrefix + "lb_" + board;
        if (score <= 0 || score <= Preferences.Default.Get(key, 0L)) {
            return;
        }
        if (await PlatformSubmitAsync(board, score)) {
            Preferences.Default.Set(key, score);
        }
    }

    // The platform's own achievements and leaderboards screens.
    public static Task ShowAchievementsAsync() => IsSignedIn ? PlatformShowAsync(leaderboards: false) : Task.CompletedTask;

    public static Task ShowLeaderboardsAsync() => IsSignedIn ? PlatformShowAsync(leaderboards: true) : Task.CompletedTask;

    public static string AppleAchievementId(string id) => "hakobu.ach." + id;

    public static string AppleBoardId(string board) => "hakobu.lb." + board;

    private static partial bool PlatformAvailable();

    private static partial Task<bool> PlatformSignInAsync(bool interactive);

    // value: steps reached (incremental) or the target (earned). Returns false when it must be sent again later.
    private static partial Task<bool> PlatformReportAsync(string id, int value, int target, bool earned);

    private static partial Task<bool> PlatformSubmitAsync(string board, long score);

    private static partial Task PlatformShowAsync(bool leaderboards);
}
