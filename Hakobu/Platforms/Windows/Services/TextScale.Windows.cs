namespace Hakobu.Services;

public static partial class TextScale {
    // Settings › Accessibility › Text size.
    public static partial double Factor() {
        try {
            return new Windows.UI.ViewManagement.UISettings().TextScaleFactor;
        } catch (Exception ex) {
            System.Diagnostics.Debug.WriteLine($"TextScale: {ex.Message}");
            return 1;
        }
    }
}
