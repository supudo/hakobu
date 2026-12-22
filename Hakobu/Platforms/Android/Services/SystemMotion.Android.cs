namespace Hakobu.Services;

public static partial class SystemMotion {
    // Android has no single switch: "Remove animations" sets the animator duration scale to 0.
    public static partial bool Reduced() {
        try {
            var resolver = Android.App.Application.Context.ContentResolver;
            return resolver is not null
                && Android.Provider.Settings.Global.GetFloat(resolver, Android.Provider.Settings.Global.AnimatorDurationScale, 1f) == 0f;
        } catch (Exception ex) {
            System.Diagnostics.Debug.WriteLine($"SystemMotion: {ex.Message}");
            return false;
        }
    }
}
