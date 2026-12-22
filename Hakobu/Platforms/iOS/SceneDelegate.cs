namespace Hakobu;

using Foundation;
using UIKit;

// With scenes, iOS hands links and Home Screen quick actions to the scene delegate, never to the app delegate (Mojiri
// and Atelas found this): on a cold start with the connection options, while running through the methods below.
// hakobu:// links go to Navigation/DeepLinks; quick actions (Navigation/AppShortcuts) carry a DeepLinks action as the
// MAUI AppAction id, under "id" in the item's user info.
[Register("SceneDelegate")]
public class SceneDelegate : MauiUISceneDelegate {
    public override void WillConnect(UIScene scene, UISceneSession session, UISceneConnectionOptions connectionOptions) {
        base.WillConnect(scene, session, connectionOptions);
        if (connectionOptions.ShortcutItem is { } item) {
            Open(item);
        }
        Open(connectionOptions.UrlContexts);
    }

    [Export("windowScene:performActionForShortcutItem:completionHandler:")]
    public void PerformActionForShortcutItem(UIWindowScene windowScene, UIApplicationShortcutItem shortcutItem, Action<bool> completionHandler)
        => completionHandler(Open(shortcutItem));

    // MauiUISceneDelegate does not implement it, so it is exported here.
    [Export("scene:openURLContexts:")]
    public void OpenUrlContexts(UIScene scene, NSSet<UIOpenUrlContext> urlContexts) => Open(urlContexts);

    private static bool Open(UIApplicationShortcutItem item) {
        if (item.UserInfo?[new NSString("id")]?.ToString() is not { Length: > 0 } id) {
            return false;
        }
        DeepLinks.Open(id);
        return true;
    }

    private static void Open(NSSet<UIOpenUrlContext>? contexts) {
        foreach (var context in contexts?.ToArray() ?? []) {
            DeepLinks.OpenUrl(context.Url?.AbsoluteString);
        }
    }
}
