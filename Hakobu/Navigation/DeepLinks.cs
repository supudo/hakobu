namespace Hakobu.Navigation;

using System.Diagnostics;
using Hakobu.Screens;

// The one entry point for links into the app (hakobu:// URLs) and app icon shortcuts (Navigation/AppShortcuts, whose ids
// are actions). Platform code only passes the URL or the action in: Android MainActivity (OnCreate, OnNewIntent), iOS
// SceneDelegate. The links and the parsing are in Hakobu.Core/AppLink.
//
// What each link opens, with the back stack the player would have reached by normal navigation:
//   home: Home.
//   continue: the saved game of the pack played last, as Continue on Home does (Home → Play); Home if there is none.
//   packs, store, achievements, stats: Home → that screen.
//   pack/<id>: Home → Packs → its level select. A pack that is not owned opens its purchase card in the Store (Home → Store).
//   level/<pack>/<n>: Home → Packs → Level select → Play, when the level is unlocked and the pack owned. A locked level
//     opens the level select with a card that says why; a pack that is not owned opens the Store as above.
//   daily: today's daily puzzle (Services/DailyPuzzle) as level/<pack>/<n>, also when it is already solved (a replay
//     can earn the second star). With no unsolved open level left: Home → Packs.
//   surprise: a random open, unsolved level (Services/Surprise), picked when the link runs, as level/<pack>/<n>. Never
//     today's daily puzzle nor the level played last while others are left. With none left: Home → Packs.
// Unknown links, unknown packs, missing packs and bad numbers open Home and are logged: never a crash or an error.
//
// Rules: on a cold start an action waits until Home has appeared and loaded (Home calls RunPendingAsync). It never
// interrupts a game: while Play is in the stack with moves made, the action waits and runs once Play is left (AppShell's
// OnNavigated). Only the latest action is kept. A dialog open on a page under the new screen is closed first; one that
// can't close (a purchase in progress) makes the action wait too.
public static class DeepLinks {
    private static AppLink? _pending;
    private static bool _ready;
    private static bool _running;

    // A URL from the platform: hakobu://… (or later the website's https://hakobu.supudo.net/app/… links).
    public static void OpenUrl(string? url) {
        if (string.IsNullOrWhiteSpace(url)) {
            return;
        }
        var link = AppLink.ParseUrl(url);
        if (link == null) {
            Debug.WriteLine($"Link not understood, opening Home: {url}");
        }
        Open(link ?? AppLink.Home);
    }

    // An action: an app shortcut's id ("continue", "level/hajime/4").
    public static void Open(string? action) {
        if (string.IsNullOrWhiteSpace(action)) {
            return;
        }
        var link = AppLink.ParseAction(action);
        if (link == null) {
            Debug.WriteLine($"Action not understood, opening Home: {action}");
        }
        Open(link ?? AppLink.Home);
    }

    public static void Open(AppLink link) {
        _pending = link;
        MainThread.BeginInvokeOnMainThread(async () => await RunPendingAsync());
    }

    // Home calls this once it has loaded (and on every later appearance); AppShell after every navigation.
    public static void MarkReady() => _ready = true;

    public static async Task RunPendingAsync() {
        if (!_ready || _running || _pending is not { } link || Shell.Current?.Navigation is not { } navigation) {
            return;
        }
        var stack = navigation.NavigationStack;
        if (stack.OfType<Play>().Any(p => p.HasMovesMade)) {
            return;   // runs when the player leaves Play
        }
        _running = true;
        try {
            if (!await CloseSheetsAsync(stack)) {
                return;   // a purchase in progress: runs after the next navigation
            }
            _pending = null;
            await OpenAsync(link, navigation);
        } catch (Exception e) {
            Debug.WriteLine($"Link {link.Url} not opened: {e}");
        } finally {
            _running = false;
        }
    }

    private static async Task OpenAsync(AppLink link, INavigation navigation) {
        if (link.Target == LinkTarget.Home) {
            await HomeAsync(navigation);
            return;
        }
        // Back to Home first, so the cached pages are free to be pushed again (PageCache).
        if (navigation.NavigationStack.Count > 1) {
            await navigation.PopToRootAsync(animated: false);
        }
        switch (link.Target) {
            case LinkTarget.Continue:
                await ContinueAsync(navigation);
                return;
            case LinkTarget.Packs:
                await ShowAsync(navigation, PageCache.PacksPage(navigation));
                return;
            case LinkTarget.Store:
                await ShowAsync(navigation, PageCache.StorePage(navigation));
                return;
            case LinkTarget.Achievements:
                await ShowAsync(navigation, PageCache.AchievementsPage(navigation));
                return;
            case LinkTarget.Stats:
                await ShowAsync(navigation, PageCache.StatsPage(navigation));
                return;
            case LinkTarget.Pack:
            case LinkTarget.Level:
                await OpenPackAsync(link, navigation);
                return;
            case LinkTarget.Daily:
                await DailyAsync(navigation);
                return;
            case LinkTarget.Surprise:
                await SurpriseAsync(navigation);
                return;
            default:
                await HomeAsync(navigation);
                return;
        }
    }

