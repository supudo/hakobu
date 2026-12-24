namespace Hakobu.Rendering;

// Loads the SVGs the screens draw once, before they draw: at start the mascot, the icons and the
// default (Matcha) tiles; the other pack themes' tiles when a screen first needs them.
public static class Art {
    private const string DefaultTheme = "matcha";

    private static readonly string[] Icons = [
        "ic_menu", "ic_undo", "ic_redo", "ic_restart", "ic_hint", "ic_x", "ic_warn", "ic_check", "ic_chev", "ic_star",
        "ic_play", "ic_grid", "ic_gear", "ic_heart", "ic_back", "ic_swipe", "ic_tap", "ic_box", "ic_dpad", "ic_hand",
        "ic_eye", "ic_moon", "ic_home", "ic_lock", "ic_bag", "ic_leaf", "ic_refresh", "ic_cloud_off", "ic_globe", "ic_medal", "ic_cup", "ic_sun", "ic_shield", "ic_streak", "ic_trophy", "ic_share", "ic_user",
        "ic_info", "ic_mail", "ic_clock", "ic_cal", "ic_plus", "ic_shuffle", "ic_sound", "ic_haptic", "ic_stats",
        "ic_reverse", "ic_grab",
        // Achievement badges (design/achievements/icons)
        "ic_ach_flag", "ic_ach_two_crates", "ic_ach_three_crates", "ic_ach_five_hundred", "ic_ach_all_levels", "ic_ach_nohint",
        "ic_ach_fewest", "ic_ach_night", "ic_ach_streak", "ic_ach_push", "ic_ach_undo", "ic_ach_complete", "ic_ach_pack_start",
        "ic_ach_half", "ic_ach_perfect", "ic_ach_summit",
    ];

    private static readonly Dictionary<string, Task> _themes = [];
    private static Task? _loading;

    public static Task LoadAsync() => _loading ??= SvgCache.PreloadAsync(
        BoardView.ArtPaths().Concat(BoardView.TilePaths(DefaultTheme)).Concat(Icons.Select(n => $"Art/icons/{n}.svg")));

    // The base art and the tiles of a theme.
    public static Task LoadAsync(string theme) => LoadAsync(new[] { theme });

    // The base art and the tiles of these themes.
    public static async Task LoadAsync(IEnumerable<string> themes) {
        await LoadAsync();
        await Task.WhenAll(themes.Distinct().Select(ThemeAsync));
    }

    private static Task ThemeAsync(string theme) {
        if (theme == DefaultTheme) {
            return Task.CompletedTask;
        }
        if (!_themes.TryGetValue(theme, out var task)) {
            task = SvgCache.PreloadAsync(BoardView.TilePaths(theme));
            _themes[theme] = task;
        }
        return task;
    }

    // Reverse mode's tiles of a theme (targets, start square, grab), loaded when a reverse game opens.
    private static readonly Dictionary<string, Task> _reverse = [];

    public static async Task LoadReverseAsync(string theme) {
        await LoadAsync(theme);
        if (!_reverse.TryGetValue(theme, out var task)) {
            task = SvgCache.PreloadAsync(BoardView.ReverseTilePaths(theme));
            _reverse[theme] = task;
        }
        await task;
    }

    // Redraws the icons under a view, once the art is in (icons drawn before that stay blank).
    public static void Redraw(Element root) {
        foreach (var icon in root.GetVisualTreeDescendants().OfType<SvgIcon>()) {
            icon.InvalidateSurface();
        }
    }
}
