namespace Hakobu;

using Android.App;
using Android.Content;
using Android.Content.Res;
using Android.OS;
using Android.Runtime;
using MauiPlatform = Microsoft.Maui.ApplicationModel.Platform;

// Declared in full in AndroidManifest.xml (theme, singleTop, configChanges, the hakobu:// link and app shortcut intent
// filters): the launcher entries are activity-aliases of this activity, one per app icon (Services/AppIcons), and an
// alias must come after its target in the manifest. Register only gives the Java class that fixed name.
// Links (Navigation/DeepLinks) arrive in OnCreate on a cold start and in OnNewIntent while the app runs (singleTop).
[Register("com.supudo.net.apps.Hakobu.MainActivity")]
public class MainActivity : MauiAppCompatActivity {
    protected override void OnCreate(Bundle? savedInstanceState) {
        IgnoreShortcutFromRecents(Intent);
        IgnoreBrokenShortcut(Intent);
        base.OnCreate(savedInstanceState);
        SystemBars.ApplyToWindow(Window, Resources?.Configuration);
        OpenLink(Intent);
        OpenShortcut(Intent);
    }

    protected override void OnNewIntent(Intent? intent) {
        IgnoreBrokenShortcut(intent);
        base.OnNewIntent(intent);
        OpenLink(intent);
    }

    public override void OnConfigurationChanged(Configuration newConfig) {
        base.OnConfigurationChanged(newConfig);
        SystemBars.ApplyToWindow(Window, newConfig);
    }

    // A hakobu:// link, once: reopening the app from Recents brings the same intent back, so the link is taken off it.
    private static void OpenLink(Intent? intent) {
        if (intent?.Action != Intent.ActionView || intent.Data is null || intent.Flags.HasFlag(ActivityFlags.LaunchedFromHistory)) {
            return;
        }
        string link = intent.DataString ?? "";
        intent.SetData(null);
        DeepLinks.OpenUrl(link);
    }

    // An app shortcut (Navigation/AppShortcuts) that starts the activity. MAUI passes app actions on only from
    // OnNewIntent (its OnResume hook never sees the activity's own intent), so a shortcut tapped with no activity left
    // would only open the app (found in Mojiri). The same OnNewIntent path runs it once and marks it handled.
    private static void OpenShortcut(Intent? intent) {
        if (intent?.Action != MauiPlatform.Intent.ActionAppAction) {
            return;
        }
        try {
            MauiPlatform.OnNewIntent(intent);
        } catch (Exception e) {
            Android.Util.Log.Warn("Hakobu", $"Shortcut intent ignored: {e.Message}");
        }
    }

    // The activity is exported with the app shortcut filter, so any app can send it. MAUI's AppAction throws when the
    // id or title is missing, out of reach of a try/catch; such an intent is marked handled, so the app just opens.
    private static void IgnoreBrokenShortcut(Intent? intent) {
        if (intent?.Action == MauiPlatform.Intent.ActionAppAction
            && (string.IsNullOrEmpty(intent.GetStringExtra("EXTRA_XE_APP_ACTION_ID"))
                || string.IsNullOrEmpty(intent.GetStringExtra("EXTRA_XE_APP_ACTION_TITLE")))) {
            intent.PutExtra("EXTRA_XE_APP_ACTION_HANDLED", true);
        }
    }

    // A shortcut runs once: reopening from Recents brings its intent back without MAUI's handled mark.
    private static void IgnoreShortcutFromRecents(Intent? intent) {
        if (intent?.Action == MauiPlatform.Intent.ActionAppAction && intent.Flags.HasFlag(ActivityFlags.LaunchedFromHistory)) {
            intent.PutExtra("EXTRA_XE_APP_ACTION_HANDLED", true);
        }
    }
}
