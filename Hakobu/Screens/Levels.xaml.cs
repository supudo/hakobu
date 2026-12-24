namespace Hakobu.Screens;

using Hakobu.Animation;
using Microsoft.Maui.Controls.Shapes;

// Level select for one pack (LevelSelect.dc.html): stats, a grid of level tiles with stars, and a card
// for the selected level with the player's best, the fewest pushes, and Play / Resume / Replay.
// Building the tiles takes a moment, so the page is pushed first with empty tiles in the grid's final layout
// (Controls/Skeleton) and the tiles are built once it is in. A solved level's stars pulse until the solver has
// found its fewest pushes. The built page is kept for later visits (PageCache), which only refresh it.
public partial class Levels : ContentPage {
    private const int Columns = 5;
    private const float RowHeight = 65, TileHeight = 62, ColumnGap = 10, RowGap = 12;

    private readonly LevelPack _pack;
    private readonly List<PieceButton> _tiles = [];
    private int _selected;
    private bool _refreshQueued;
    private bool _filling;
    private CancellationTokenSource? _fill;
    private Border? _ring;    // the current level's ring, and _pulse while it pulses
    private Border? _pulse;
    private string _tilesKey = "";   // what the tiles show, to rebuild them only when it changes
    private string _buttonKey = "";
    private bool _built;
    private bool _fillDone;
    private readonly List<View> _pendingStars = [];
    private readonly Action _pulseStars;
    private int? _lockedLink;   // a locked level a link asked for: explained once the page is shown
    private int? _reverseSolved;  // a level just solved in reverse: selected on the next appearance, its stars stamp in

    // Back from a reverse solve (Play.Reverse.cs): that level stays selected and its Reverse row's stars stamp in.
    public void ShowReverseSolved(int index) => _reverseSolved = index;

    // A link opened a locked level (Navigation/DeepLinks): the page says why on its next appearance.
    public void ExplainLocked(int index) => _lockedLink = index;

    public LevelPack Pack => _pack;

