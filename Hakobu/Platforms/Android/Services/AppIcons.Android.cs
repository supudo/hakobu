namespace Hakobu.Services;

using Android.Content;
using Android.Content.PM;

// Android: each icon is a launcher activity-alias of MainActivity (AndroidManifest.xml). The default one keeps the
// generated activity's old name, so home-screen icons survive; it is enabled in the manifest, the others are not.
// Switched only when the app goes to the background: disabling the alias the task was started from closes the task.
public static partial class AppIcons {
    private const string DefaultAlias = "crc642fad9cbb49f261e9.MainActivity";

    private static partial bool PlatformOffered => true;

    private static partial Task PlatformSelectAsync(string id) => Task.CompletedTask;

    private static partial Task PlatformApplyAsync(string id) {
        var context = Platform.AppContext;
        var manager = context.PackageManager;
        if (manager is null || (IsEnabled(manager, context, id) && All.All(i => i.Id == id || !IsEnabled(manager, context, i.Id)))) {
            return Task.CompletedTask;
        }
        // The new entry first, so the app always has one.
        manager.SetComponentEnabledSetting(Alias(context, id), ComponentEnabledState.Enabled, ComponentEnableOption.DontKillApp);
        foreach (var other in All.Where(i => i.Id != id)) {
            manager.SetComponentEnabledSetting(Alias(context, other.Id), ComponentEnabledState.Disabled, ComponentEnableOption.DontKillApp);
        }
        AppShortcuts.Republish();
        return Task.CompletedTask;
    }

    // Default: what the manifest says (only the default alias is enabled there).
    private static bool IsEnabled(PackageManager manager, Context context, string id) =>
        manager.GetComponentEnabledSetting(Alias(context, id)) switch {
            ComponentEnabledState.Enabled => true,
            ComponentEnabledState.Default => id == Default,
            _ => false,
        };

    private static ComponentName Alias(Context context, string id) =>
        new(context.PackageName!, id == Default ? DefaultAlias : $"com.supudo.net.apps.Hakobu.appicon.{Suffix(id)}");
}
