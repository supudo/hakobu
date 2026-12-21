namespace Hakobu.Services;

using Foundation;
using GameKit;
using UIKit;

// Apple Game Center (GameKit). Authentication starts at launch: a player already signed in on the device
// is signed in quietly (Game Center shows its own small banner). Otherwise GameKit hands over its sign-in
// screen, which the app keeps and shows only when the player taps "Sign in" (Apple's guidance: don't
// interrupt play). Achievement banners are off: the app shows its own unlock pop-up.
public static partial class GameServices {
    private static UIViewController? _signIn;
    private static TaskCompletionSource<bool>? _auth;

    private static partial bool PlatformAvailable() => true;

    private static partial Task<bool> PlatformSignInAsync(bool interactive) {
        var player = GKLocalPlayer.Local;
        if (player.Authenticated) {
            return Task.FromResult(true);
        }
        if (interactive && _signIn != null) {
            var tcs = _auth = new TaskCompletionSource<bool>();
            Present(_signIn);
            _signIn = null;
            return tcs.Task;
        }
        var start = _auth = new TaskCompletionSource<bool>();
        // Called again whenever the sign-in state changes (also after the sign-in screen closes).
        player.AuthenticateHandler = (controller, error) => {
            if (controller != null) {
                _signIn = controller;
                _auth?.TrySetResult(false);
                return;
            }
            bool ok = GKLocalPlayer.Local.Authenticated;
            if (_auth != null && !_auth.Task.IsCompleted) {
                _auth.TrySetResult(ok);
            } else if (ok != IsSignedIn) {
                // Signed in or out later (from the sign-in screen or Settings): follow it.
                MainThread.BeginInvokeOnMainThread(() => _ = SetSignedInAsync(ok));
            }
        };
        return start.Task;
    }

    private static partial async Task<bool> PlatformReportAsync(string id, int value, int target, bool earned) {
        try {
            var achievement = new GKAchievement(AppleAchievementId(id)) {
                PercentComplete = earned ? 100 : Math.Min(99.0, 100.0 * value / Math.Max(1, target)),
                ShowsCompletionBanner = false,
            };
            await GKAchievement.ReportAchievementsAsync(new[] { achievement });
            return true;
        } catch (Exception e) {
            System.Diagnostics.Debug.WriteLine($"Game Center achievement {id} not reported: {e.Message}");
            return false;
        }
    }

    private static partial async Task<bool> PlatformSubmitAsync(string board, long score) {
        try {
            await GKLeaderboard.SubmitScoreAsync((nint)score, 0, GKLocalPlayer.Local, new[] { AppleBoardId(board) });
            return true;
        } catch (Exception e) {
            System.Diagnostics.Debug.WriteLine($"Game Center score {board} not submitted: {e.Message}");
            return false;
        }
    }

    private static partial Task PlatformShowAsync(bool leaderboards) {
        // The access point opens the Game Center dashboard on that page (the view controller is obsolete from iOS 26).
        GKAccessPoint.Shared.TriggerAccessPoint(leaderboards ? GKGameCenterViewControllerState.Leaderboards : GKGameCenterViewControllerState.Achievements, () => { });
        return Task.CompletedTask;
    }

    private static void Present(UIViewController controller) =>
        Platform.GetCurrentUIViewController()?.PresentViewController(controller, true, null);
}