    public Levels(LevelPack pack) {
        _pack = pack;
        InitializeComponent();
        PackTitle.Text = pack.Name;
        PackByline.Text = PackCatalog.Byline(pack.Info);
        SolvedCaption.Text = AppLanguages.Levels_Solved;
        OptimalCaption.Text = AppLanguages.Levels_Optimal;
        StarsCaption.Text = AppLanguages.Levels_Stars;
        UnlockNote.Text = AppLanguages.Levels_UnlockNote;
        BestCaption.Text = AppLanguages.Levels_YourBest;
        FewestCaption.Text = AppLanguages.Levels_Fewest;
        ReverseCaption.Text = AppLanguages.Reverse_RowLabel;

        var back = new SvgIcon { Source = "ic_back", HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        back.SetAppThemeColor(SvgIcon.ColorProperty, Sheet.Res("SecondaryButtonIconLight"), Sheet.Res("SecondaryButtonIconDark"));
        var backButton = new PieceButton(back, 16, 2) { WidthRequest = 48, HeightRequest = 48, Description = AppLanguages.Common_Back };
        backButton.Face.SetAppThemeColor(Border.BackgroundColorProperty, Sheet.Res("SecondaryButtonLight"), Sheet.Res("SecondaryButtonDark"));
        backButton.Face.SetAppThemeColor(Border.StrokeProperty, Sheet.Res("ButtonEdgeLight"), Sheet.Res("ButtonEdgeDark"));
        backButton.Edge.SetAppThemeColor(Border.BackgroundColorProperty, Sheet.Res("ButtonEdgeLight"), Sheet.Res("ButtonEdgeDark"));
        backButton.Activated += async (_, _) => await Navigation.PopAsync();
        BackHost.Content = backButton;

        var lockIcon = new SvgIcon { Source = "ic_lock", WidthRequest = 18, HeightRequest = 18 };
        lockIcon.SetAppThemeColor(SvgIcon.ColorProperty, Sheet.Res("TextMutedLight"), Sheet.Res("TextMutedDark"));
        LockHost.Content = lockIcon;

        for (int c = 0; c < Columns; c++) {
            LevelGrid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        }
        for (int r = 0; r < (pack.Levels.Count + Columns - 1) / Columns; r++) {
            LevelGrid.RowDefinitions.Add(new RowDefinition(RowHeight));
        }
        // The grid scrolls under the detail card: room for it below the last row.
        DetailHost.SizeChanged += (_, _) => LevelGrid.Padding = new Thickness(16, 8, 16, DetailHost.Height + 16);

        ShowBanner();
        GridSkeleton.Draw(LevelGrid, DrawGrid);
        _pulseStars = () => {
            foreach (var stars in _pendingStars) {
                stars.Opacity = SkeletonClock.Opacity;
            }
        };
    }

    // The pack's banner at the top, once the list of art files is in (it usually is: Packs read it). Modest: as wide
    // as it may be (PackPictures.BannerWidest) and at most 150 pt tall (full width on a phone), 96 with large text, so the grid keeps its room.
    private void ShowBanner() {
        if (BannerHost.Content != null || !PackPictures.IsLoaded) {
            return;
        }
        if (PackArt.Banner(_pack.Info, new CornerRadius(20), aspect: PackPictures.BannerWidest, maxHeight: TextScale.Large ? 96 : 150) is { } banner) {
            BannerHost.Content = banner;
            BannerHost.IsVisible = true;
        }
    }

    protected override async void OnAppearing() {
        base.OnAppearing();
        Progress.Changed += QueueRefresh;
        AppSettings.Changed += QueueRefresh;   // reduce motion turned on or off: the pulse goes or comes back
        if (!_built) {
            // The tiles are built once the page is in (OnNavigatedTo), so the push starts at once. The stats
            // and the detail card are quick: they are there from the start.
            GridSkeleton.Begin(showAtOnce: true);
            _selected = Progress.NextLevel(_pack);
            UpdateStats();
            UpdateDetail();
            return;
        }
        await ShowAsync();
    }

    protected override async void OnNavigatedTo(NavigatedToEventArgs args) {
        base.OnNavigatedTo(args);
        if (_built) {
            return;
        }
        _built = true;
        await ShowAsync();
    }

    private async Task ShowAsync() {
        await Task.WhenAll(Art.LoadAsync(), PackArt.PrepareAsync(new[] { _pack.Info }, "banner"));
        ShowBanner();
        int? stamp = _reverseSolved;
        _reverseSolved = null;
        _selected = stamp ?? Progress.NextLevel(_pack);
        Refresh();
        Art.Redraw(this);
        if (stamp != null) {
            StampReverseStars();
        }
        GridSkeleton.End();
        await GridScroll.ScrollToAsync(_tiles[_selected], ScrollToPosition.Center, false);
        if (_lockedLink is int locked) {
            _lockedLink = null;
            await ShowLockedAsync(locked);
        }
        // A rating request that waited for an achievement pop-up (Services/StoreReview).
        await StoreReview.RequestPendingAsync();

        // The stars need the fewest pushes of each level: the solver fills them in the background.
        if (!_filling) {
            _filling = true;
            _fill = new CancellationTokenSource();
            try {
                await Progress.FillFewestPushesAsync(_pack, _fill.Token);
                _fillDone = !_fill.IsCancellationRequested;
            } catch (OperationCanceledException) {
                // The page was left.
            }
            _filling = false;
            Refresh();
        }
    }

    // Why a level is locked: the levels that open it.
    private Task ShowLockedAsync(int index) {
        int first = Math.Max(1, index + 1 - Progress.UnlockAhead);
        return Sheet.ShowAsync(Sheet.Page(
            Sheet.Header(string.Format(AppLanguages.Levels_LockedTitleFormat, index + 1),
                string.Format(AppLanguages.Levels_LockedTextFormat, first, index)),
            Sheet.PrimaryButton(AppLanguages.Common_Ok, null, Sheet.CloseAsync)));
    }

    protected override bool OnBackButtonPressed() {
        if (Sheet.IsVisible) {
            _ = Sheet.CloseAsync();
            return true;
        }
        return base.OnBackButtonPressed();
    }

    protected override void OnDisappearing() {
        base.OnDisappearing();
        Progress.Changed -= QueueRefresh;
        AppSettings.Changed -= QueueRefresh;
        _fill?.Cancel();
        PausePulse();
    }

    // Progress changes arrive in bursts (one per level while the solver runs): redraw once.
    private void QueueRefresh() {
        if (_refreshQueued) {
            return;
        }
        _refreshQueued = true;
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(250), () => {
            _refreshQueued = false;
            Refresh();
        });
    }

