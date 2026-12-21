namespace Hakobu.Services;

using Android.Gms.Games;
using AndroidTask = Android.Gms.Tasks.Task;

// Google Play Games Services v2. PlayGamesSdk.Initialize runs in MainApplication when the project id is set
// (Resources/values/games-ids.xml, "game_services_project_id"); with it empty the service stays off.
// v2 signs the player in automatically at start; the manual sign-in is for a player who skipped it.
public static partial class GameServices {
    private const int ShowRequestCode = 9101;

    // The project id from Play Console, or "" while it is not set up.
    public static string ProjectId(Android.Content.Context context) {
        int res = context.Resources!.GetIdentifier("game_services_project_id", "string", context.PackageName);
        return res != 0 ? context.GetString(res) : "";
    }

    private static partial bool PlatformAvailable() =>
        ProjectId(Android.App.Application.Context).Length > 0 && Platform.CurrentActivity != null;

    private static partial async Task<bool> PlatformSignInAsync(bool interactive) {
        var activity = Platform.CurrentActivity;
        if (activity == null) {
            return false;
        }
        try {
            var client = PlayGames.GetGamesSignInClient(activity);
            var result = await AwaitAsync(interactive ? client.SignIn() : client.IsAuthenticated()) as AuthenticationResult;
            return result?.IsAuthenticated == true;
        } catch (Exception e) {
            System.Diagnostics.Debug.WriteLine($"Play Games sign-in failed: {e.Message}");
            return false;
        }
    }

    private static partial async Task<bool> PlatformReportAsync(string id, int value, int target, bool earned) {
        var activity = Platform.CurrentActivity;
        string? googleId = GoogleId("achievement_" + id);
        if (activity == null || googleId == null) {
            return false;
        }
        var client = PlayGames.GetAchievementsClient(activity);
        // Incremental achievements (target > 1) are set up in Play Console with Target steps; the rest unlock.
        // SetSteps and Unlock queue the report in Play services, which also sends it later when offline.
        try {
            if (target > 1) {
                await AwaitAsync(client.SetStepsImmediate(googleId, value));
            } else {
                await AwaitAsync(client.UnlockImmediate(googleId));
            }
            return true;
        } catch (Exception e) {
            System.Diagnostics.Debug.WriteLine($"Play Games achievement {id} not reported: {e.Message}");
            return false;
        }
    }

    private static partial async Task<bool> PlatformSubmitAsync(string board, long score) {
        var activity = Platform.CurrentActivity;
        string? googleId = GoogleId("leaderboard_" + board);
        if (activity == null || googleId == null) {
            return false;
        }
        try {
            await AwaitAsync(PlayGames.GetLeaderboardsClient(activity).SubmitScoreImmediate(googleId, score));
            return true;
        } catch (Exception e) {
            System.Diagnostics.Debug.WriteLine($"Play Games score {board} not submitted: {e.Message}");
            return false;
        }
    }

    private static partial async Task PlatformShowAsync(bool leaderboards) {
        var activity = Platform.CurrentActivity;
        if (activity == null) {
            return;
        }
        try {
            var task = leaderboards
                ? PlayGames.GetLeaderboardsClient(activity).GetAllLeaderboardsIntent()
                : PlayGames.GetAchievementsClient(activity).GetAchievementsIntent();
            if (await AwaitAsync(task) is Android.Content.Intent intent) {
                activity.StartActivityForResult(intent, ShowRequestCode);
            }
        } catch (Exception e) {
            System.Diagnostics.Debug.WriteLine($"Play Games screen not shown: {e.Message}");
        }
    }

    // A Play services id from games-ids.xml (as exported from Play Console), or null when it is not there.
    private static string? GoogleId(string name) {
        var context = Android.App.Application.Context;
        int res = context.Resources!.GetIdentifier(name, "string", context.PackageName);
        if (res == 0) {
            return null;
        }
        string value = context.GetString(res);
        return value.Length > 0 ? value : null;
    }

    // Awaits a Play services task; its result, or an exception when it failed.
    private static Task<Java.Lang.Object?> AwaitAsync(AndroidTask task) {
        var done = new TaskCompletionSource<Java.Lang.Object?>();
        task.AddOnCompleteListener(new CompleteListener(t => {
            if (t.IsSuccessful) {
                done.TrySetResult(t.Result);
            } else {
                done.TrySetException(t.Exception ?? new Exception("Play services task failed"));
            }
        }));
        return done.Task;
    }

    private sealed class CompleteListener(Action<AndroidTask> done) : Java.Lang.Object, Android.Gms.Tasks.IOnCompleteListener {
        public void OnComplete(AndroidTask task) => done(task);
    }
}
