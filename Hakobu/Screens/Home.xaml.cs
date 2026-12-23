namespace Hakobu.Screens;

// The first screen (Home.dc.html): progress over the owned packs, the level to continue (in the pack played
// last) with a small board, and tiles for the daily puzzle (with the streak badge), the pack library, the store and
// the achievements. A pack's level select is reached from Packs.
// On a cold start the packs and the art take a moment: a skeleton stands in for the progress line, the
// Continue card's text, board and button, and the tiles (Controls/Skeleton).
public partial class Home : ContentPage {
    private const double TileSpacing = 12;

    private LevelPack? _pack;
    private IReadOnlyList<LevelPack> _all = [];
    private int _next;
    private bool _loaded;
    private Label? _dailySub;
    private Border? _dailyBadge;
    private Label? _dailyBadgeText;
    private PieceButton? _dailyTile;
    private Label? _packsSub;
    private Label? _achievementsSub;

    public Home() {
        InitializeComponent();
        TitleLabel.Text = AppLanguages.Home_Title;
        ContinueCaption.Text = AppLanguages.Home_Continue.ToUpperInvariant();
        Thumbnail.ReduceMotion = true;   // a still picture: no idle breathing
        Thumbnail.SwipeEnabled = false;
        Thumbnail.Inset = new Thickness(0);

        var gear = new SvgIcon { Source = "ic_gear", HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        gear.SetAppThemeColor(SvgIcon.ColorProperty, Sheet.Res("SecondaryButtonIconLight"), Sheet.Res("SecondaryButtonIconDark"));
        var settings = new PieceButton(gear, 16, 2) { WidthRequest = 48, HeightRequest = 48, Description = AppLanguages.Pause_Settings };
        StyleSecondary(settings);
        settings.Activated += async (_, _) => await OpenSheetAsync(SheetPages.Settings(Sheet, Sheet.CloseAsync, close: true));
        SettingsHost.Content = settings;

        // Statistics (Screens/Stats), left of Settings: the same secondary button, the icon at the gear's size.
        var chart = new SvgIcon { Source = "ic_stats", HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        chart.SetAppThemeColor(SvgIcon.ColorProperty, Sheet.Res("SecondaryButtonIconLight"), Sheet.Res("SecondaryButtonIconDark"));
        var stats = new PieceButton(chart, 16, 2) { WidthRequest = 48, HeightRequest = 48, Description = AppLanguages.Stats_Title };
        StyleSecondary(stats);
        stats.Activated += async (_, _) => await Navigation.PushAsync(PageCache.StatsPage(Navigation));
        StatsHost.Content = stats;

        if (Application.Current != null) {
            Application.Current.RequestedThemeChanged += (_, _) => {
                UpdateMascot();
                Thumbnail.InvalidateSurface();
            };
        }
        AppSettings.Changed += () => _ = ApplyThumbnailThemeAsync();

        Placeholder
            .Draw(SolvedRow, (p, r) => {
                p.Line(new SKRect(r.Left, r.Top, r.Left + r.Width * .45f, r.Bottom));
                p.Line(new SKRect(r.Right - 34, r.Top, r.Right, r.Bottom));
            })
            .Lines(ContinueTitle, .5f, .36f)
            .Draw(ContinueDetail, (p, r) => {
                // One block per line: the detail wraps with large text.
                int lines = Math.Max(1, (int)Math.Round(r.Height / (ContinueDetail.FontSize * 1.25 * TextScale.Factor())));
                float line = r.Height / lines;
                for (int i = 0; i < lines; i++) {
                    float width = i == lines - 1 && lines > 1 ? .45f : .8f;
                    p.Line(new SKRect(r.Left, r.Top + i * line, r.Left + r.Width * width, r.Top + (i + 1) * line));
                }
            })
            .Block(ThumbFrame, 16)
            .Block(ContinueHost, 20)
            .Draw(Tiles, DrawTiles);
        // The tiles' height, for the next start's skeleton.
        Tiles.SizeChanged += (_, _) => {
            if (Tiles.Children.Count > 0 && Tiles.Height > 0 && Tiles.MinimumHeightRequest < 0) {
                AppSettings.HomeTilesHeight = Tiles.Height;
                AppSettings.HomeTilesLayout = TilesLayout;
            }
        };
    }

    protected override async void OnAppearing() {
        base.OnAppearing();
        UpdateMascot();
        bool first = !_loaded;
        if (first) {
            _loaded = true;
            BeginPlaceholder();
            // Let the first frames run before loading: the page gets its window insets (the system bars) before
            // the UI thread is busy with the content, so nothing moves when it arrives, and the first frame is
            // not slowed by the loading (measured: starting it earlier cost about 150 ms).
            await Task.Delay(50);
            // The art and the packs load together on the thread pool.
            _ = LevelLibrary.GetAllAsync();
            await Art.LoadAsync();
            Art.Redraw(this);
            BuildTiles();
            _ = StartGameServicesAsync();
            // App icon shortcuts, kept up to date from now on (Navigation/AppShortcuts).
            AppShortcuts.Attach();
            // The daily puzzle widget, kept up to date from now on (Services/WidgetPublisher).
            WidgetPublisher.Attach();
            // Store prices and owned products, a few seconds from now (Services/Purchases).
            Purchases.Attach();
            // iOS: an app icon choice restored from a backup is put back (Android does it when the app is left).
            if (DeviceInfo.Platform == DevicePlatform.iOS) {
                _ = AppIcons.ApplyAsync();
            }
        }
        _all = await LevelLibrary.GetAllAsync();
        var last = PackCatalog.Get(AppSettings.LastPack);
        _pack = _all.FirstOrDefault(p => p.Id == last.Id && Purchases.Owns(p.Info)) ?? _all[0];
        await ApplyThumbnailThemeAsync();
        Refresh();
        if (first) {
            Tiles.MinimumHeightRequest = -1;
            Placeholder.End();
        }
        Thumbnail.Resume();
        // A link or an app shortcut that came before Home was ready (a cold start) runs now (Navigation/DeepLinks).
        DeepLinks.MarkReady();
        await DeepLinks.RunPendingAsync();
        // A rating request that waited for an achievement pop-up (Services/StoreReview).
        await StoreReview.RequestPendingAsync();
        // The app closed by a crash last time: ask once whether to send the report (Services/CrashLogger). Only on
        // Home, never over a game a link opened.
        if (first && CrashLogger.ShouldOffer && Navigation.NavigationStack.Count <= 1 && !Sheet.IsOpen) {
            await OfferCrashReportAsync();
        }
    }

    // Send (the feedback page with the report switch on), Not now (asked again on a later launch, at most twice),
    // Don't ask. Closing the sheet any other way counts as Not now.
    private async Task OfferCrashReportAsync() {
        bool answered = false;
        async Task Answer(Action record) {
            answered = true;
            record();
            await Sheet.CloseAsync();
        }
        void OnClosed(object? sender, EventArgs e) {
            Sheet.Closed -= OnClosed;
            if (!answered) {
                CrashLogger.Offered(later: true);
            }
        }
        var text = new Label { Text = AppLanguages.Crash_Text, FontFamily = "Atkinson", FontSize = 16, LineHeight = 1.3, HorizontalTextAlignment = TextAlignment.Center };
        Sheet.Themed(text, Label.TextColorProperty, "Text");
        var page = Sheet.Page(
            Sheet.Header(AppLanguages.Crash_Title, null, mascot: true),
            text,
            Sheet.PrimaryButton(AppLanguages.Feedback_Send, "ic_mail", () => {
                answered = true;
                return Sheet.SwapAsync(SheetPages.FeedbackPage(Sheet, async () => {
                    // Back without sending the report: asked again later, like Not now.
                    if (CrashLogger.ShouldOffer) {
                        CrashLogger.Offered(later: true);
                    }
                    await Sheet.CloseAsync();
                }, attach: true, close: true));
            }),
            Sheet.RowButton("ic_clock", AppLanguages.Crash_NotNow, () => Answer(() => CrashLogger.Offered(later: true))),
            Sheet.RowButton("ic_x", AppLanguages.Crash_DontAsk, () => Answer(CrashLogger.StopAsking)));
        Sheet.Closed += OnClosed;
        await OpenSheetAsync(page);
    }

    // Until the first load is done: the labels hold blank text with their final number of lines and the tile
    // grid its last height, so the skeleton has the content's shape and nothing moves when it arrives.
    private void BeginPlaceholder() {
        SolvedLabel.Text = PercentLabel.Text = "\u00A0";
        ContinueTitle.Text = "\u00A0\n\u00A0";
        // Hidden while loading: a typical detail wraps like the real one will.
        ContinueDetail.Text = string.Format(AppLanguages.Home_ProgressFormat, Counts.Moves(0), 0, 2);
        double saved = AppSettings.HomeTilesLayout == TilesLayout ? AppSettings.HomeTilesHeight : 0;
        int rows = TextScale.Large ? 4 : 2;
        Tiles.MinimumHeightRequest = saved > 0 ? saved : rows * EstimatedTileHeight() + (rows - 1) * TileSpacing;
        // The first appearance is a cold start: the UI thread is busy until the content is in, so a delayed
        // placeholder would never get its turn. Show it from the first frame.
        Placeholder.Begin(showAtOnce: true);
    }

    // A tile's padding, icon well, title and subtitle (see Tile) at the system text size.
    // The tiles' text size and language, which their height depends on.
    private static string TilesLayout => FormattableString.Invariant($"{TextScale.Factor():0.00}|{System.Globalization.CultureInfo.CurrentUICulture.Name}");

    private static double EstimatedTileHeight() {
        double scale = TextScale.Factor();
        return Math.Max(132, 16 + 44 + 10 + 19 * 1.3 * scale + 10 + 14 * 1.3 * scale + 16);
    }

    // Two rows of two tiles (one column of four with large text): the first (Daily puzzle) on the panel green,
    // the others on the surface colour.
    private static void DrawTiles(SkeletonPainter p, SKRect r) {
        int columns = TextScale.Large ? 1 : 2, rows = 4 / columns;
        float w = (r.Width - (float)TileSpacing * (columns - 1)) / columns, h = (r.Height - (float)TileSpacing * (rows - 1)) / rows;
        float scale = (float)TextScale.Factor();
        for (int i = 0; i < 4; i++) {
            float x = r.Left + i % columns * (w + (float)TileSpacing), y = r.Top + i / columns * (h + (float)TileSpacing);
            bool panel = i == 0;
            var tile = new SKRect(x, y, x + w, y + h);
            if (panel) {
                p.Panel(tile, 22);
            } else {
                p.Card(tile, 22);
            }
            p.Block(new SKRect(x + 16, y + 16, x + 60, y + 60), 14, panel);
            float name = 19 * 1.3f * scale, sub = 14 * 1.3f * scale;
            float top = y + 16 + 44 + 10;
            p.Line(new SKRect(x + 16, top, x + 16 + (w - 32) * .55f, top + name), panel);
            top += name + 10;
            p.Line(new SKRect(x + 16, top, x + 16 + (w - 32) * .75f, top + sub), panel);
        }
    }

    // The Continue picture follows the pack's theme (a free pack's follows the board style setting).
    private async Task ApplyThumbnailThemeAsync() {
        if (_pack == null) {
            Thumbnail.InvalidateSurface();
            return;
        }
        var theme = _pack.Theme;
        await Art.LoadAsync(theme.Id);
        Thumbnail.Theme = theme;
        ThumbFrame.SetAppThemeColor(VisualElement.BackgroundColorProperty, theme.Light.Background, theme.Dark.Background);
        Thumbnail.InvalidateSurface();
    }

    protected override void OnDisappearing() {
        base.OnDisappearing();
        Thumbnail.Pause();
    }

    protected override bool OnBackButtonPressed() {
        if (Sheet.IsVisible) {
            _ = Sheet.CloseAsync();
            return true;
        }
        return base.OnBackButtonPressed();
    }

    private void UpdateMascot() {
        bool dark = Application.Current?.RequestedTheme == AppTheme.Dark;
        Mascot.Source = dark ? "mascot_idle_right_dark" : "mascot_idle_right_light";
    }

    // Progress, and the Continue card: the saved game, or the next level to play.
    private void Refresh() {
        if (_pack == null) {
            return;
        }
        var owned = _all.Where(p => Purchases.Owns(p.Info)).ToList();
        int total = owned.Sum(p => p.Levels.Count);
        int solved = owned.Sum(Progress.SolvedCount);
        int percent = (int)Math.Round(100.0 * solved / Math.Max(1, total));
        SolvedLabel.FormattedText = Bold(string.Format(AppLanguages.Home_SolvedFormat, "\u0001", total), solved.ToString());
        PercentLabel.Text = $"{percent}%";
        SemanticProperties.SetDescription(ProgressTrack, string.Format(AppLanguages.Home_SolvedFormat, solved, total));
        ProgressTrack.SizeChanged -= OnTrackSized;
        ProgressTrack.SizeChanged += OnTrackSized;
        OnTrackSized(null, EventArgs.Empty);

        _next = Progress.NextLevel(_pack);
        var game = new GameState(_pack.Levels[_next]);
        var saved = Progress.Saved(_pack.Id);
        bool resume = saved != null && saved.Index == _next && saved.Moves.Length > 0;
        if (resume) {
            game.Replay(saved!.Moves);
        }
        Thumbnail.Load(game);
        ContinueTitle.Text = $"{_pack.Name}\n{string.Format(AppLanguages.Play_LevelFormat, _next + 1)}";
        ContinueDetail.Text = string.Format(AppLanguages.Home_ProgressFormat, Counts.Moves(game.Moves), game.BoxesOnGoals, game.Boxes.Count);
        var button = Sheet.PrimaryButton(resume ? AppLanguages.Pause_Resume : AppLanguages.Common_Play, "ic_play", OpenNextAsync);
        button.Description = $"{(resume ? AppLanguages.Pause_Resume : AppLanguages.Common_Play)}, {_pack.Name}, {string.Format(AppLanguages.Play_LevelFormat, _next + 1)}";
        ContinueHost.Content = button;
        if (_packsSub != null) {
            _packsSub.Text = string.Format(AppLanguages.Home_PacksSubFormat, owned.Count, _all.Count);
        }
        _ = UpdateAchievementsAsync();
        _ = UpdateDailyAsync();
    }

    // The Daily puzzle tile: "Sun, Dec 20 · not played", and the streak badge while there is a streak.
    private async Task UpdateDailyAsync() {
        var daily = await DailyPuzzle.GetAsync();
        var summary = DailyStreak.Summary(DailyPuzzle.History(), daily.Today);
        if (_dailySub == null || _dailyBadge == null || _dailyBadgeText == null || _dailyTile == null) {
            return;
        }
        string date = daily.Today.ToString(AppLanguages.Daily_ShortDateFormat, System.Globalization.CultureInfo.CurrentCulture);
        string state = daily.NothingLeft ? AppLanguages.Home_DailyAllSolved
            : daily.PickSolved ? AppLanguages.Home_DailySolved
            : AppLanguages.Home_DailyNotPlayed;
        _dailySub.Text = string.Format(AppLanguages.Daily_PartsFormat, date, state);
        _dailyBadge.IsVisible = summary.Current > 0;
        _dailyBadgeText.Text = summary.Current.ToString(System.Globalization.CultureInfo.CurrentCulture);
        string streak = summary.Current > 0 ? $", {string.Format(AppLanguages.Daily_StreakFormat, summary.Current)}" : "";
        _dailyTile.Description = $"{AppLanguages.Daily_Title}{streak}, {_dailySub.Text}";
    }

    // Game Center / Play Games sign-in once per launch, after the first, quiet achievement check.
    private static async Task StartGameServicesAsync() {
        await AchievementBook.EnsureReadyAsync();
        await GameServices.StartAsync();
    }

    // The tile's "3 of 18 unlocked". New unlocks are stored and shown by Play; Home only runs the first, quiet check.
    private async Task UpdateAchievementsAsync() {
        await AchievementBook.EnsureReadyAsync();
        var states = await AchievementBook.GetAsync();
        if (_achievementsSub != null) {
            _achievementsSub.Text = string.Format(AppLanguages.Home_AchievementsSubFormat, states.Count(s => s.IsEarned), states.Count);
        }
    }

    private void OnTrackSized(object? sender, EventArgs e) {
        if (_pack == null || ProgressTrack.Width <= 0) {
            return;
        }
        var owned = _all.Where(p => Purchases.Owns(p.Info)).ToList();
        double share = (double)owned.Sum(Progress.SolvedCount) / Math.Max(1, owned.Sum(p => p.Levels.Count));
        ProgressFill.WidthRequest = Math.Max(share > 0 ? 8 : 0, ProgressTrack.Width * share);
    }

    private Task OpenNextAsync() => Navigation.PushAsync(PageCache.PlayFor(_pack!, _next, Navigation));

    private async Task OpenSheetAsync(View page) {
        await Sheet.ShowAsync(page);
    }

    // Daily puzzle in the panel green; Packs, Store and Achievements on the surface colour. Credits are in Settings.
    private void BuildTiles() {
        var daily = Tile("ic_cal", AppLanguages.Daily_Title, "", panel: true, out _dailySub, StreakBadge());
        daily.Activated += async (_, _) => await Navigation.PushAsync(PageCache.DailyPage(Navigation));
        _dailyTile = daily;
        var packs = Tile("ic_grid", AppLanguages.Home_Packs, "", panel: false, out _packsSub);
        packs.Activated += async (_, _) => await Navigation.PushAsync(PageCache.PacksPage(Navigation));
        var store = Tile("ic_bag", AppLanguages.Home_Store, AppLanguages.Home_StoreSub, panel: false, out _);
        store.Activated += async (_, _) => await Navigation.PushAsync(PageCache.StorePage(Navigation));
        var achievements = Tile("ic_trophy", AppLanguages.Home_Achievements, "", panel: false, out _achievementsSub);
        achievements.Activated += async (_, _) => await Navigation.PushAsync(PageCache.AchievementsPage(Navigation));
        // Large text: one column, so the titles keep their words whole ("Achievements").
        int columns = TextScale.Large ? 1 : 2;
        Tiles.ColumnDefinitions = new ColumnDefinitionCollection(
            Enumerable.Range(0, columns).Select(_ => new ColumnDefinition(GridLength.Star)).ToArray());
        Tiles.RowDefinitions = new RowDefinitionCollection(Enumerable.Range(0, 4 / columns).Select(_ => new RowDefinition(GridLength.Auto)).ToArray());
        PieceButton[] tiles = [daily, packs, store, achievements];
        for (int i = 0; i < tiles.Length; i++) {
            Tiles.Add(tiles[i], i % columns, i / columns);
        }
        Art.Redraw(Tiles);
    }

    // The red pill with a flame and the streak's days, top right on the Daily puzzle tile. Hidden with no streak.
    private View StreakBadge() {
        var flame = new SvgIcon { Source = "ic_streak", Color = Colors.White, WidthRequest = 14, HeightRequest = 14, VerticalOptions = LayoutOptions.Center };
        _dailyBadgeText = new Label { FontFamily = "AtkinsonBold", FontSize = 13, TextColor = Colors.White, VerticalOptions = LayoutOptions.Center }.Capped(1.4);   // a 26 pt pill
        _dailyBadge = new Border {
            StrokeThickness = 0,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 13 },
            HeightRequest = 26,
            Padding = new Thickness(10, 0),
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.Start,
            IsVisible = false,
            Content = new HorizontalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center, Children = { flame, _dailyBadgeText } },
        };
        _dailyBadge.SetAppThemeColor(Border.BackgroundColorProperty, Sheet.Res("GoalLight"), Sheet.Res("GoalDark"));
        return _dailyBadge;
    }