    private void Refresh() {
        int count = _pack.Levels.Count;
        UpdateStats();

        int current = Progress.NextLevel(_pack);
        // A tap is lost when its tile or button is replaced under the finger: the solver stores a
        // result every few hundred milliseconds, so rebuild only what changed.
        string key = $"{current},{_selected},{AppSettings.MotionReduced},{_fillDone}:" + string.Concat(Enumerable.Range(0, count).Select(i =>
            Progress.IsUnlocked(_pack.Id, i) ? Progress.Stars(_pack.Id, i).ToString() : "x"));
        if (key == _tilesKey) {
            ResumePulse();
            UpdateDetail();
            return;
        }
        _tilesKey = key;
        StopPulse();
        LevelGrid.Children.Clear();
        _tiles.Clear();
        for (int i = 0; i < count; i++) {
            var tile = BuildTile(i, i == current, i == _selected);
            _tiles.Add(tile);
            LevelGrid.Add(tile, i % Columns, i / Columns);
        }
        ResumePulse();
        UpdateDetail();
    }

    private void UpdateStats() {
        int count = _pack.Levels.Count;
        SolvedValue.Text = $"{Progress.SolvedCount(_pack)}/{count}";
        OptimalValue.Text = Progress.OptimalCount(_pack).ToString();
        StarsValue.Text = $"{Progress.StarCount(_pack)}/{count * GameRules.StarsForFewestPushes}";
        SemanticProperties.SetDescription(StatsPanel, string.Format(AppLanguages.Levels_StatsA11yFormat,
            Progress.SolvedCount(_pack), count, Progress.OptimalCount(_pack), Progress.StarCount(_pack), count * GameRules.StarsForFewestPushes));
    }

