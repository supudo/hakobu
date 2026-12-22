namespace Hakobu.Navigation;

using System.Diagnostics;

// App icon shortcuts (feature-ideas.md item 14): the Android long-press menu and the iOS Home Screen quick actions, set
// through MAUI AppActions. Launchers show about four, in this order:
//   1. Continue: <pack> <level>, the saved game of the pack played last, while there is one (action "continue").
//   2. Next level, the first unsolved, unlocked level of the pack played last, when there is no saved game; left out
//      when that pack is finished (action "level/<pack>/<n>").
//   3. Daily puzzle: today's level (action "daily", Services/DailyPuzzle), also once it is solved.
//   4. Surprise me: a random open, unsolved level, picked when tapped (action "surprise", Services/Surprise).
//   5. Achievements.
// 1 and 2 never show together, so the menu has four. Packs had slot 4 until Surprise me took it.
// Each id is a Navigation/DeepLinks action (MauiProgram's OnAppAction; on iOS the SceneDelegate), so a tap follows the
// link rules: it waits for Home on a cold start and never interrupts a game.
// Refreshed after a solve and a saved-game change (Progress.Changed, Play when it is left), a purchase
// (Purchases.Changed), an app icon switch (Republish) and when the app goes to the background; requests close together
// are merged, and nothing is sent when the list did not change. Shortcuts are extras: a failure is only logged.
public static class AppShortcuts {
    // Android's long label: the launcher's menu shows about 25 characters.
    private const int LongLabelMax = 25;

    private static CancellationTokenSource? _pending;
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static string? _published;
    private static bool _attached;

    // At start (App), once.
    public static void Attach() {
        if (_attached) {
            return;
        }
        _attached = true;
        Progress.Changed += () => Request();
        Purchases.Changed += () => Request();
        Request(TimeSpan.FromSeconds(3));
    }

    // The launcher entry changed (Services/AppIcons, Android): its shortcuts went with the old one, so the list is sent
    // again even though it did not change.
    public static void Republish() {
        _published = null;
        Request();
    }

    // Publishes after a short pause (1 s unless given); requests in that pause are merged into one.
    public static void Request(TimeSpan? delay = null) {
        if (!_attached) {
            return;
        }
        var cts = new CancellationTokenSource();
        Interlocked.Exchange(ref _pending, cts)?.Cancel();
        _ = Task.Run(async () => {
            try {
                await Task.Delay(delay ?? TimeSpan.FromSeconds(1), cts.Token);
            } catch (TaskCanceledException) {
                return;
            }
            await PublishAsync();
        });
    }

    private static async Task PublishAsync() {
        await Gate.WaitAsync();
        try {
            if (!AppActions.Current.IsSupported) {
                return;
            }
            // Preferences and the level packs are read on the main thread, as everywhere else.
            var actions = await MainThread.InvokeOnMainThreadAsync(BuildAsync);
            string signature = string.Join("|", actions.Select(a => $"{a.Id}:{a.Title}:{a.Subtitle}"));
            if (signature == _published) {
                return;
            }
            // iOS sets UIApplication.ShortcutItems, which belongs to the main thread.
            await MainThread.InvokeOnMainThreadAsync(() => AppActions.Current.SetAsync(actions));
            _published = signature;
            Debug.WriteLine($"App shortcuts set: {signature}");
        } catch (FeatureNotSupportedException) {
            // A launcher without shortcuts
        } catch (Exception e) {
            Debug.WriteLine($"App shortcuts not set: {e}");
        } finally {
            Gate.Release();
        }
    }

    private static async Task<List<AppAction>> BuildAsync() {
        bool ios = DeviceInfo.Platform == DevicePlatform.iOS;
        var actions = new List<AppAction>();
        var info = PackCatalog.Get(AppSettings.LastPack);
        var pack = await LevelLibrary.GetAsync(info);
        if (Purchases.Owns(info) && pack.Levels.Count > 0) {
            if (Progress.Saved(pack.Id) is { } saved && saved.Moves.Length > 0 && saved.Index < pack.Levels.Count) {
                var link = new AppLink(LinkTarget.Continue);
                // Android: "Continue" is the short label and the level is in the long one; iOS shows a subtitle.
                actions.Add(ios
                    ? Action(link, AppLanguages.Shortcut_Continue, LevelLine(pack, saved.Index), null)
                    : Action(link, AppLanguages.Shortcut_Continue,
                        Fit(string.Format(AppLanguages.Shortcut_ContinueFormat, $"{pack.Name} {saved.Index + 1}")), "shortcut_continue"));
            } else if (FirstToPlay(pack) is int next) {
                var link = AppLink.ForLevel(pack.Id, next + 1);
                actions.Add(ios
                    ? Action(link, AppLanguages.Shortcut_NextLevel, LevelLine(pack, next), null)
                    : Action(link, AppLanguages.Shortcut_NextLevel,
                        Fit(string.Format(AppLanguages.Shortcut_NextFormat, $"{pack.Name} {next + 1}")), "shortcut_next"));
            }
        }
        // Slot 3: the daily puzzle; slot 4: Surprise me.
        actions.Add(Action(new AppLink(LinkTarget.Daily), AppLanguages.Shortcut_Daily, null, "shortcut_daily"));
        actions.Add(Action(new AppLink(LinkTarget.Surprise), AppLanguages.Surprise_Title, null, "shortcut_surprise"));
        actions.Add(Action(new AppLink(LinkTarget.Achievements), AppLanguages.Home_Achievements, null, "shortcut_achievements"));
        return actions;
    }

    // The first level that is unlocked and not solved; null when the pack is finished.
    private static int? FirstToPlay(LevelPack pack) {
        for (int i = 0; i < pack.Levels.Count; i++) {
            if (!Progress.IsSolved(pack.Id, i) && Progress.IsUnlocked(pack.Id, i)) {
                return i;
            }
        }
        return null;
    }

    // "Hajime, level 12" (iOS subtitle)
    private static string LevelLine(LevelPack pack, int index) => $"{pack.Name}, {string.Format(AppLanguages.Play_LevelFormat, index + 1).ToLowerInvariant()}";

    // Shortened with "…" to Android's long label.
    private static string Fit(string text) => text.Length <= LongLabelMax ? text : text[..(LongLabelMax - 1)].TrimEnd() + "…";

    // Android icons are drawables (Platforms/Android/Resources/drawable-xxxhdpi, tools/make_app_icons.py); iOS uses the
    // system's default icon.
    private static AppAction Action(AppLink link, string title, string? subtitle, string? androidIcon) =>
        new(link.Action, title, subtitle, DeviceInfo.Platform == DevicePlatform.Android ? androidIcon : null);
}