    private static PieceButton Tile(string icon, string title, string subtitle, bool panel, out Label subtitleLabel, View? badge = null) {
        var glyph = new SvgIcon { Source = icon, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        var well = new Border {
            StrokeThickness = 0,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 14 },
            WidthRequest = 44,
            HeightRequest = 44,
            HorizontalOptions = LayoutOptions.Start,
            Content = glyph,
        };
        var name = new Label { Text = title, FontFamily = "RoundedExtraBold", FontSize = 19 };
        var sub = new Label { Text = subtitle, FontFamily = "Atkinson", FontSize = 14 };
        subtitleLabel = sub;
        var content = new Grid {
            Padding = 16,
            RowSpacing = 10,
            RowDefinitions = new RowDefinitionCollection(new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto)),
        };
        content.Add(well, 0, 0);
        if (badge != null) {
            content.Add(badge, 0, 0);
        }
        content.Add(name, 0, 1);
        content.Add(sub, 0, 2);
        var tile = new PieceButton(content, 22, 3) { MinimumHeightRequest = 132, Description = title };
        if (panel) {
            glyph.SetAppThemeColor(SvgIcon.ColorProperty, Sheet.Res("CounterPanelTextLight"), Sheet.Res("CounterPanelTextDark"));
            well.BackgroundColor = Color.FromArgb("#1FFFFFFF");
            name.SetAppThemeColor(Label.TextColorProperty, Sheet.Res("CounterPanelTextLight"), Sheet.Res("CounterPanelTextDark"));
            sub.SetAppThemeColor(Label.TextColorProperty, Sheet.Res("CounterPanelLabelLight"), Sheet.Res("CounterPanelLabelDark"));
            tile.Face.SetAppThemeColor(Border.BackgroundColorProperty, Sheet.Res("CounterPanelLight"), Sheet.Res("CounterPanelDark"));
            tile.Face.SetAppThemeColor(Border.StrokeProperty, Sheet.Res("ButtonEdgeLight"), Sheet.Res("ButtonEdgeDark"));
            tile.Edge.BackgroundColor = Color.FromArgb("#33000000");
        } else {
            glyph.SetAppThemeColor(SvgIcon.ColorProperty, Sheet.Res("SecondaryButtonIconLight"), Sheet.Res("SecondaryButtonIconDark"));
            well.SetAppThemeColor(Border.BackgroundColorProperty, Sheet.Res("SurfaceInsetLight"), Sheet.Res("SurfaceInsetDark"));
            name.SetAppThemeColor(Label.TextColorProperty, Sheet.Res("TextLight"), Sheet.Res("TextDark"));
            sub.SetAppThemeColor(Label.TextColorProperty, Sheet.Res("TextMutedLight"), Sheet.Res("TextMutedDark"));
            tile.Face.SetAppThemeColor(Border.BackgroundColorProperty, Sheet.Res("SurfaceLight"), Sheet.Res("SurfaceDark"));
            tile.Face.SetAppThemeColor(Border.StrokeProperty, Sheet.Res("HairlineLight"), Sheet.Res("HairlineDark"));
            tile.Edge.SetAppThemeColor(Border.BackgroundColorProperty, Sheet.Res("HairlineLight"), Sheet.Res("HairlineDark"));
        }
        return tile;
    }

    private static void StyleSecondary(PieceButton button) {
        button.Face.SetAppThemeColor(Border.BackgroundColorProperty, Sheet.Res("SecondaryButtonLight"), Sheet.Res("SecondaryButtonDark"));
        button.Face.SetAppThemeColor(Border.StrokeProperty, Sheet.Res("ButtonEdgeLight"), Sheet.Res("ButtonEdgeDark"));
        button.Edge.SetAppThemeColor(Border.BackgroundColorProperty, Sheet.Res("ButtonEdgeLight"), Sheet.Res("ButtonEdgeDark"));
    }

    // The text with the \u0001 marker replaced by value in bold ("128 of 845 levels solved").
    private static FormattedString Bold(string text, string value) {
        var parts = text.Split('\u0001');
        var formatted = new FormattedString();
        formatted.Spans.Add(new Span { Text = parts[0] });
        formatted.Spans.Add(new Span { Text = value, FontFamily = "AtkinsonBold" });
        if (parts.Length > 1) {
            formatted.Spans.Add(new Span { Text = parts[1] });
        }
        return formatted;
    }
}
