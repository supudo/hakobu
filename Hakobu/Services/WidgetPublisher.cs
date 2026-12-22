namespace Hakobu.Services;

using System.Diagnostics;
using System.Globalization;

// Keeps the daily puzzle widget (feature-ideas.md idea 3; design/daily-widgets/widgets) in step with the game: it
// builds the WidgetSnapshot (today's pick from Services/DailyPuzzle and the days ahead) and hands it to the platform
// (WidgetBridge), which stores it and redraws the widgets (Android) or leaves it for the extension (iOS).
// Published at start, after every solve and stored result (Progress.Changed), after a purchase (Purchases.Changed),
// when the board style changes, and when the app goes to the background or comes back (App). Requests close
// together are merged into one (as Navigation/AppShortcuts). Widgets are extras: a failure is logged, never shown.
public static class WidgetPublisher {
    private static CancellationTokenSource? _pending;
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static bool _attached;
    private static string _boardStyle = "";

    // At start (Home, once loaded).
    public static void Attach() {
        if (_attached) {
            return;
        }
        _attached = true;
        _boardStyle = AppSettings.BoardStyle;
        Progress.Changed += () => Request();
        Purchases.Changed += () => Request();
        AppSettings.Changed += () => {
            // Only the board style changes the widget (a free pack's pictures and frame colour).
            if (AppSettings.BoardStyle != _boardStyle) {
                _boardStyle = AppSettings.BoardStyle;
                Request();
            }
        };
        Request(TimeSpan.FromSeconds(2));
    }

    // Publishes after a short pause (1 s unless given); requests in that pause are merged into one.
    public static void Request(TimeSpan? delay = null) {
        if (!_attached) {
            return;
        }
        var cts = new CancellationTokenSource();
        Interlocked.Exchange(ref _pending, cts)?.Cancel();
        _ = Task.Run(async () => {
            try {
                await Task.Delay(delay ?? TimeSpan.FromSeconds(1), cts.Token);
            } catch (TaskCanceledException) {
                return;
            }
            await PublishAsync();
        });
    }

    private static async Task PublishAsync() {
        await Gate.WaitAsync();
        try {
            // Preferences and the level packs are read on the main thread, as everywhere else; the pictures are
            // drawn and the widgets redrawn here, off it.
            var snapshot = await MainThread.InvokeOnMainThreadAsync(BuildAsync);
            WidgetBridge.Save(snapshot);
        } catch (Exception e) {
            Debug.WriteLine($"Widget not published: {e}");
        } finally {
            Gate.Release();
        }
    }

    private static async Task<WidgetSnapshot> BuildAsync() {
        var daily = await DailyPuzzle.GetAsync();
        var packs = (await LevelLibrary.GetAllAsync()).ToDictionary(p => p.Id);
        var snapshot = new WidgetSnapshot {
            Built = DateTime.Now.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture),
            DayOffset = DailyPuzzle.DayOffset,
            EveryPackOwned = daily.OwnsEveryPack,
        };
        var days = daily.Ahead.Prepend(new DailyDay(daily.Today, daily.Pick));
        foreach (var (day, i) in days.Select((d, i) => (d, i))) {
            var entry = new WidgetDay { Date = DailyPuzzle.DayKey(day.Date) };
            if (day.Level is { } level && packs.TryGetValue(level.Pack, out var pack) && level.Index < pack.Levels.Count) {
                bool solved = i == 0 && daily.PickSolved;
                int number = level.Index + 1;
                var theme = pack.Theme;
                entry.Pack = pack.Id;
                entry.PackName = pack.Name;
                entry.Number = number;
                entry.Title = TitleLine(pack, pack.Levels[level.Index], number);
                entry.Theme = theme.Id;
                entry.FrameLight = Hex(theme.Light.Background);
                entry.FrameDark = Hex(theme.Dark.Background);
                entry.Solved = solved;
                entry.Stars = solved ? Progress.Stars(pack.Id, level.Index) : 0;
                entry.Link = solved ? WidgetModel.DailyLink : WidgetModel.PlayLink(pack.Id, number);
                entry.Picture = $"{pack.Id}_{number}_{theme.Id}{(solved ? "_solved" : "")}";
            } else {
                entry.Link = daily.OwnsEveryPack ? WidgetModel.HomeLink : WidgetModel.StoreLink;
            }
            snapshot.Days.Add(entry);
        }
        return snapshot;
    }

    // The level's title, or "" when it only repeats the pack name and the number ("Hajime 12"): the widget already
    // shows both.
    private static string TitleLine(LevelPack pack, Level level, int number) {
        string title = level.Title.Trim();
        return string.Equals(title, $"{pack.Name} {number}", StringComparison.OrdinalIgnoreCase) ? "" : title;
    }

    // "#RRGGBB"
    private static string Hex(Color color) {
        var c = color.ToSKColor();
        return $"#{c.Red:X2}{c.Green:X2}{c.Blue:X2}";
    }
}

// The platform side: keeps the snapshot where the widgets read it and redraws them where the platform allows.
// Platforms/Android/Widgets/WidgetBridge.Android.cs, Platforms/iOS/Widgets/WidgetBridge.iOS.cs, and a no-op on Windows.
public static partial class WidgetBridge {
    public static partial void Save(WidgetSnapshot snapshot);

    public static partial WidgetSnapshot? Load();
}
