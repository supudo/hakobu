namespace Hakobu.Screens;

using System.Globalization;
using Microsoft.Maui.Controls.Shapes;

// The Daily puzzle screen (Daily.dc.html; feature-ideas.md ideas 5 and 6): the gentle streak, today's level with its
// board in the pack's theme, and a month calendar of the days the app knows about. The pick is Hakobu.Core/DailyPick
// through Services/DailyPuzzle, the streak and the calendar Hakobu.Core/DailyStreak. Reached from Home's first tile;
// hakobu://daily still opens today's level directly.
// There is no server, so the design's "1,204 players solved it" is the pack and the level instead. The page is kept
// for later visits (PageCache) and refreshed each time it appears.
public partial class Daily : ContentPage, PageCache.IReopenable {
    private const double CellHeight = 40;

    private readonly PieceButton _previous;
    private readonly PieceButton _next;
    private DailyResult? _daily;
    private DailyHistory _history = new();
    private DateOnly _month;            // the month shown, its 1st
    private DateOnly _shownToday;       // the today the month was chosen for
    private string _cardKey = "";

    public Daily() {
        InitializeComponent();
        TitleLabel.Text = AppLanguages.Daily_Title;
        TodayCaption.Text = AppLanguages.Daily_Today.ToUpperInvariant();
        BackHost.Content = Sheet.IconButton("ic_back", AppLanguages.Common_Back, () => Navigation.PopAsync());
        Board.ReduceMotion = true;   // a still picture: no idle breathing
        Board.SwipeEnabled = false;
        Board.Inset = new Thickness(0);
        if (TextScale.Large) {
            // Large text: the date gets the card's whole width, under the board.
            Grid.SetRow(TodayText, 1);
            Grid.SetColumn(TodayText, 0);
            Grid.SetColumnSpan(TodayText, 2);
            TodayRow.RowSpacing = 12;
            BoardFrame.HorizontalOptions = LayoutOptions.Start;
        }

        _previous = MonthButton("ic_back", AppLanguages.Daily_PreviousMonth, -1);
        _next = MonthButton("ic_chev", AppLanguages.Daily_NextMonth, 1);
        PreviousHost.Content = _previous;
        NextHost.Content = _next;
        BuildLegend();

        for (int c = 0; c < 7; c++) {
            DayGrid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        }
    }

    protected override async void OnAppearing() {
        base.OnAppearing();
        DailyPuzzle.Changed += OnChanged;
        if (Application.Current != null) {
            Application.Current.RequestedThemeChanged += OnThemeChanged;
        }
        await RefreshAsync();
    }

    protected override void OnDisappearing() {
        base.OnDisappearing();
        DailyPuzzle.Changed -= OnChanged;
        if (Application.Current != null) {
            Application.Current.RequestedThemeChanged -= OnThemeChanged;
        }
    }

    public void Reopen() {
        _shownToday = default;   // back to today's month
        _ = Sheet.CloseAsync();
        _ = Scroller.ScrollToAsync(0, 0, false);
    }

    protected override bool OnBackButtonPressed() {
        if (Sheet.IsVisible) {
            _ = Sheet.CloseAsync();
            return true;
        }
        return base.OnBackButtonPressed();
    }

    private void OnChanged() => MainThread.BeginInvokeOnMainThread(() => _ = RefreshAsync());

    private void OnThemeChanged(object? sender, AppThemeChangedEventArgs e) {
        _cardKey = "";
        _ = RefreshAsync();
    }

    private async Task RefreshAsync() {
        _daily = await DailyPuzzle.GetAsync();
        _history = DailyPuzzle.History();
        if (_shownToday != _daily.Today) {
            _shownToday = _daily.Today;
            _month = new DateOnly(_daily.Today.Year, _daily.Today.Month, 1);
        }
        UpdateBanner();
        await UpdateCardAsync();
        UpdateCalendar();
    }

    // ---------------------------------------------------------------------
    // The streak banner
    // ---------------------------------------------------------------------

