namespace Hakobu.Controls;

using Hakobu.Animation;
using Microsoft.Maui.Controls.Shapes;

// "Achievement unlocked" pop-up (pattern from Mojiri's AchievementToast): a card in the counter-panel green with a
// hinoki-gold edge springs up from the bottom, pops its badge with a few sparks, holds 3 s and slides away.
// Several unlocks play one after another. Tapping it opens the Achievements screen (Opened); swiping down
// dismisses it; holding a finger on it keeps it. Reduce motion: a short fade instead.
// Place it as the last child of the page's root Grid, under the Sheet; BottomInset keeps it above the buttons.
public sealed class AchievementToast : ContentView {
    private const double MaxWidth = 480;
    private const int HoldMs = 3000;
    private const int ScreenReaderHoldMs = 8000;   // a screen reader needs longer to read it out
    private static readonly Color Gold = Color.FromArgb("#C9A46A");

    private readonly Queue<Achievement> _queue = new();
    private readonly AchievementBadge _badge = new(52) { HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
    private readonly Grid _sparks = new() { WidthRequest = 64, HeightRequest = 64, InputTransparent = true };
    private readonly Label _overline, _title, _description;
    private readonly Border _card, _ring;
    private CancellationTokenSource? _hold;
    private bool _running, _pressed;
    private Achievement? _current;

    // Distance of the card from the bottom of the page.
    public double BottomInset { get; set; } = 96;

    // When set, asked for the distance each time a card shows (Play: above the arrow pad or the button row).
    public Func<double>? BottomInsetSource { get; set; }

    public bool ReduceMotion { get; set; }

    // Tapped: the host opens the Achievements screen.
    public event EventHandler<Achievement>? Opened;

    public AchievementToast() {
        IsVisible = false;
        VerticalOptions = LayoutOptions.End;
        HorizontalOptions = LayoutOptions.Fill;

        _overline = new Label { Text = AppLanguages.Achievements_Overline, FontFamily = "AtkinsonBold", FontSize = 11, CharacterSpacing = 1.2, TextColor = Gold };
        _title = new Label { FontFamily = "RoundedExtraBold", FontSize = 17, LineBreakMode = LineBreakMode.TailTruncation };
        _description = new Label { FontFamily = "Atkinson", FontSize = 13, MaxLines = 2, LineBreakMode = LineBreakMode.TailTruncation };
        var chevron = new SvgIcon { Source = "ic_chev", WidthRequest = 18, HeightRequest = 18, VerticalOptions = LayoutOptions.Center };
        foreach (var label in new[] { _title, _description }) {
            label.SetAppThemeColor(Label.TextColorProperty, Sheet.Res("CounterPanelTextLight"), Sheet.Res("CounterPanelTextDark"));
        }
        _description.Opacity = .85;
        chevron.SetAppThemeColor(SvgIcon.ColorProperty, Sheet.Res("CounterPanelLabelLight"), Sheet.Res("CounterPanelLabelDark"));

        var badgeBox = new Grid { WidthRequest = 64, HeightRequest = 64, VerticalOptions = LayoutOptions.Center, Children = { _sparks, _badge } };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitionCollection(new(64), new(GridLength.Star), new(GridLength.Auto)), ColumnSpacing = 12 };
        grid.Add(badgeBox, 0);
        grid.Add(new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center, Children = { _overline, _title, _description } }, 1);
        grid.Add(chevron, 2);

