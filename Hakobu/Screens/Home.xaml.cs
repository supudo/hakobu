namespace Hakobu.Screens;

// The first screen (Home.dc.html): progress over the owned packs, the level to continue (in the pack played
// last) with a small board, and tiles for that pack's levels, the pack library, the store and the credits.
// The design's Daily puzzle and Achievements tiles come in later phases.
public partial class Home : ContentPage {
    private LevelPack? _pack;
    private IReadOnlyList<LevelPack> _all = [];
    private int _next;
    private bool _loaded;
    private Label? _levelsSub;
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

        if (Application.Current != null) {
            Application.Current.RequestedThemeChanged += (_, _) => {
                UpdateMascot();
                Thumbnail.InvalidateSurface();
            };
        }
        AppSettings.Changed += () => _ = ApplyThumbnailThemeAsync();
    }

    protected override async void OnAppearing() {
        base.OnAppearing();
        UpdateMascot();
        if (!_loaded) {
            _loaded = true;
            await Art.LoadAsync();
            Art.Redraw(this);
            BuildTiles();
            _ = StartGameServicesAsync();
        }
        _all = await LevelLibrary.GetAllAsync();
        var last = PackCatalog.Get(AppSettings.LastPack);
        _pack = _all.FirstOrDefault(p => p.Id == last.Id && Purchases.Owns(p.Info)) ?? _all[0];
        await ApplyThumbnailThemeAsync();
        Refresh();
        Thumbnail.Resume();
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
        if (_levelsSub != null) {
            _levelsSub.Text = string.Format(AppLanguages.Home_LevelsSubFormat, _pack.Name, Progress.SolvedCount(_pack), _pack.Levels.Count);
        }
        if (_packsSub != null) {
            _packsSub.Text = string.Format(AppLanguages.Home_PacksSubFormat, owned.Count, _all.Count);
        }
        _ = UpdateAchievementsAsync();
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

    private Task OpenNextAsync() => Navigation.PushAsync(new Play(_pack!, _next));

    private async Task OpenSheetAsync(View page) {
        Sheet.ReduceMotion = AppSettings.ReduceMotion;
        await Sheet.ShowAsync(page);
    }

    // Levels (the current pack's level select) in the panel green; Packs, Store and Achievements on the surface colour.
    // Credits are in Settings.
    private void BuildTiles() {
        var levels = Tile("ic_box", AppLanguages.Home_Levels, "", panel: true, out _levelsSub);
        levels.Activated += async (_, _) => await Navigation.PushAsync(new Levels(_pack!));
        var packs = Tile("ic_grid", AppLanguages.Home_Packs, "", panel: false, out _packsSub);
        packs.Activated += async (_, _) => await Navigation.PushAsync(new Packs());
        var store = Tile("ic_bag", AppLanguages.Home_Store, AppLanguages.Home_StoreSub, panel: false, out _);
        store.Activated += async (_, _) => await Navigation.PushAsync(new Store());
        var achievements = Tile("ic_trophy", AppLanguages.Home_Achievements, "", panel: false, out _achievementsSub);
        achievements.Activated += async (_, _) => await Navigation.PushAsync(new Achievements());
        Tiles.RowDefinitions = new RowDefinitionCollection(new(GridLength.Auto), new(GridLength.Auto));
        Tiles.Add(levels, 0, 0);
        Tiles.Add(packs, 1, 0);
        Tiles.Add(store, 0, 1);
        Tiles.Add(achievements, 1, 1);
        Art.Redraw(Tiles);
    }

    private static PieceButton Tile(string icon, string title, string subtitle, bool panel, out Label subtitleLabel) {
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