    // "6-day streak" / "Best 14 · play today to keep it". With no streak, a calm invitation: never "streak lost".
    // With no puzzle left, only the best streak.
    private void UpdateBanner() {
        var summary = DailyStreak.Summary(_history, _daily!.Today);
        StreakTitle.Text = summary.Current > 0 ? string.Format(AppLanguages.Daily_StreakFormat, summary.Current) : AppLanguages.Daily_NoStreak;
        string? line = summary.SolvedToday ? AppLanguages.Daily_DoneToday
            : _daily.NothingLeft ? null
            : summary.Current > 0 ? AppLanguages.Daily_KeepIt
            : AppLanguages.Daily_StartOne;
        string? best = summary.Best > 0 ? string.Format(AppLanguages.Daily_BestFormat, summary.Best) : null;
        string text = best != null && line != null ? string.Format(AppLanguages.Daily_PartsFormat, best, line) : best ?? line ?? "";
        StreakLine.Text = Capitalize(text);
        StreakLine.IsVisible = text.Length > 0;
        SemanticProperties.SetDescription(Banner, $"{StreakTitle.Text}. {StreakLine.Text}");
    }

    // ---------------------------------------------------------------------
    // Today's card
    // ---------------------------------------------------------------------

    private async Task UpdateCardAsync() {
        var daily = _daily!;
        TodayTitle.Text = Capitalize(daily.Today.ToString(AppLanguages.Daily_DateFormat, CultureInfo.CurrentCulture));
        if (daily.Pick is not { } pick) {
            ShowNothingLeft(daily.OwnsEveryPack);
            return;
        }
        var info = PackCatalog.All.FirstOrDefault(p => p.Id == pick.Pack);
        var pack = info == null ? null : await LevelLibrary.GetAsync(info);
        if (pack == null || pick.Index >= pack.Levels.Count) {
            ShowNothingLeft(daily.OwnsEveryPack);
            return;
        }
        int stars = daily.PickSolved ? Progress.Stars(pack.Id, pick.Index) : 0;
        string key = $"{pick}|{daily.PickSolved}|{stars}|{pack.Theme.Id}|{Application.Current?.RequestedTheme}";
        if (key == _cardKey) {
            return;
        }
        _cardKey = key;

        var level = pack.Levels[pick.Index];
        TodayDetail.FormattedText = null;
        TodayDetail.Text = $"{string.Format(AppLanguages.Daily_PartsFormat, Counts.Boxes(level.BoxCount), PackCatalog.DifficultyName(pack.Info.Difficulty))}\n"
            + string.Format(AppLanguages.Daily_LevelFormat, pack.Name, pick.Index + 1);

        // The board in the pack's theme (a free pack's follows the board style setting); solved, when it is.
        var theme = pack.Theme;
        await Art.LoadAsync(theme.Id);
        Board.Theme = theme;
        BoardFrame.SetAppThemeColor(VisualElement.BackgroundColorProperty, theme.Light.Background, theme.Dark.Background);
        var game = new GameState(level);
        if (daily.PickSolved && !string.IsNullOrEmpty(level.Solution)) {
            game.Replay(level.Solution);
        }
        Board.IsVisible = true;
        DoneMascot.IsVisible = false;
        Board.Load(game);
        Board.InvalidateSurface();

        ActionHost.IsVisible = true;
        if (daily.PickSolved) {
            ActionHost.Content = SolvedState(stars, () => OpenAsync(pick));
        } else {
            var play = Sheet.PrimaryButton(AppLanguages.Daily_Play, "ic_play", () => OpenAsync(pick));
            play.Description = $"{AppLanguages.Daily_Play}, {pack.Name}, {string.Format(AppLanguages.Play_LevelFormat, pick.Index + 1)}";
            ActionHost.Content = play;
        }
    }

