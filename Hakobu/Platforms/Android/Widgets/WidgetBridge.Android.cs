namespace Hakobu.Services;

using Android.Content;
using Hakobu.Widgets;

// Android: the snapshot lives in its own SharedPreferences file ("widget"), which is not in the backup (the backup
// rules take only the default Preferences file; the app writes the snapshot again at start). Saving it redraws every
// placed widget at once, on the caller's thread (WidgetPublisher calls it off the main thread).
public static partial class WidgetBridge {
    private const string PrefsName = "widget";
    private const string SnapshotKey = "snapshot";

    public static partial void Save(WidgetSnapshot snapshot) {
        var context = Android.App.Application.Context;
        context.GetSharedPreferences(PrefsName, FileCreationMode.Private)!
            .Edit()!.PutString(SnapshotKey, snapshot.ToJson())!.Commit();
        DailyWidgets.UpdateAll(context);
    }

    public static partial WidgetSnapshot? Load() {
        var prefs = Android.App.Application.Context.GetSharedPreferences(PrefsName, FileCreationMode.Private);
        return WidgetSnapshot.FromJson(prefs?.GetString(SnapshotKey, null));
    }
}
