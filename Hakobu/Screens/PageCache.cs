namespace Hakobu.Screens;

// Built pages are kept after they are left (Levels and Play per pack, Achievements, Packs, Store, Daily, Stats), so a later visit
// shows them at once instead of building them again behind a skeleton. A kept page refreshes only what
// changed while it was away, and a new visit starts the way a new page would (Reopen).
// The pages keep their native views too (manual disconnect policy): rebuilding those is most of the cost.
// A page that is still in the stack (Levels under Play, say) is not reused: a new one is made.
public static class PageCache {
    private static readonly Dictionary<string, Levels> LevelPages = [];
    private static readonly Dictionary<string, Play> PlayPages = [];
    private static Achievements? _achievements;
    private static Packs? _packs;
    private static Store? _store;
    private static Daily? _daily;
    private static Stats? _stats;

    // A page that is kept and opened again: it goes back to its starting state (filter, scroll position).
    public interface IReopenable {
        public void Reopen();
    }

    public static Levels LevelsFor(LevelPack pack, INavigation navigation) {
        if (LevelPages.TryGetValue(pack.Id, out var page) && page.Pack == pack && !navigation.NavigationStack.Contains(page)) {
            return page;
        }
        Release(page);
        page = Keep(new Levels(pack));
        LevelPages[pack.Id] = page;
        return page;
    }

    // reverse: the level in reverse mode (the same kept page plays both).
    public static Play PlayFor(LevelPack pack, int index, INavigation navigation, bool fresh = false, bool reverse = false) {
        if (PlayPages.TryGetValue(pack.Id, out var page) && page.Pack == pack && !navigation.NavigationStack.Contains(page)) {
            page.Open(index, fresh, reverse);
            return page;
        }
        Release(page);
        page = Keep(new Play(pack, index, fresh, reverse));
        PlayPages[pack.Id] = page;
        return page;
    }

    public static Achievements AchievementsPage(INavigation navigation, string? focusId = null) {
        if (_achievements == null || navigation.NavigationStack.Contains(_achievements)) {
            Release(_achievements);
            _achievements = Keep(new Achievements());
        }
        _achievements.FocusOn(focusId);
        return _achievements;
    }

    public static Packs PacksPage(INavigation navigation) => Reuse(ref _packs, navigation, () => new Packs());

    public static Store StorePage(INavigation navigation) => Reuse(ref _store, navigation, () => new Store());

    public static Daily DailyPage(INavigation navigation) => Reuse(ref _daily, navigation, () => new Daily());

    public static Stats StatsPage(INavigation navigation) => Reuse(ref _stats, navigation, () => new Stats());

    private static T Reuse<T>(ref T? page, INavigation navigation, Func<T> make) where T : Page, IReopenable {
        if (page != null && !navigation.NavigationStack.Contains(page)) {
            page.Reopen();
            return page;
        }
        Release(page);
        page = Keep(make());
        return page;
    }

    // A new window (Android recreates the activity, for example when the font size changes): the kept pages belong to
    // the old window's Shell and native views, and pushing one again fails ("Page must not already have a parent").
    // They are all let go; the new window builds its own.
    public static void Clear() {
        foreach (var page in LevelPages.Values) {
            Release(page);
        }
        foreach (var page in PlayPages.Values) {
            Release(page);
        }
        LevelPages.Clear();
        PlayPages.Clear();
        Release(_achievements);
        Release(_packs);
        Release(_store);
        Release(_daily);
        Release(_stats);
        _achievements = null;
        _packs = null;
        _store = null;
        _daily = null;
        _stats = null;
    }

    // A kept page that is replaced goes back to the usual policy: its views are let go when it leaves the
    // stack, or now if it is not in it.
    private static void Release(Page? page) {
        if (page == null) {
            return;
        }
        HandlerProperties.SetDisconnectPolicy(page, HandlerDisconnectPolicy.Automatic);
        if (page.Parent == null) {
            page.Handler?.DisconnectHandler();
        }
    }

    private static T Keep<T>(T page) where T : Page {
        HandlerProperties.SetDisconnectPolicy(page, HandlerDisconnectPolicy.Manual);
        return page;
    }
}