    // No open level left unsolved: the widget's "Every level solved" (with the Store) or "Well done".
    private void ShowNothingLeft(bool ownsEveryPack) {
        string key = $"none|{ownsEveryPack}|{Application.Current?.RequestedTheme}";
        if (key == _cardKey) {
            return;
        }
        _cardKey = key;
        Board.IsVisible = false;
        DoneMascot.IsVisible = true;
        bool dark = Application.Current?.RequestedTheme == AppTheme.Dark;
        DoneMascot.Source = dark ? "mascot_idle_down_dark" : "mascot_idle_down_light";
        BoardFrame.SetAppThemeColor(VisualElement.BackgroundColorProperty, Sheet.Res("BackgroundLight"), Sheet.Res("BackgroundDark"));
        // The state's title in bold, then its line.
        var title = new Span { Text = (ownsEveryPack ? AppLanguages.Daily_WellDoneTitle : AppLanguages.Daily_AllSolvedTitle) + "\n", FontFamily = "AtkinsonBold" };
        Sheet.Themed(title, Span.TextColorProperty, "Text");
        TodayDetail.FormattedText = new FormattedString {
            Spans = { title, new Span { Text = ownsEveryPack ? AppLanguages.Daily_WellDoneText : AppLanguages.Daily_AllSolvedText } },
        };
        ActionHost.Content = ownsEveryPack
            ? null
            : Sheet.PrimaryButton(AppLanguages.Home_Store, "ic_bag", () => Navigation.PushAsync(PageCache.StorePage(Navigation)));
        ActionHost.IsVisible = !ownsEveryPack;
    }

    // Two stars (filled as earned), "Solved · next puzzle tomorrow", and a quiet button to play it again.
    private static View SolvedState(int stars, Func<Task> replay) {
        // Stars, then the line, which wraps with large text.
        var row = new Grid { ColumnSpacing = 10, Padding = new Thickness(4, 0), ColumnDefinitions = new ColumnDefinitionCollection(new(GridLength.Auto), new(GridLength.Star)) };
        var starRow = new HorizontalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center };
        for (int s = 0; s < GameRules.StarsForFewestPushes; s++) {
            bool filled = s < stars;
            // An empty star is the muted text colour, faded: SvgIcon tints without the colour's alpha (so not Track).
            var star = new SvgIcon { Source = "ic_star", WidthRequest = 20, HeightRequest = 20, Opacity = filled ? 1 : .3 };
            Sheet.Themed(star, SvgIcon.ColorProperty, filled ? "Goal" : "TextMuted");
            starRow.Children.Add(star);
        }
        row.Add(starRow, 0);
        var text = new Label { Text = AppLanguages.Daily_SolvedLine, FontFamily = "AtkinsonBold", FontSize = 15, VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.WordWrap };
        Sheet.Themed(text, Label.TextColorProperty, "Text");
        row.Add(text, 1);
        SemanticProperties.SetDescription(row, string.Format(AppLanguages.Daily_StarsA11yFormat, stars));

        var glyph = new SvgIcon { Source = "ic_restart", VerticalOptions = LayoutOptions.Center };
        Sheet.Themed(glyph, SvgIcon.ColorProperty, "SecondaryButtonIcon");
        var label = new Label { Text = AppLanguages.Daily_PlayAgain, FontFamily = "RoundedExtraBold", FontSize = 17, VerticalOptions = LayoutOptions.Center };
        Sheet.Themed(label, Label.TextColorProperty, "Text");
        var content = new HorizontalStackLayout { Spacing = 10, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        content.Children.Add(glyph);
        content.Children.Add(label);
        var button = new PieceButton(content, 20, 3) { HeightRequest = 52, Description = AppLanguages.Daily_PlayAgain };
        Sheet.StyleSecondary(button);
        button.Activated += async (_, _) => await replay();

        return new VerticalStackLayout { Spacing = 12, Children = { row, button } };
    }

    // A day's level, as a normal level (it doesn't change the streak): Play over this page. A pack no longer owned
    // opens its Store offer; a locked level (not expected: unlocks only grow) its level select.
    private async Task OpenAsync(LevelRef level) {
        var info = PackCatalog.All.FirstOrDefault(p => p.Id == level.Pack);
        if (info == null) {
            return;
        }
        var pack = await LevelLibrary.GetAsync(info);
        if (level.Index >= pack.Levels.Count) {
            return;
        }
        if (!Purchases.Owns(info)) {
            var store = PageCache.StorePage(Navigation);
            store.Offer(pack.Id);
            await Navigation.PushAsync(store);
            return;
        }
        if (!Progress.IsUnlocked(pack.Id, level.Index)) {
            var levels = PageCache.LevelsFor(pack, Navigation);
            levels.ExplainLocked(level.Index);
            await Navigation.PushAsync(levels);
            return;
        }
        await Navigation.PushAsync(PageCache.PlayFor(pack, level.Index, Navigation));
    }

