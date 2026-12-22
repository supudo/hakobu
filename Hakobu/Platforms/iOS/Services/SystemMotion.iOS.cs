namespace Hakobu.Services;

using Foundation;
using UIKit;

public static partial class SystemMotion {
    private static NSObject? _observer;

    public static partial bool Reduced() {
        // iOS posts a notification when Reduce Motion changes: apply it at once, also while the app is open.
        _observer ??= UIView.Notifications.ObserveReduceMotionStatusDidChange((_, _) =>
            MainThread.BeginInvokeOnMainThread(AppSettings.RefreshSystemMotion));
        return UIAccessibility.IsReduceMotionEnabled;
    }
}