    private PieceButton BuildTile(int index, bool current, bool selected) {
        bool unlocked = Progress.IsUnlocked(_pack.Id, index);
        bool solved = Progress.IsSolved(_pack.Id, index);
        int stars = Progress.Stars(_pack.Id, index);
        var content = new VerticalStackLayout { Spacing = 5, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        string a11y;
        if (!unlocked) {
            var icon = new SvgIcon { Source = "ic_lock", WidthRequest = 20, HeightRequest = 20, HorizontalOptions = LayoutOptions.Center };
            icon.SetAppThemeColor(SvgIcon.ColorProperty, Sheet.Res("TextMutedLight"), Sheet.Res("TextMutedDark"));
            content.Children.Add(icon);
            a11y = string.Format(AppLanguages.Levels_A11yLockedFormat, index + 1);
        } else {
            var number = new Label { Text = (index + 1).ToString(), FontFamily = "RoundedExtraBold", FontSize = 22, HorizontalOptions = LayoutOptions.Center }
                .Capped(1.15);   // a 62 pt tile: the number and its tag or stars must fit
            number.SetAppThemeColor(Label.TextColorProperty, Sheet.Res("TextLight"), Sheet.Res("TextDark"));
            content.Children.Add(number);
            if (current && !solved) {
                var play = new Label { Text = AppLanguages.Levels_PlayTag, FontFamily = "AtkinsonBold", FontSize = 11, CharacterSpacing = 1.2, HorizontalOptions = LayoutOptions.Center }
                    .Capped(1.15);
                play.SetAppThemeColor(Label.TextColorProperty, Sheet.Res("GoalLight"), Sheet.Res("GoalDark"));
                content.Children.Add(play);
                a11y = string.Format(AppLanguages.Levels_A11yInProgressFormat, index + 1);
            } else if (solved) {
                // Not known yet while the solver looks for the fewest pushes: empty stars that pulse.
                bool pending = !_fillDone && Progress.FewestPushes(_pack.Id, index) == null;
                var row = new HorizontalStackLayout { Spacing = 6, HorizontalOptions = LayoutOptions.Center };
                for (int s = 0; s < 2; s++) {
                    bool filled = !pending && s < stars;
                    // An empty star is the muted text colour, faded: SvgIcon tints without the colour's alpha (so not Track).
                    var star = new SvgIcon { Source = "ic_star", WidthRequest = 12, HeightRequest = 12, Opacity = filled ? 1 : .3 };
                    Sheet.Themed(star, SvgIcon.ColorProperty, filled ? "Goal" : "TextMuted");
                    row.Children.Add(star);
                }
                content.Children.Add(row);
                if (pending) {
                    _pendingStars.Add(row);
                }
                a11y = string.Format(AppLanguages.Levels_A11ySolvedFormat, index + 1, stars);
            } else {
                a11y = string.Format(AppLanguages.Levels_A11yNotSolvedFormat, index + 1);
            }
        }

        var tile = new PieceButton(content, 16, 3) { HeightRequest = 62, VerticalOptions = LayoutOptions.Start, Description = a11y };
        if (!unlocked) {
            tile.Face.BackgroundColor = Colors.Transparent;
            tile.Face.StrokeThickness = 1.5;
            tile.Face.StrokeDashArray = [4, 3];
            tile.Face.SetAppThemeColor(Border.StrokeProperty, Sheet.Res("ButtonEdgeLight"), Sheet.Res("ButtonEdgeDark"));
            tile.Edge.IsVisible = false;
            tile.Opacity = .7;
        } else {
            bool surface = solved || current;
            tile.Face.SetAppThemeColor(Border.BackgroundColorProperty,
                Sheet.Res(surface ? "SurfaceLight" : "SecondaryButtonLight"), Sheet.Res(surface ? "SurfaceDark" : "SecondaryButtonDark"));
            tile.Face.SetAppThemeColor(Border.StrokeProperty, Sheet.Res("HairlineLight"), Sheet.Res("HairlineDark"));
            tile.Edge.SetAppThemeColor(Border.BackgroundColorProperty, Sheet.Res("HairlineLight"), Sheet.Res("HairlineDark"));
        }
        if (selected) {
            tile.Face.StrokeThickness = 2.5;
            tile.Face.StrokeDashArray = null;
            tile.Face.SetAppThemeColor(Border.StrokeProperty, Sheet.Res("GoalLight"), Sheet.Res("GoalDark"));
        }
        if (current && unlocked && !solved && !AppSettings.MotionReduced) {
            AddPulse(tile);
        }
        int at = index;
        tile.Activated += (_, _) => {
            if (!Progress.IsUnlocked(_pack.Id, at)) {
                SemanticScreenReader.Default.Announce(AppLanguages.Levels_LockedAnnounce);
                return;
            }
            _selected = at;
            Refresh();
        };
        return tile;
    }

    // hkPulse from the handoff: a goal-red ring behind the tile grows to 6 px past its edge while it fades
    // from 45% to nothing, then shrinks back, every 2 s. The tile's face covers the ring's middle.
    private void AddPulse(PieceButton tile) {
        var ring = new Border {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 16 },
            InputTransparent = true,
            Opacity = 0,
        };
        ring.SetAppThemeColor(Border.BackgroundColorProperty, Sheet.Res("GoalLight"), Sheet.Res("GoalDark"));
        AutomationProperties.SetIsInAccessibleTree(ring, false);
        tile.Children.Insert(0, ring);
        tile.ZIndex = 1; // the ring draws over the neighbouring tiles
        _ring = ring;
        ResumePulse();
    }

    // The ring and the pending stars pulse only while the page is shown.
    private void ResumePulse() {
        SkeletonClock.Unlisten(_pulseStars);
        if (_pendingStars.Count > 0) {
            SkeletonClock.Listen(_pulseStars);
        }
        if (_ring == null || _pulse == _ring) {
            return;
        }
        var ring = _ring;
        _pulse = ring;
        var pulse = new Microsoft.Maui.Controls.Animation {
            { 0, .5, new Microsoft.Maui.Controls.Animation(v => SetPulse(ring, v), 0, 1, HakobuEasing.EaseInOut) },
            { .5, 1, new Microsoft.Maui.Controls.Animation(v => SetPulse(ring, v), 1, 0, HakobuEasing.EaseInOut) },
        };
        pulse.Commit(ring, "pulse", 16, HakobuDurations.TilePulse, Easing.Linear, repeat: () => _pulse == ring);
    }

