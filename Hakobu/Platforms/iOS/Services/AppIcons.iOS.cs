namespace Hakobu.Services;

using UIKit;

// iOS: alternate icons AppIcon-Kami, AppIcon-Niwa, AppIcon-Hoshi and AppIcon-Yoru (the default is the AppIcon set, null
// as an alternate name). iOS switches at once and shows its own short alert.
public static partial class AppIcons {
    private static partial bool PlatformOffered => UIApplication.SharedApplication.SupportsAlternateIcons;

    private static partial Task PlatformSelectAsync(string id) => SetAsync(id);

    // At start: a choice restored from a backup, or one that did not take, is put back.
    private static partial Task PlatformApplyAsync(string id) =>
        UIApplication.SharedApplication.AlternateIconName == IconName(id) ? Task.CompletedTask : SetAsync(id);

    private static async Task SetAsync(string id) {
        var app = UIApplication.SharedApplication;
        if (!app.SupportsAlternateIcons) {
            return;
        }
        try {
            await app.SetAlternateIconNameAsync(IconName(id));
        } catch (Exception e) {
            // Busy with another change, or the icon set is missing from the build
            System.Diagnostics.Debug.WriteLine($"App icon change failed: {e.Message}");
        }
    }

    private static string? IconName(string id) => id == Default ? null : $"AppIcon-{Suffix(id)}";
}
