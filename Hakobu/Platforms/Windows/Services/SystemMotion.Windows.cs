namespace Hakobu.Services;

public static partial class SystemMotion {
    // Settings › Accessibility › Visual effects › Animation effects.
    public static partial bool Reduced() {
        try {
            return !new Windows.UI.ViewManagement.UISettings().AnimationsEnabled;
        } catch (Exception ex) {
            System.Diagnostics.Debug.WriteLine($"SystemMotion: {ex.Message}");
            return false;
        }
    }
}
