namespace Hakobu.Services;

using Foundation;
using UIKit;

// iOS: the snapshot goes into the App Group's shared UserDefaults (key "snapshot"), where the WidgetKit extension
// (github/HakobuWidget, built on the Mac) reads it, and the board pictures into the App Group container
// (pictures/<name>.png), because the extension can't read the app's bundle or draw a board itself.
// .NET for iOS has no WidgetKit bindings, so the app can't call WidgetCenter.reloadAllTimelines(): the extension's
// timeline has an entry per day of the snapshot and asks for a new one every 30 minutes, so a solve can take up to
// 30 minutes to show (github/HakobuWidget/README.md).
// Without the App Group entitlement (no extension in the build yet: Hakobu.csproj adds it only then) the write stays in
// the app's own defaults and there is no container: harmless.
public static partial class WidgetBridge {
    // Must match Platforms/iOS/WidgetEntitlements.plist, App.appGroupId in the extension's Snapshot.swift and its
    // Config/HakobuWidget.entitlements.
    public const string AppGroupId = "group.com.supudo.net.apps.Hakobu";
    private const string SnapshotKey = "snapshot";
    private const string PictureFolder = "pictures";

    // Space between the small widget's board and its bottom edge in the solved state, for the chip (design decision 5).
    private const float ChipRoom = 22;

    private static NSUserDefaults? Shared => new(AppGroupId, NSUserDefaultsType.SuiteName);

    public static partial void Save(WidgetSnapshot snapshot) {
        // Pictures first, so a widget that reloads in between finds the files of the new snapshot.
        SavePictures(snapshot);
        Shared?.SetString(snapshot.ToJson(), SnapshotKey);
    }

    public static partial WidgetSnapshot? Load() => WidgetSnapshot.FromJson(Shared?.StringForKey(SnapshotKey));

    // Draws each day's board for the small and medium frames, light and dark:
    // pictures/<Picture>_<small|medium>_<light|dark>.png. A picture already there is kept (its name says what it
    // shows); pictures no day uses any more are deleted.
    private static void SavePictures(WidgetSnapshot snapshot) {
        try {
            if (NSFileManager.DefaultManager.GetContainerUrl(AppGroupId)?.Path is not { Length: > 0 } root) {
                return;
            }
            string folder = Path.Combine(root, PictureFolder);
            Directory.CreateDirectory(folder);
            // UIScreen belongs to the main thread; Save runs off it.
            var (small, medium, scale) = MainThread.InvokeOnMainThreadAsync(Frames).GetAwaiter().GetResult();
            var wanted = new Dictionary<string, Func<byte[]?>>(StringComparer.Ordinal);
            foreach (var day in snapshot.Days.Where(d => d.HasLevel && d.Picture.Length > 0)) {
                string file = PackCatalog.Get(day.Pack).File;
                foreach (bool dark in new[] { false, true }) {
                    string mode = dark ? "dark" : "light";
                    var d = day;
                    wanted[$"{d.Picture}_small_{mode}.png"] = () => BoardPicture.Png(file, d.Number - 1, d.Theme, dark, d.Solved,
                        Px(small.Width, scale), Px(small.Height, scale), scale, d.Solved ? ChipRoom : 0);
                    wanted[$"{d.Picture}_medium_{mode}.png"] = () => BoardPicture.Png(file, d.Number - 1, d.Theme, dark, d.Solved,
                        Px(medium.Width, scale), Px(medium.Height, scale), scale);
                }
            }
            foreach (string path in Directory.GetFiles(folder, "*.png")) {
                if (!wanted.ContainsKey(Path.GetFileName(path))) {
                    File.Delete(path);
                }
            }
            foreach (var (name, draw) in wanted) {
                string path = Path.Combine(folder, name);
                if (!File.Exists(path) && draw() is { } png) {
                    File.WriteAllBytes(path, png);
                }
            }
        } catch (Exception e) {
            System.Diagnostics.Debug.WriteLine($"Widget pictures not saved: {e.Message}");
        }
    }

    private static int Px(double points, float scale) => (int)Math.Round(points * scale);

    // The board frames on this device, in points (design widget_spec.md: padding 12, header 18, gap 8; the small frame
    // is below the header, the medium one square at full height), from the widget sizes Apple gives per screen size.
    private static (Size Small, Size Medium, float Scale) Frames() {
        // The screen of the app's window scene (UIScreen.MainScreen is obsolete on iOS 26)
        var screen = UIApplication.SharedApplication.ConnectedScenes.ToArray().OfType<UIWindowScene>().FirstOrDefault()?.Screen;
        if (screen == null) {
            return (new Size(131, 105), new Size(131, 131), 3);
        }
        double w = Math.Min(screen.Bounds.Width, screen.Bounds.Height);
        double h = Math.Max(screen.Bounds.Width, screen.Bounds.Height);
        // (portrait width, height) → (small side, medium width); the medium widget is as high as the small one.
        (double W, double H, double S, double M)[] sizes = [
            (440, 956, 170, 364), (430, 932, 170, 364), (428, 926, 170, 364), (414, 896, 169, 360), (414, 736, 159, 348),
            (402, 874, 162, 344), (393, 852, 158, 338), (390, 844, 158, 338), (375, 812, 155, 329), (375, 667, 148, 321),
            (360, 780, 155, 329), (320, 568, 141, 292),
        ];
        var match = sizes.OrderBy(s => Math.Abs(s.W - w) + Math.Abs(s.H - h)).First();
        // iPad and anything far from a listed phone: the design's size (155 × 155, 329 × 155)
        if (Math.Abs(match.W - w) + Math.Abs(match.H - h) > 40) {
            match = (w, h, 155, 329);
        }
        double side = match.S;
        var small = new Size(side - 24, side - 12 - 18 - 8 - 12);
        var medium = new Size(side - 24, side - 24);
        return (small, medium, (float)screen.Scale);
    }
}
