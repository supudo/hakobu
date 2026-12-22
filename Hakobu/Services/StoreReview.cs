namespace Hakobu.Services;

using System.Diagnostics;

// The in-app review (feature-ideas.md item 11; the sister apps' StoreReview): Google Play In-App Review and iOS
// SKStoreReviewController. Both stores forbid asking from a button and their quotas may silently show nothing, so
// Settings' "Rate Hakobu" opens the store page instead, and the review card is asked for only after a happy moment
// (Hakobu.Core/ReviewRule): Play marks the moment at a solve, and the request comes once the solve animation, the
// solved toast and any achievement pop-up are done, before the next level starts; with an achievement pop-up still on
// screen, when the player next reaches Home or Level select. Never during play.
// Only the time of the last request is stored. The stores apply their own limits: Play shows the card only for an app
// installed from Play and within its quota; iOS at most three times a year and never in TestFlight. Hakobu sends nothing.
public static partial class StoreReview {
    // The App Store id (Apple ID of the App Store Connect record, documentation/stores/app-store-connect.md). While it is empty,
    // iOS hides the Rate Hakobu row.
    public const string AppStoreId = "6850254114";
    private const string PlayId = "com.supudo.net.apps.Hakobu";
    private const string AskedAtKey = "review_asked_at";   // UTC ticks

    private static bool _pending;

    // Settings shows "Rate Hakobu" where there is a store page to open.
    public static bool RateOffered => DeviceInfo.Platform == DevicePlatform.Android
        || (DeviceInfo.Platform == DevicePlatform.iOS && AppStoreId.Length > 0);

    public static DateTime? LastAsked {
        get {
            long ticks = Preferences.Default.Get(AskedAtKey, 0L);
            return ticks > 0 ? new DateTime(ticks, DateTimeKind.Utc) : null;
        }
    }

    // A level was solved (Play): the moment is kept when the rule says yes.
    public static void Solved(ReviewMoment moment) {
        if (ReviewRule.ShouldAsk(moment)) {
            _pending = true;
            Debug.WriteLine($"Review: a happy moment ({moment.SolvedLevels} solved on {moment.SolveDays} days)");
        }
    }

    // Play after the solved toast, Home and Level select when they appear: asks the store if a moment is waiting.
    public static async Task RequestPendingAsync() {
        if (!_pending) {
            return;
        }
        _pending = false;
        await RequestAsync();
    }

#if DEBUG
    // Debug only (Settings › Debug): asks the store now, whatever the rule says.
    public static Task ForceAsync() => RequestAsync();
#endif

    private static async Task RequestAsync() {
        Preferences.Default.Set(AskedAtKey, DateTime.UtcNow.Ticks);
        Debug.WriteLine("Review: asking the store");
        try {
            await RequestPlatformAsync();
        } catch (Exception e) {
            // A review card is optional: it never gets in the way of the game.
            Debug.WriteLine($"Review: request failed: {e.Message}");
        }
    }

    // Settings › Rate Hakobu: the store page (Play: the Play Store app, else the web page; App Store: the review sheet).
    public static async Task OpenStorePageAsync() {
        AppIcons.ShortTrip();
        try {
            if (DeviceInfo.Platform == DevicePlatform.iOS) {
                await Launcher.Default.OpenAsync($"itms-apps://apps.apple.com/app/id{AppStoreId}?action=write-review");
                return;
            }
            if (!await Launcher.Default.TryOpenAsync($"market://details?id={PlayId}")) {
                await Launcher.Default.OpenAsync($"https://play.google.com/store/apps/details?id={PlayId}");
            }
        } catch (Exception e) {
            Debug.WriteLine($"Store page not opened: {e.Message}");
        }
    }

    // Platforms/*/Services/StoreReview.*.cs
    private static partial Task RequestPlatformAsync();
}