        _card = new Border {
            MinimumHeightRequest = 88,
            Padding = new Thickness(12, 12, 14, 12),
            StrokeThickness = 1.5,
            Stroke = Gold,
            StrokeShape = new RoundRectangle { CornerRadius = 24 },
            Content = grid,
        };
        _card.SetAppThemeColor(BackgroundColorProperty, Sheet.Res("CounterPanelLight"), Sheet.Res("CounterPanelDark"));
        // 4 pt glow ring around the card (gold at 45 %)
        _ring = new Border {
            Padding = 4,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 28 },
            BackgroundColor = Gold.WithAlpha(.45f),
            Content = _card,
            Shadow = new Shadow { Brush = Colors.Black, Offset = new Point(0, 8), Radius = 18, Opacity = .25f },
        };
        Content = _ring;

        var tap = new TapGestureRecognizer();
        tap.Tapped += OnTapped;
        _ring.GestureRecognizers.Add(tap);
        var swipe = new SwipeGestureRecognizer { Direction = SwipeDirection.Down };
        swipe.Swiped += (_, _) => _hold?.Cancel();
        _ring.GestureRecognizers.Add(swipe);
        var pointer = new PointerGestureRecognizer();
        pointer.PointerPressed += (_, _) => _pressed = true;
        pointer.PointerReleased += (_, _) => _pressed = false;
        pointer.PointerExited += (_, _) => _pressed = false;
        _ring.GestureRecognizers.Add(pointer);
        AutomationProperties.SetIsInAccessibleTree(_ring, true);
        SemanticProperties.SetHint(_ring, AppLanguages.Achievements_ToastHint);
    }

    // Queues the achievements; they play one after another.
    public void Show(IReadOnlyList<Achievement> achievements) {
        foreach (var a in achievements) {
            _queue.Enqueue(a);
        }
        if (!_running && _queue.Count > 0) {
            _ = RunAsync();
        }
    }

    // Stops at once and forgets the queue (the page is leaving).
    public void Clear() {
        _queue.Clear();
        _hold?.Cancel();
    }

    private async Task RunAsync() {
        _running = true;
        try {
            // Let the board's solved animation start first
            await Task.Delay(350);
            bool first = true;
            while (_queue.TryDequeue(out var achievement)) {
                if (!first) {
                    await Task.Delay(200);
                }
                first = false;
                await PlayAsync(achievement);
            }
        } catch (Exception e) {
            System.Diagnostics.Debug.WriteLine($"Achievement pop-up failed: {e}");
        } finally {
            IsVisible = false;
            _running = false;
            _current = null;
        }
    }

    private async Task PlayAsync(Achievement achievement) {
        _current = achievement;
        _badge.Show(achievement.Icon, earned: true);
        _title.Text = achievement.Title;
        _description.Text = achievement.Description;
        string spoken = string.Format(AppLanguages.Achievements_UnlockedA11yFormat, achievement.Title, achievement.Description);
        SemanticProperties.SetDescription(_ring, spoken);

        double width = Parent is View parent ? parent.Width : 0;
        double side = Math.Max(16, (width - MaxWidth) / 2);
        double bottom = BottomInsetSource?.Invoke() ?? BottomInset;
        Margin = new Thickness(side, 0, side, bottom);
        double away = bottom + 160;   // below the screen

        _sparks.Children.Clear();
        if (ReduceMotion) {
            Opacity = 0;
            TranslationY = 0;
            _badge.Scale = 1;
            IsVisible = true;
            await this.FadeToAsync(1, (uint)HakobuDurations.ReducedMotionFade);
        } else {
            Opacity = 1;
            TranslationY = away;
            _badge.Scale = .6;
            IsVisible = true;
            var pop = PopBadgeAsync();
            await this.TranslateToAsync(0, 0, 380, Easing.SpringOut);
            await pop;
        }
        Haptic();
        SemanticScreenReader.Default.Announce(spoken);

        _hold = new CancellationTokenSource();
        try {
            int held = 0, hold = IsScreenReaderOn() ? ScreenReaderHoldMs : HoldMs;
            while (held < hold) {
                await Task.Delay(100, _hold.Token);
                if (!_pressed) {
                    held += 100;
                }
            }
        } catch (TaskCanceledException) {
            // Tapped, swiped down or cleared: leave now
        }

        if (ReduceMotion) {
            await this.FadeToAsync(0, (uint)HakobuDurations.ReducedMotionFade);
        } else {
            await this.TranslateToAsync(0, away, 260, Easing.CubicIn);
        }
        IsVisible = false;
    }

    // From 120 ms the badge pops .6 → 1.08 → 1 over 260 ms; six small sparks fly out and fade over 300 ms.
    private async Task PopBadgeAsync() {
        await Task.Delay(120);
        AddSparks();
        var done = new TaskCompletionSource();
        new Microsoft.Maui.Controls.Animation {
            { 0, .6, new Microsoft.Maui.Controls.Animation(v => _badge.Scale = v, .6, 1.08, Easing.CubicOut) },
            { .6, 1, new Microsoft.Maui.Controls.Animation(v => _badge.Scale = v, 1.08, 1, Easing.CubicIn) },
        }.Commit(this, "BadgePop", 16, 260, finished: (_, _) => done.TrySetResult());
        await done.Task;
    }

    private void AddSparks() {
        for (int i = 0; i < 6; i++) {
            double angle = i * Math.PI / 3 + .4;
            var spark = new BoxView {
                WidthRequest = 4,
                HeightRequest = 4,
                CornerRadius = 2,
                Color = Gold,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center,
                TranslationX = Math.Cos(angle) * 24,
                TranslationY = Math.Sin(angle) * 24,
            };
            _sparks.Children.Add(spark);
            _ = Task.WhenAll(
                spark.TranslateToAsync(Math.Cos(angle) * 34, Math.Sin(angle) * 34, 300, Easing.CubicOut),
                spark.FadeToAsync(0, 300));
        }
    }

    private void OnTapped(object? sender, TappedEventArgs e) {
        var achievement = _current;
        _queue.Clear();
        _hold?.Cancel();
        if (achievement != null) {
            Opened?.Invoke(this, achievement);
        }
    }

    // MAUI has no shared check for a running screen reader; the longer hold is used only where one is known.
    private static bool IsScreenReaderOn() {
#if ANDROID
        var manager = Android.App.Application.Context.GetSystemService(Android.Content.Context.AccessibilityService) as Android.Views.Accessibility.AccessibilityManager;
        return manager?.IsTouchExplorationEnabled == true;
#elif IOS || MACCATALYST
        return UIKit.UIAccessibility.IsVoiceOverRunning;
#else
        return false;
#endif
    }

    private static void Haptic() {
        try {
            HapticFeedback.Default.Perform(HapticFeedbackType.Click);
        } catch {
            // Not supported on this device (Windows).
        }
    }
}