    // The saved game of the pack played last, if it is owned and has moves; else Home.
    private static async Task ContinueAsync(INavigation navigation) {
        var info = PackCatalog.Get(AppSettings.LastPack);
        var pack = await LevelLibrary.GetAsync(info);
        if (Purchases.Owns(info) && pack.Levels.Count > 0
            && Progress.Saved(pack.Id) is { } saved && saved.Moves.Length > 0 && saved.Index < pack.Levels.Count) {
            await ShowAsync(navigation, PageCache.PlayFor(pack, saved.Index, navigation));
            return;
        }
        await HomeAsync(navigation);
    }

    // Today's daily puzzle in Play; Packs when there is none.
    private static async Task DailyAsync(INavigation navigation) {
        var daily = await DailyPuzzle.GetAsync();
        if (daily.Pick is { } level) {
            await OpenPackAsync(AppLink.ForLevel(level.Pack, level.Index + 1), navigation);
            return;
        }
        await ShowAsync(navigation, PageCache.PacksPage(navigation));
    }

    // A random open, unsolved level in Play; Packs when there is none.
    private static async Task SurpriseAsync(INavigation navigation) {
        if (await Surprise.PickAsync() is { } level) {
            await OpenPackAsync(AppLink.ForLevel(level.Pack, level.Index + 1), navigation);
            return;
        }
        await ShowAsync(navigation, PageCache.PacksPage(navigation));
    }

    private static async Task OpenPackAsync(AppLink link, INavigation navigation) {
        var info = PackCatalog.All.FirstOrDefault(p => p.Id == link.Pack);
        var pack = info == null ? null : await LevelLibrary.GetAsync(info);
        if (info == null || pack == null || pack.Levels.Count == 0) {
            Debug.WriteLine($"Link to an unknown pack, opening Home: {link.Url}");
            await HomeAsync(navigation);
            return;
        }
        if (!Purchases.Owns(info)) {
            var store = PageCache.StorePage(navigation);
            store.Offer(pack.Id);
            await ShowAsync(navigation, store);
            return;
        }
        var levels = PageCache.LevelsFor(pack, navigation);
        var packs = PageCache.PacksPage(navigation);
        if (link.Target == LinkTarget.Pack) {
            await ShowAsync(navigation, levels, packs);
            return;
        }
        int index = link.Number - 1;
        if (index >= pack.Levels.Count) {
            Debug.WriteLine($"Link to a level the pack does not have, opening Home: {link.Url}");
            await HomeAsync(navigation);
            return;
        }
        if (!Progress.IsUnlocked(pack.Id, index)) {
            levels.ExplainLocked(index);
            await ShowAsync(navigation, levels, packs);
            return;
        }
        await ShowAsync(navigation, PageCache.PlayFor(pack, index, navigation), packs, levels);
    }

    private static async Task HomeAsync(INavigation navigation) {
        if (navigation.NavigationStack.Count > 1) {
            await navigation.PopToRootAsync();
        }
    }

    // The target over Home, with the pages under it (in order) put in between: only the target animates in.
    private static async Task ShowAsync(INavigation navigation, Page target, params Page[] under) {
        await navigation.PushAsync(target);
        foreach (var page in under) {
            navigation.InsertPageBefore(page, target);
        }
    }

    // Closes the dialog on every page in the stack. False while one can't close (a purchase in progress).
    private static async Task<bool> CloseSheetsAsync(IReadOnlyList<Page> stack) {
        // Shell's stack starts with null for its root page (Home).
        var root = (Shell.Current?.CurrentItem?.CurrentItem?.CurrentItem as IShellContentController)?.Page;
        foreach (var page in stack.Prepend(root).OfType<Page>().Distinct()) {
            foreach (var sheet in page.GetVisualTreeDescendants().OfType<Sheet>()) {
                if (sheet.Locked) {
                    return false;
                }
                if (sheet.IsVisible) {
                    await sheet.CloseAsync();
                }
            }
        }
        return true;
    }
}