    // ---------------------------------------------------------------------
    // The calendar
    // ---------------------------------------------------------------------

    private PieceButton MonthButton(string icon, string description, int step) {
        var glyph = new SvgIcon { Source = icon, WidthRequest = 18, HeightRequest = 18, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        Sheet.Themed(glyph, SvgIcon.ColorProperty, "SecondaryButtonIcon");
        var button = new PieceButton(glyph, 14, 0) { WidthRequest = 44, HeightRequest = 44, Description = description };
        button.Face.StrokeThickness = 0;
        Sheet.Themed(button.Face, Border.BackgroundColorProperty, "SurfaceInset");
        button.Edge.BackgroundColor = Colors.Transparent;
        button.Activated += (_, _) => {
            _month = _month.AddMonths(step);
            UpdateCalendar();
        };
        return button;
    }

    private void UpdateCalendar() {
        var daily = _daily!;
        var (first, last) = DailyCalendar.Range(_history, daily.Today);
        if (_month < first) {
            _month = first;
        } else if (_month > last) {
            _month = last;
        }
        _previous.IsEnabled = _month > first;
        _next.IsEnabled = _month < last;
        string month = Capitalize(_month.ToString(AppLanguages.Daily_MonthFormat, CultureInfo.CurrentCulture));
        MonthTitle.Text = month;
        SemanticProperties.SetDescription(DayGrid, month);

        var days = DailyCalendar.Month(_history, _month.Year, _month.Month, daily.Today, daily.Pick);
        // Monday first, as designed. Column of a date: 0 Monday … 6 Sunday.
        int offset = ((int)_month.DayOfWeek + 6) % 7;
        int rows = (offset + days.Count + 6) / 7;
        DayGrid.Children.Clear();
        DayGrid.RowDefinitions.Clear();
        DayGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (int r = 0; r < rows; r++) {
            DayGrid.RowDefinitions.Add(new RowDefinition(CellHeight));
        }
        var names = CultureInfo.CurrentCulture.DateTimeFormat.ShortestDayNames;
        for (int c = 0; c < 7; c++) {
            var name = new Label {
                Text = names[(c + 1) % 7][..1].ToUpper(CultureInfo.CurrentCulture),
                FontFamily = "AtkinsonBold",
                FontSize = 11,
                HorizontalTextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 0, 0, 2),
            };
            Sheet.Themed(name, Label.TextColorProperty, "TextMuted");
            AutomationProperties.SetIsInAccessibleTree(name, false);
            DayGrid.Add(name, c, 0);
        }
        for (int i = 0; i < days.Count; i++) {
            int cell = offset + i;
            DayGrid.Add(DayCell(days[i]), cell % 7, 1 + cell / 7);
        }
    }

