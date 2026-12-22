namespace Hakobu.Services;

using StoreKit;
using UIKit;

// iOS: SKStoreReviewController shows the system rating card in the active window scene, at most three times a year per
// app and never in TestFlight builds. Same code as AlphaDraw, Atelas and Mojiri.
public static partial class StoreReview {
    private static partial Task RequestPlatformAsync() {
        var scene = UIApplication.SharedApplication.ConnectedScenes
            .OfType<UIWindowScene>()
            .FirstOrDefault(s => s.ActivationState == UISceneActivationState.ForegroundActive);
        if (scene is not null) {
#pragma warning disable CA1422 // Superseded by the Swift-only AppStore.requestReview on iOS 18; still works.
            SKStoreReviewController.RequestReview(scene);
#pragma warning restore CA1422
        }
        return Task.CompletedTask;
    }
}
