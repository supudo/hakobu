namespace Hakobu.Services;

using Hakobu.Theming;

// Small persisted settings (Preferences). Each control has its own switch and at least one of
// swipe, tap to walk, tap to push and arrows stays on: turning off the last one is refused.
// A settings screen comes later; for now the Play screen's menu toggles these.
public static class AppSettings {
    private const string SwipeKey = "swipe";
    private const string TapToWalkKey = "tap_to_walk";
    private const string TapToPushKey = "tap_to_push";
    private const string ArrowsKey = "arrows";
    private const string LeftHandedKey = "left_handed";
    private const string ReduceMotionKey = "reduce_motion";
    private const string StuckWarningKey = "stuck_warning";
    private const string SoundEffectsKey = "sound_effects";
    private const string HapticsKey = "haptics";
    private const string AppearanceKey = "appearance";
    private const string LastLevelKeyPrefix = "last_level_";
    private const string LastPackKey = "last_pack";
    private const string BoardStyleKey = "board_style";
    private const string HomeTilesHeightKey = "home_tiles_height";
    private const string HomeTilesLayoutKey = "home_tiles_layout";

    // Raised after any setting changes, so the open screen can re-apply them.
    public static event Action? Changed;

    public static bool Swipe {
        get => Preferences.Default.Get(SwipeKey, true);
        set => SetControl(SwipeKey, value);
    }

    public static bool TapToWalk {
        get => Preferences.Default.Get(TapToWalkKey, true);
        set => SetControl(TapToWalkKey, value);
    }

    public static bool TapToPush {
        get => Preferences.Default.Get(TapToPushKey, false);
        set => SetControl(TapToPushKey, value);
    }

    public static bool Arrows {
        get => Preferences.Default.Get(ArrowsKey, false);
        set => SetControl(ArrowsKey, value);
    }

    // Arrow pad on the left and the button row mirrored.
    public static bool LeftHanded {
        get => Preferences.Default.Get(LeftHandedKey, false);
        set => Set(LeftHandedKey, value);
    }

    // The height of Home's tile grid when last laid out (its skeleton takes it, so nothing moves); 0 before.
    public static double HomeTilesHeight {
        get => Preferences.Default.Get(HomeTilesHeightKey, 0d);
        set => Preferences.Default.Set(HomeTilesHeightKey, value);
    }

    // What HomeTilesHeight was measured with (text size and language): another one makes it stale.
    public static string HomeTilesLayout {
        get => Preferences.Default.Get(HomeTilesLayoutKey, "");
        set => Preferences.Default.Set(HomeTilesLayoutKey, value);
    }

    // The player's own Reduce motion switch (Settings). Fades instead of slides. Animations ask
    // MotionReduced, never this: the system setting counts too.
    public static bool ReduceMotion {
        get => Preferences.Default.Get(ReduceMotionKey, false);
        set => Set(ReduceMotionKey, value);
    }

    // Whether the system asks for less motion (Services/SystemMotion), as last read.
    public static bool SystemReducesMotion => _systemReducesMotion ??= SystemMotion.Reduced();

    private static bool? _systemReducesMotion;

    // The one answer to "reduce motion now?": the player's switch or the system setting.
    public static bool MotionReduced => ReduceMotion || SystemReducesMotion;

    // Reads the system setting again (the app came back, or iOS said it changed) and tells the open screens
    // when it changed, so they apply it at once.
    public static void RefreshSystemMotion() {
        bool now = SystemMotion.Reduced();
        if (_systemReducesMotion != now) {
            _systemReducesMotion = now;
            Changed?.Invoke();
        }
    }

    // Warns when a box is pushed into a corner away from a goal.
    public static bool StuckWarning {
        get => Preferences.Default.Get(StuckWarningKey, true);
        set => Set(StuckWarningKey, value);
    }

    // Settings › Sound effects (Services/Sfx). Turning it off stops any sound playing.
    public static bool SoundEffects {
        get => Preferences.Default.Get(SoundEffectsKey, true);
        set {
            Set(SoundEffectsKey, value);
            if (!value) {
                Sfx.StopAll();
            }
        }
    }

    // Settings › Haptics (Services/Haptics): every haptic of the app.
    public static bool Haptics {
        get => Preferences.Default.Get(HapticsKey, true);
        set => Set(HapticsKey, value);
    }

    public static Appearance Appearance {
        get => (Appearance)Preferences.Default.Get(AppearanceKey, (int)Appearance.System);
        set {
            Preferences.Default.Set(AppearanceKey, (int)value);
            Changed?.Invoke();
        }
    }

    // The art theme of the free packs: one of BoardStyles (paid packs keep their own theme).
    public static string BoardStyle {
        get {
            string id = Preferences.Default.Get(BoardStyleKey, PackThemes.Matcha.Id);
            return PackThemes.BoardStyles.Any(t => t.Id == id) ? id : PackThemes.Matcha.Id;
        }
        set {
            Preferences.Default.Set(BoardStyleKey, value);
            Changed?.Invoke();
        }
    }

    // Index (in file order) of the last level played in a pack.
    public static int LastLevelIndex(string packId) => Preferences.Default.Get(LastLevelKeyPrefix + packId, 0);

    public static void SetLastLevelIndex(string packId, int index) => Preferences.Default.Set(LastLevelKeyPrefix + packId, index);

    // The pack played last: Home continues with it.
    public static string LastPack {
        get => Preferences.Default.Get(LastPackKey, PackCatalog.All[0].Id);
        set => Preferences.Default.Set(LastPackKey, value);
    }

    // The level played last (the pack played last and its last level); null before the first game.
    public static LevelRef? LastPlayed =>
        Preferences.Default.ContainsKey(LastPackKey) ? new LevelRef(LastPack, LastLevelIndex(LastPack)) : null;

    private static void Set(string key, bool value) {
        Preferences.Default.Set(key, value);
        Changed?.Invoke();
    }

    private static void SetControl(string key, bool value) {
        if (!value && Preferences.Default.Get(key, false)) {
            int on = (Swipe ? 1 : 0) + (TapToWalk ? 1 : 0) + (TapToPush ? 1 : 0) + (Arrows ? 1 : 0);
            if (on <= 1) {
                return;
            }
        }
        Set(key, value);
    }
}

// Stored as an int: append only.
public enum Appearance {
    System,
    Light,
    Dark,
}