    // A day: filled (solved), filled with a ring (fewest pushes), dashed (missed), outlined (today), or a plain number.
    private View DayCell(CalendarDay day) {
        const double Size = 34;
        var number = new Label {
            Text = day.Date.Day.ToString(CultureInfo.CurrentCulture),
            FontFamily = day.Mark is DayMark.Plain or DayMark.Future ? "Atkinson" : "AtkinsonBold",
            FontSize = 14,
            HorizontalTextAlignment = TextAlignment.Center,
            VerticalTextAlignment = TextAlignment.Center,
        };
        var circle = new Border {
            StrokeShape = new Ellipse(),
            StrokeThickness = 0,
            WidthRequest = Size,
            HeightRequest = Size,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            Content = number,
            BackgroundColor = Colors.Transparent,
        };
        View view = circle;
        switch (day.Mark) {
            case DayMark.Solved:
            case DayMark.Fewest:
                Sheet.Themed(circle, Border.BackgroundColorProperty, "Goal");
                number.TextColor = Colors.White;
                if (day.Mark == DayMark.Fewest) {
                    // The ring: 2 pt of the card's colour, then 1.5 pt of the goal colour.
                    var ring = new Border {
                        StrokeShape = new Ellipse(),
                        StrokeThickness = 1.5,
                        Padding = 2,
                        HorizontalOptions = LayoutOptions.Center,
                        VerticalOptions = LayoutOptions.Center,
                        BackgroundColor = Colors.Transparent,
                        Content = circle,
                    };
                    Sheet.Themed(ring, Border.StrokeProperty, "Goal");
                    view = ring;
                }
                break;
            case DayMark.Missed:
                circle.StrokeThickness = 1.5;
                circle.StrokeDashArray = [2, 2];
                Sheet.Themed(circle, Border.StrokeProperty, "TextMuted");
                Sheet.Themed(number, Label.TextColorProperty, "TextMuted");
                break;
            case DayMark.Today:
                circle.StrokeThickness = 2.5;
                Sheet.Themed(circle, Border.StrokeProperty, "Text");
                Sheet.Themed(number, Label.TextColorProperty, "Text");
                break;
            default:
                Sheet.Themed(number, Label.TextColorProperty, "TextMuted");
                break;
        }

        string date = day.Date.ToString(AppLanguages.Daily_DayA11yDateFormat, CultureInfo.CurrentCulture);
        string description = day.Mark switch {
            DayMark.Solved => string.Format(AppLanguages.Daily_DaySolvedFormat, date),
            DayMark.Fewest => string.Format(AppLanguages.Daily_DayFewestFormat, date),
            DayMark.Missed => string.Format(AppLanguages.Daily_DayMissedFormat, date),
            DayMark.Today => string.Format(AppLanguages.Daily_DayTodayFormat, date),
            _ => date,
        };
        var host = new Grid { HeightRequest = CellHeight, Children = { view } };
        SemanticProperties.SetDescription(host, description);
        // Past days with a level and today open that level.
        if (day.Level is { } level && day.Mark != DayMark.Future) {
            SemanticProperties.SetHint(host, AppLanguages.Daily_DayOpenHint);
            var tap = new TapGestureRecognizer();
            tap.Tapped += async (_, _) => await OpenAsync(level);
            host.GestureRecognizers.Add(tap);
        }
        return host;
    }

    private void BuildLegend() {
        Legend.Children.Add(LegendItem(DayMark.Solved, AppLanguages.Daily_LegendSolved));
        Legend.Children.Add(LegendItem(DayMark.Fewest, AppLanguages.Daily_LegendFewest));
        Legend.Children.Add(LegendItem(DayMark.Missed, AppLanguages.Daily_LegendMissed));
    }

    private static View LegendItem(DayMark mark, string text) {
        var dot = new Border { StrokeShape = new Ellipse(), StrokeThickness = 0, WidthRequest = 14, HeightRequest = 14, VerticalOptions = LayoutOptions.Center };
        View swatch = dot;
        if (mark == DayMark.Missed) {
            dot.WidthRequest = dot.HeightRequest = 12;
            dot.StrokeThickness = 1.5;
            dot.StrokeDashArray = [2, 1.5];
            dot.BackgroundColor = Colors.Transparent;
            Sheet.Themed(dot, Border.StrokeProperty, "TextMuted");
        } else {
            Sheet.Themed(dot, Border.BackgroundColorProperty, "Goal");
            if (mark == DayMark.Fewest) {
                var ring = new Border { StrokeShape = new Ellipse(), StrokeThickness = 1.5, Padding = 2, BackgroundColor = Colors.Transparent, VerticalOptions = LayoutOptions.Center, Content = dot };
                Sheet.Themed(ring, Border.StrokeProperty, "Goal");
                swatch = ring;
            }
        }
        var label = new Label { Text = text, FontFamily = "Atkinson", FontSize = 12, VerticalOptions = LayoutOptions.Center };
        Sheet.Themed(label, Label.TextColorProperty, "TextMuted");
        return new HorizontalStackLayout { Spacing = 5, Children = { swatch, label } };
    }

    private static string Capitalize(string text) =>
        text.Length == 0 ? text : char.ToUpper(text[0], CultureInfo.CurrentCulture) + text[1..];
}
