namespace Hakobu.Controls;

using Hakobu.Animation;
using Microsoft.Maui.Controls.Shapes;

// "Achievement unlocked" pop-up (design/achievements, boards 04–06): a card in the counter-panel green with a
// hinoki-gold rim and edge, 12 pt above the button row. It springs up (420 ms, Settle), pops its badge with
// six sparks and a success haptic at 180 ms, holds 3 s (longer while touched) and leaves (240 ms, Ease-in).
// Several unlocks play one after another, 160 ms apart; after three, the rest collapse into one
// "+N more achievements" card. Tapping a card opens its achievement on the Achievements screen (Opened; the
// "+N" card opens the screen with no achievement); dragging it down past 24 pt or a flick dismisses it.
// Reduce motion: fade in 200 ms, hold, fade out 200 ms. It waits while Blocked says another toast has the slot.
// Place it as the last child of the page's root Grid, under the Sheet; BottomInset keeps it above the buttons.
public sealed class AchievementToast : ContentView {
    private const double MaxWidth = 480;
    private const double Away = 124;               // the distance it slides
    private const int ScreenReaderHoldMs = 10000;   // a screen reader needs longer to read it out
    private const int ShownInARow = 3;

    private readonly Queue<Achievement> _queue = new();
    private readonly AchievementBadge _badge = new(52) { HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
    private readonly Border _more;
    private readonly Label _moreText;
    private readonly Grid _sparks = new() { WidthRequest = 52, HeightRequest = 52, InputTransparent = true };
    private readonly Label _overline, _title, _description;
    private readonly Grid _body;
    private readonly Grid _host;
    private CancellationTokenSource? _hold;
    private bool _running, _pressed, _dragging;
    private Achievement? _current;   // null on the "+N more" card

    // Distance of the card from the bottom of the page.
    public double BottomInset { get; set; } = 96;

    // When set, asked for the distance each time a card shows (Play: above the arrow pad or the button row).
    public Func<double>? BottomInsetSource { get; set; }

    // While it returns true, the next card waits (Play: a stuck-box, hint or solved toast is in the slot).
    public Func<bool>? Blocked { get; set; }

    public bool ReduceMotion => AppSettings.MotionReduced;

    // Tapped: the host opens the Achievements screen, on this achievement (null: the "+N more" card).
    public event EventHandler<Achievement?>? Opened;

    public AchievementToast() {
        IsVisible = false;
        VerticalOptions = LayoutOptions.End;
        HorizontalOptions = LayoutOptions.Fill;

        // The pop-up is 80 pt high: its three lines grow only so far with the system text size.
        _overline = new Label { FontFamily = "AtkinsonBold", FontSize = 11, CharacterSpacing = 1.54, LineBreakMode = LineBreakMode.TailTruncation }.Capped(1.3);
        _overline.SetAppThemeColor(Label.TextColorProperty, Sheet.Res("AchGoldLight"), Sheet.Res("AchGoldDark"));
        _title = new Label { FontFamily = "RoundedExtraBold", FontSize = 17, LineHeight = 1.1, MaxLines = 1, LineBreakMode = LineBreakMode.TailTruncation }.Capped(1.3);
        _title.SetAppThemeColor(Label.TextColorProperty, Sheet.Res("CounterPanelTextLight"), Sheet.Res("CounterPanelTextDark"));
        _description = new Label { FontFamily = "Atkinson", FontSize = 13, MaxLines = 1, LineBreakMode = LineBreakMode.TailTruncation }.Capped(1.3);
        _description.SetAppThemeColor(Label.TextColorProperty, Sheet.Res("CounterPanelLabelLight"), Sheet.Res("CounterPanelLabelDark"));
        var chevron = new SvgIcon { Source = "ic_chev", WidthRequest = 18, HeightRequest = 18, VerticalOptions = LayoutOptions.Center };
        chevron.SetAppThemeColor(SvgIcon.ColorProperty, Sheet.Res("CounterPanelLabelLight"), Sheet.Res("CounterPanelLabelDark"));

        // The "+N more" card shows a count disc in place of the badge
        _moreText = new Label { FontFamily = "RoundedExtraBold", FontSize = 17, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center, TextColor = Color.FromArgb("#FFF3E6") }.Capped(1.3);
        _more = new Border {
            StrokeThickness = 0,
            StrokeShape = new Ellipse(),
            WidthRequest = 52,
            HeightRequest = 52,
            Content = _moreText,
            IsVisible = false,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };
        _more.SetAppThemeColor(BackgroundColorProperty, Sheet.Res("GoalLight"), Sheet.Res("GoalDark"));

        var badgeBox = new Grid { WidthRequest = 52, HeightRequest = 52, VerticalOptions = LayoutOptions.Center, Children = { _sparks, _badge, _more } };
        _body = new Grid { ColumnDefinitions = new ColumnDefinitionCollection(new(52), new(GridLength.Star), new(GridLength.Auto)), ColumnSpacing = 12 };
        _body.Add(badgeBox, 0);
        _body.Add(new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center, Children = { _overline, _title, _description } }, 1);
        _body.Add(chevron, 2);
        AutomationProperties.SetIsInAccessibleTree(_body, false);

        // Card: 80 pt, radius 22, 1.5 pt hinoki rim, the 3 pt box-edge below, and the lift shadow on its own
        // shape behind (on Android a Shadow on the card itself can hide the canvases inside it).
        var card = new Border {
            HeightRequest = 80,
            Padding = new Thickness(14, 0),
            StrokeThickness = 1.5,
            StrokeShape = new RoundRectangle { CornerRadius = 22 },
            Content = _body,
        };
        card.SetAppThemeColor(BackgroundColorProperty, Sheet.Res("CounterPanelLight"), Sheet.Res("CounterPanelDark"));
        card.SetAppTheme<Brush>(Border.StrokeProperty, new SolidColorBrush(Sheet.Res("BoxLight")), new SolidColorBrush(Sheet.Res("BoxDark")));
        var edge = new Border { HeightRequest = 80, StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 22 }, TranslationY = 3, InputTransparent = true };
        edge.SetAppThemeColor(BackgroundColorProperty, Sheet.Res("BoxEdgeLight"), Sheet.Res("BoxEdgeDark"));
        var shadow = new Border {
            HeightRequest = 80,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 22 },
            InputTransparent = true,
            Shadow = new Shadow { Brush = Colors.Black, Offset = new Point(0, 12), Radius = 28, Opacity = .3f },
        };
        shadow.SetAppThemeColor(BackgroundColorProperty, Sheet.Res("CounterPanelLight"), Sheet.Res("CounterPanelDark"));
        foreach (var part in new View[] { edge, shadow }) {
            AutomationProperties.SetIsInAccessibleTree(part, false);
        }
        var host = new Grid { Padding = new Thickness(0, 0, 0, 3), Children = { shadow, edge, card } };
        Content = host;

        var tap = new TapGestureRecognizer();
        tap.Tapped += OnTapped;
        host.GestureRecognizers.Add(tap);
        var pan = new PanGestureRecognizer();
        pan.PanUpdated += OnPan;
        host.GestureRecognizers.Add(pan);
        var pointer = new PointerGestureRecognizer();
        pointer.PointerPressed += (_, _) => _pressed = true;
        pointer.PointerReleased += (_, _) => _pressed = false;
        pointer.PointerExited += (_, _) => _pressed = false;
        host.GestureRecognizers.Add(pointer);
        AutomationProperties.SetIsInAccessibleTree(host, true);
        SemanticProperties.SetHint(host, AppLanguages.Achievements_ToastHint);
        _host = host;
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
            // Let the solve animation and the results settle first (board 05, "With other toasts")
            await Task.Delay((int)HakobuDurations.ResultsAfter);
            int shown = 0;
            while (_queue.Count > 0) {
                await WaitForSlotAsync();
                if (_queue.Count == 0) {
                    break;
                }
                if (shown > 0) {
                    await Task.Delay((int)HakobuDurations.AchQueueGap);
                }
                if (shown == ShownInARow && _queue.Count > 1) {
                    int rest = _queue.Count;
                    _queue.Clear();
                    await PlayAsync(null, rest);
                } else {
                    await PlayAsync(_queue.Dequeue(), 0);
                }
                shown++;
            }
        } catch (Exception e) {
            System.Diagnostics.Debug.WriteLine($"Achievement pop-up failed: {e}");
        } finally {
            IsVisible = false;
            _running = false;
            _current = null;
        }
    }

    // Waits while another toast holds the bottom slot (at most 10 s).
    private async Task WaitForSlotAsync() {
        for (int waited = 0; Blocked?.Invoke() == true && waited < 10000; waited += 100) {
            await Task.Delay(100);
        }
    }

    // One card: an achievement, or (achievement null) the "+more" card for the rest.
    private async Task PlayAsync(Achievement? achievement, int more) {
        _current = achievement;
        string spoken;
        if (achievement != null) {
            _badge.Show(achievement, earned: true);
            _badge.IsVisible = true;
            _more.IsVisible = false;
            _overline.Text = AppLanguages.Achievements_Overline;
            _title.Text = achievement.Title;
            _description.Text = achievement.Description;
            spoken = string.Format(AppLanguages.Achievements_UnlockedA11yFormat, achievement.Title, achievement.Description);
        } else {
            _badge.IsVisible = false;
            _more.IsVisible = true;
            _moreText.Text = "+" + more;
            _overline.Text = AppLanguages.Achievements_MoreOverline;
            _title.Text = string.Format(AppLanguages.Achievements_MoreFormat, more);
            _description.Text = AppLanguages.Achievements_MoreDesc;
            spoken = string.Format(AppLanguages.Achievements_MoreA11yFormat, more);
        }
        SemanticProperties.SetDescription(_host, spoken);

        double width = Parent is View parent ? parent.Width : 0;
        double side = Math.Max(16, (width - MaxWidth) / 2);
        double bottom = BottomInsetSource?.Invoke() ?? BottomInset;
        Margin = new Thickness(side, 0, side, bottom);

        _sparks.Children.Clear();
        _dragging = false;
        var badge = achievement != null ? (View)_badge : _more;
        if (ReduceMotion) {
            Opacity = 0;
            TranslationY = 0;
            badge.Scale = 1;
            IsVisible = true;
            await this.FadeToAsync(1, HakobuDurations.AchReducedFade, HakobuEasing.EaseOut);
            Haptic();
        } else {
            Opacity = 0;
            TranslationY = Away;
            badge.Scale = .6;
            IsVisible = true;
            await Task.WhenAll(ArriveAsync(), PopBadgeAsync(badge));
        }
        SemanticScreenReader.Default.Announce(spoken);

        _hold = new CancellationTokenSource();
        try {
            // Real time, not counted delays (a busy UI thread stretches each one); a touch pauses it.
            long hold = IsScreenReaderOn() ? ScreenReaderHoldMs : HakobuDurations.AchHold;
            long held = 0;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (held < hold) {
                await Task.Delay(50, _hold.Token);
                long step = clock.ElapsedMilliseconds;
                clock.Restart();
                if (!_pressed && !_dragging) {
                    held += step;
                }
            }
        } catch (TaskCanceledException) {
            // Tapped, dragged away or cleared: leave now
        }

        if (ReduceMotion) {
            await this.FadeToAsync(0, HakobuDurations.AchReducedFade, HakobuEasing.EaseOut);
        } else {
            await LeaveAsync();
        }
        IsVisible = false;
        TranslationY = 0;
    }

    // +124 → −8 at 230 ms → 0 at 420 ms (Settle); opacity 0 → 1 over the first 150 ms.
    private Task ArriveAsync() {
        var done = new TaskCompletionSource();
        double rise = 230.0 / HakobuDurations.AchArrive;
        new Microsoft.Maui.Controls.Animation {
            { 0, rise, new Microsoft.Maui.Controls.Animation(v => TranslationY = v, Away, -8, HakobuEasing.Settle) },
            { rise, 1, new Microsoft.Maui.Controls.Animation(v => TranslationY = v, -8, 0, HakobuEasing.EaseInOut) },
            { 0, 150.0 / HakobuDurations.AchArrive, new Microsoft.Maui.Controls.Animation(v => Opacity = v, 0, 1) },
        }.Commit(this, "AchArrive", 16, HakobuDurations.AchArrive, Easing.Linear, (_, _) => done.TrySetResult());
        return done.Task;
    }

    // From the current place down 124 pt over 240 ms (Ease-in), fading over the last 120 ms.
    private Task LeaveAsync() {
        var done = new TaskCompletionSource();
        double from = TranslationY;
        new Microsoft.Maui.Controls.Animation {
            { 0, 1, new Microsoft.Maui.Controls.Animation(v => TranslationY = v, from, from + Away, HakobuEasing.EaseIn) },
            { .5, 1, new Microsoft.Maui.Controls.Animation(v => Opacity = v, 1, 0) },
        }.Commit(this, "AchLeave", 16, HakobuDurations.AchLeave, Easing.Linear, (_, _) => done.TrySetResult());
        return done.Task;
    }

    // From 180 ms the badge pops 60 % → 112 % → 100 % (Settle) with the haptic; from 260 ms six sparks fly out.
    private async Task PopBadgeAsync(View badge) {
        await Task.Delay((int)HakobuDurations.AchBadgePopDelay);
        Haptic();
        _ = SparksAsync();
        var done = new TaskCompletionSource();
        new Microsoft.Maui.Controls.Animation {
            { 0, .45, new Microsoft.Maui.Controls.Animation(v => badge.Scale = v, .6, 1.12, HakobuEasing.Settle) },
            { .45, 1, new Microsoft.Maui.Controls.Animation(v => badge.Scale = v, 1.12, 1, HakobuEasing.Settle) },
        }.Commit(this, "AchBadgePop", 16, HakobuDurations.AchBadgePop, Easing.Linear, (_, _) => done.TrySetResult());
        await done.Task;
    }

    // Six four-point stars, 7 and 9 pt, gold and cream, fly 30–36 pt out from the badge centre, shrinking to
    // 40 % and fading (520 ms, Ease-out).
    private async Task SparksAsync() {
        await Task.Delay((int)(HakobuDurations.AchSparksDelay - HakobuDurations.AchBadgePopDelay));
        bool dark = Application.Current?.RequestedTheme == AppTheme.Dark;
        var gold = Sheet.Res(dark ? "AchGoldDark" : "AchGoldLight");
        var cream = Color.FromArgb("#F7F0E4");
        for (int i = 0; i < 6; i++) {
            double angle = i * Math.PI / 3 - Math.PI / 2 + .35;
            double reach = i % 2 == 0 ? 36 : 30;
            var spark = AchievementBadge.Spark(i % 2 == 0 ? 9 : 7, i % 2 == 0 ? gold : cream);
            spark.TranslationX = Math.Cos(angle) * 20;
            spark.TranslationY = Math.Sin(angle) * 20;
            _sparks.Children.Add(spark);
            new Microsoft.Maui.Controls.Animation {
                { 0, 1, new Microsoft.Maui.Controls.Animation(v => spark.TranslationX = v, spark.TranslationX, Math.Cos(angle) * reach) },
                { 0, 1, new Microsoft.Maui.Controls.Animation(v => spark.TranslationY = v, spark.TranslationY, Math.Sin(angle) * reach) },
                { 0, 1, new Microsoft.Maui.Controls.Animation(v => spark.Scale = v, 1, .4) },
                { 0, 1, new Microsoft.Maui.Controls.Animation(v => spark.Opacity = v, 1, 0) },
            }.Commit(spark, "Spark", 16, HakobuDurations.AchSparks, HakobuEasing.EaseOut);
        }
    }

    // Drag down: the card follows the finger; past 24 pt it leaves, otherwise it springs back (300 ms, Settle).
    private void OnPan(object? sender, PanUpdatedEventArgs e) {
        if (!IsVisible || ReduceMotion) {
            return;
        }
        switch (e.StatusType) {
            case GestureStatus.Started:
                _dragging = true;
                this.AbortAnimation("AchArrive");
                break;
            case GestureStatus.Running:
                TranslationY = Math.Max(0, e.TotalY);
                break;
            case GestureStatus.Completed:
            case GestureStatus.Canceled:
                _dragging = false;
                if (TranslationY > 24) {
                    _hold?.Cancel();
                } else {
                    this.TranslateToAsync(0, 0, 300, HakobuEasing.Settle);
                }
                break;
        }
    }

    private void OnTapped(object? sender, TappedEventArgs e) {
        var achievement = _current;
        _queue.Clear();
        _hold?.Cancel();
        Opened?.Invoke(this, achievement);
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

    // A success haptic: iOS notification success, Android CONFIRM (API 30+; a click before).
    private static void Haptic() {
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
