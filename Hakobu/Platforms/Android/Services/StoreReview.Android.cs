namespace Hakobu.Services;

using Android.Gms.Tasks;
using Xamarin.Google.Android.Play.Core.Review;

// Google Play In-App Review: request a ReviewInfo, then launch the flow over the current activity. Play shows the card
// only for apps installed from Play and within its quota; otherwise the flow completes without showing anything (the API
// never says which). Same code as AlphaDraw, Atelas and Mojiri.
public static partial class StoreReview {
    private static partial async System.Threading.Tasks.Task RequestPlatformAsync() {
        if (Platform.CurrentActivity is not { } activity) {
            return;
        }
        var manager = ReviewManagerFactory.Create(activity);
        var request = await CompleteAsync(manager.RequestReviewFlow());
        if (!request.IsSuccessful || request.Result is not { } result) {
            return;
        }
        var info = Android.Runtime.Extensions.JavaCast<ReviewInfo>(result);
        await CompleteAsync(manager.LaunchReviewFlow(activity, info));
    }

    // Awaits a Play services Task (success or failure; the caller checks IsSuccessful).
    private static System.Threading.Tasks.Task<Android.Gms.Tasks.Task> CompleteAsync(Android.Gms.Tasks.Task task) {
        var listener = new CompleteListener();
        task.AddOnCompleteListener(listener);
        return listener.Completion.Task;
    }

    private sealed class CompleteListener : Java.Lang.Object, IOnCompleteListener {
        public TaskCompletionSource<Android.Gms.Tasks.Task> Completion { get; } = new();

        public void OnComplete(Android.Gms.Tasks.Task task) => Completion.TrySetResult(task);
    }
}