    private static void SetPulse(Border ring, double v) {
        if (ring.Width <= 0 || ring.Height <= 0) {
            return;
        }
        double spread = HakobuDurations.TilePulseSpread * v;
        ring.ScaleX = 1 + spread * 2 / ring.Width;
        ring.ScaleY = 1 + spread * 2 / ring.Height;
        ring.Opacity = .45 * (1 - v);
    }

    private void PausePulse() {
        if (_pulse != null) {
            _pulse.AbortAnimation("pulse");
            _pulse = null;
        }
        SkeletonClock.Unlisten(_pulseStars);
    }

    private void StopPulse() {
        PausePulse();
        _ring = null;
        _pendingStars.Clear();
    }

    // The grid's empty tiles, cell by cell as LevelGrid lays them out, with a block for the number.
    private void DrawGrid(SkeletonPainter p, SKRect r) {
        var pad = LevelGrid.Padding;
        float w = (r.Width - (float)(pad.Left + pad.Right) - ColumnGap * (Columns - 1)) / Columns;
        for (int i = 0; i < _pack.Levels.Count; i++) {
            float x = r.Left + (float)pad.Left + i % Columns * (w + ColumnGap);
            float y = r.Top + (float)pad.Top + i / Columns * (RowHeight + RowGap);
            p.Card(new SKRect(x, y, x + w, y + TileHeight), 16);
            float cx = x + w / 2, cy = y + TileHeight / 2;
            p.Block(new SKRect(cx - 9, cy - 7, cx + 9, cy + 7), 5);
        }
    }

    // The card for the selected level.
    private void UpdateDetail() {
        int i = _selected;
        DetailTitle.Text = string.Format(AppLanguages.Play_LevelFormat, i + 1);
        var saved = Progress.Saved(_pack.Id);
        bool inProgress = saved != null && saved.Index == i && saved.Moves.Length > 0;
        var best = Progress.Best(_pack.Id, i);
        int moves = inProgress ? CountMoves(saved!.Moves) : 0;
        DetailStatus.Text = inProgress ? string.Format(AppLanguages.Levels_InProgressFormat, Counts.Moves(moves))
            : best != null ? AppLanguages.Levels_StatusSolved
            : AppLanguages.Levels_StatusNotSolved;
        BestValue.Text = best != null ? $"{Counts.Moves(best.Moves)} · {Counts.Pushes(best.Pushes)}" : "—";
        FewestValue.Text = Progress.FewestPushes(_pack.Id, i) is int fewest
            ? Counts.Pushes(fewest)
            : (_filling ? "…" : "—");

        // Reverse mode: only for a solved level (never an unsolved one, so never today's unsolved daily puzzle).
        bool reverse = Progress.CanReverse(_pack, i);
        UpdateReverseRow(i, reverse);

        string label = inProgress ? AppLanguages.Pause_Resume : best != null ? AppLanguages.Common_Replay : AppLanguages.Common_Play;
        string key = $"{i},{label},{reverse},{TextScale.Large}";
        if (_buttonKey == key && PlayHost.Content != null) {
            return;
        }
        _buttonKey = key;
        var button = Sheet.PrimaryButton(label, "ic_play", () => Navigation.PushAsync(PageCache.PlayFor(_pack, i, Navigation, fresh: !inProgress)));
        button.Description = $"{label}, {string.Format(AppLanguages.Play_LevelFormat, i + 1)}";
        if (!reverse) {
            PlayHost.Content = button;
        } else {
            // Reverse: the secondary button beside the normal one (under it with large text). It resumes a saved
            // reverse game of this level.
            var reverseButton = ReverseButton(() => {
                bool resume = Progress.ReverseSaved(_pack.Id) is { } saved && saved.Index == i && saved.Moves.Length > 0;
                return Navigation.PushAsync(PageCache.PlayFor(_pack, i, Navigation, fresh: !resume, reverse: true));
            });
            reverseButton.Description = $"{AppLanguages.Reverse_PlayButtonA11y}, {string.Format(AppLanguages.Play_LevelFormat, i + 1)}";
            var row = new Grid { ColumnSpacing = 10, RowSpacing = 10 };
            if (TextScale.Large) {
                row.RowDefinitions = [new(GridLength.Auto), new(GridLength.Auto)];
                row.Add(button, 0, 0);
                row.Add(reverseButton, 0, 1);
            } else {
                row.ColumnDefinitions = [new(new GridLength(4, GridUnitType.Star)), new(new GridLength(3, GridUnitType.Star))];
                row.Add(button, 0, 0);
                row.Add(reverseButton, 1, 0);
            }
            PlayHost.Content = row;
        }
        Art.Redraw(DetailHost);
    }

