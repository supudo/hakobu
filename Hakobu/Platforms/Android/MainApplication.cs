namespace Hakobu;

using Android.App;
using Android.Runtime;

[Application]
public class MainApplication : MauiApplication {
    public MainApplication(IntPtr handle, JniHandleOwnership ownership)
        : base(handle, ownership) {
    }

    public override void OnCreate() {
        base.OnCreate();
        // Play Games Services v2, only once its project id is set up (Resources/values/games-ids.xml).
        if (global::Hakobu.Services.GameServices.ProjectId(this).Length > 0) {
            Android.Gms.Games.PlayGamesSdk.Initialize(this);
        }
    }

    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();
}
