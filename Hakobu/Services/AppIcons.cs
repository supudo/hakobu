namespace Hakobu.Services;

// One app icon the player can pick (design/alternates). Name is the same in every language.
public sealed record AppIconInfo(string Id, string Name) {
    // The Settings picker's tile (Resources/Raw/AppIcons, tools/make_app_icons.py).
    public string Preview => $"AppIcons/appicon_{Id}_preview.png";
}

// The app icon picked in Settings › Appearance › App icon (feature-ideas.md item 15): five icons, one per pack theme.
// The choice is kept in Preferences and is the truth (a backup restored to a new phone brings it back); the platform
// follows it:
// - Android: one launcher activity-alias of MainActivity per icon (AndroidManifest.xml), exactly one enabled. Disabling
//   the alias the app was started from closes its task, so a pick waits until the app goes to the background
//   (App: Window.Stopped → ApplyAsync), which also puts a restored choice back. The new alias is enabled before the old
//   one is disabled. App shortcuts belong to the launcher entry, so they are published again (Navigation/AppShortcuts).
// - iOS: alternate icons (AppIcon-Kami, …; Hakobu.csproj, Platforms/iOS/Resources/Assets.xcassets), applied at once
//   with the system's own short alert; ApplyAsync at start puts a restored choice back.
// - Windows: not offered (no way to change the icon).
// Art: tools/make_app_icons.py from design/alternates.
public static partial class AppIcons {
    public const string Default = "default";
    private const string PreferenceKey = "app_icon";

    // A trip out of the app that comes straight back (the share sheet, the mail app) must not switch the icon: that
    // would close the task under the player. Set by those callers; a background within this time is skipped.
    private static readonly TimeSpan TripWindow = TimeSpan.FromSeconds(30);
    private static DateTime _tripStarted = DateTime.MinValue;

    // In the picker's order.
    public static readonly AppIconInfo[] All = [
        new(Default, "Matcha"),
        new("kami", "Kami"),
        new("niwa", "Niwa"),
        new("hoshi", "Hoshi"),
        new("yoru", "Yoru"),
    ];

    // Whether Settings shows the App icon row.
    public static bool Offered => PlatformOffered;

    // The chosen icon (shown as selected).
    public static AppIconInfo Current {
        get {
            string id = Preferences.Default.Get(PreferenceKey, Default);
            return All.FirstOrDefault(i => i.Id == id) ?? All[0];
        }
    }

    // A tap in the picker: stored now. iOS switches at once; Android when the app goes to the background.
    public static async Task SelectAsync(string id) {
        if (All.All(i => i.Id != id) || id == Current.Id) {
            return;
        }
        Preferences.Default.Set(PreferenceKey, id);
        try {
            await PlatformSelectAsync(id);
        } catch (Exception e) {
            System.Diagnostics.Debug.WriteLine($"App icon not changed: {e}");
        }
    }

    // At start (iOS) and when the app goes to the background (Android): the platform follows the stored choice.
    public static async Task ApplyAsync() {
        if (DateTime.UtcNow - _tripStarted < TripWindow) {
            return;
        }
        try {
            await PlatformApplyAsync(Current.Id);
        } catch (Exception e) {
            System.Diagnostics.Debug.WriteLine($"App icon not applied: {e}");
        }
    }

    // The player is about to leave for a moment (share sheet, mail app): the next background does not switch the icon.
    public static void ShortTrip() => _tripStarted = DateTime.UtcNow;

    // "kami" → "Kami": the Android alias com.supudo.net.apps.Hakobu.appicon.Kami, the iOS icon set AppIcon-Kami.
    private static string Suffix(string id) => char.ToUpperInvariant(id[0]) + id[1..];

    // Platforms/*/Services/AppIcons.*.cs
    private static partial bool PlatformOffered { get; }
    private static partial Task PlatformSelectAsync(string id);
    private static partial Task PlatformApplyAsync(string id);
}
