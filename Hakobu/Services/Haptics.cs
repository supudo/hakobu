namespace Hakobu.Services;

// Every haptic of the app goes through here, so Settings › Haptics (AppSettings.Haptics) turns them all off.
// Haptics: a blocked move (Click), a box landing on a goal (a light tap), the achievement pop-up (Success).
public static class Haptics {
    // A short click: a blocked move.
    public static void Click() {
        if (!AppSettings.Haptics) {
            return;
        }
        try {
            HapticFeedback.Default.Perform(HapticFeedbackType.Click);
        } catch {
            // Not supported on this device (Windows).
        }
    }

    // A light tap: a box lands on a goal. Android: a keyboard-tap tick; elsewhere MAUI's click (iOS: a light impact).
    public static void Light() {
        if (!AppSettings.Haptics) {
            return;
        }
        try {
#if ANDROID
            Platform.CurrentActivity?.Window?.DecorView?.PerformHapticFeedback(Android.Views.FeedbackConstants.KeyboardTap);
#else
            HapticFeedback.Default.Perform(HapticFeedbackType.Click);
#endif
        } catch {
            // Haptics are optional.
        }
    }

    // A success: iOS notification success, Android CONFIRM (API 30+; a click before).
    public static void Success() {
        if (!AppSettings.Haptics) {
            return;
        }
        try {
#if IOS || MACCATALYST
            using var generator = new UIKit.UINotificationFeedbackGenerator();
            generator.NotificationOccurred(UIKit.UINotificationFeedbackType.Success);
#else
#if ANDROID
            var view = Platform.CurrentActivity?.Window?.DecorView;
            if (view != null && OperatingSystem.IsAndroidVersionAtLeast(30)) {
                view.PerformHapticFeedback(Android.Views.FeedbackConstants.Confirm);
                return;
            }
#endif
            HapticFeedback.Default.Perform(HapticFeedbackType.Click);
#endif
        } catch {
            // Not supported on this device (Windows).
        }
    }
}