    // The secondary Reverse button (56 pt, as the primary one).
    private static PieceButton ReverseButton(Func<Task> action) {
        var icon = new SvgIcon { Source = "ic_reverse", VerticalOptions = LayoutOptions.Center };
        Sheet.Themed(icon, SvgIcon.ColorProperty, "SecondaryButtonIcon");
        var label = new Label {
            Text = AppLanguages.Reverse_PlayButton,
            FontFamily = "RoundedExtraBold",
            FontSize = 18,
            VerticalOptions = LayoutOptions.Center,
            LineBreakMode = LineBreakMode.TailTruncation,
        }.Capped(1.3);
        Sheet.Themed(label, Label.TextColorProperty, "SecondaryButtonIcon");
        var content = new HorizontalStackLayout { Spacing = 8, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center, Children = { icon, label } };
        var button = new PieceButton(content, 20, 4) { HeightRequest = 56 };
        Sheet.StyleSecondary(button);
        button.Activated += async (_, _) => await action();
        return button;
    }

    // The dashed Reverse row: the best pulls with the reverse stars, or "Not played yet".
    private void UpdateReverseRow(int index, bool shown) {
        ReverseRow.IsVisible = shown;
        if (!shown) {
            return;
        }
        var best = Progress.ReverseBest(_pack.Id, index);
        ReverseStars.Children.Clear();
        if (best == null) {
            ReverseValue.Text = AppLanguages.Reverse_RowNone;
            ReverseValue.FontFamily = "Atkinson";
            SemanticProperties.SetDescription(ReverseRow, AppLanguages.Reverse_RowNoneA11y);
            return;
        }
        int stars = Progress.ReverseStars(_pack, index);
        ReverseValue.Text = Counts.Pulls(best.Pushes);
        ReverseValue.FontFamily = "AtkinsonBold";
        for (int s = 0; s < GameRules.StarsForFewestPushes; s++) {
            bool filled = s < stars;
            var star = new SvgIcon { Source = "ic_star", WidthRequest = 12, HeightRequest = 12, Opacity = filled ? 1 : .3 };
            Sheet.Themed(star, SvgIcon.ColorProperty, filled ? "Goal" : "TextMuted");
            ReverseStars.Children.Add(star);
        }
        SemanticProperties.SetDescription(ReverseRow, string.Format(AppLanguages.Reverse_RowA11yFormat, Counts.Pulls(best.Pushes), stars, GameRules.StarsForFewestPushes));
    }

    // The Reverse row's stars stamp in (450 ms), one after the other; with reduce motion they fade in.
    private void StampReverseStars() {
        int n = 0;
        foreach (var star in ReverseStars.Children.OfType<VisualElement>()) {
            double opacity = star.Opacity;
            star.Opacity = 0;
            if (AppSettings.MotionReduced) {
                _ = star.FadeToAsync(opacity, HakobuDurations.ReducedMotionFade);
                continue;
            }
            star.Scale = 1.6;
            uint delay = (uint)(120 * n++);
            Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(delay), () => {
                _ = star.FadeToAsync(opacity, 150);
                _ = star.ScaleToAsync(1, HakobuDurations.ReverseStarStamp, HakobuEasing.Settle);
            });
        }
    }

    // Moves in a saved LURD string (every letter is one move).
    private static int CountMoves(string lurd) => lurd.Count(char.IsLetter);
}
