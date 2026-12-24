namespace Hakobu.Screens;

using System.Globalization;
using Hakobu.Theming;
using Microsoft.Maui.Controls.Shapes;

// The Statistics screen (design/handoff screens/html/statistics, screen 14; feature-ideas.md idea 24), opened from
// Home's header: the player's own totals and records. It only reads data kept on the phone (Progress, the counters in
// AchievementBook, the daily puzzle history); nothing is sent anywhere, and there is no hints count.
// Eight cards in two columns (one from 1.3 text), each row as tall as its taller card: levels solved, fewest pushes,
// daily puzzle, streak, total moves, time played, days played, undos. A new player sees one calm card in their place.
// Then a completion row for each free or owned pack, in its accent colour, and the privacy footer. The numbers come
// from Hakobu.Core/StatsSummary; this page only formats them. Kept by PageCache: later visits update the numbers in
// place and rebuild only when the shape changes (the new player's card, the packs, the theme).
// Gathering the numbers for 960 levels (about what 12 packs have) took about 380 ms on the first visit on the Galaxy
// A51 (Release, 2026-12-23; about 120 ms on later visits), over the design's 300 ms, so the first visit pushes the page
// with a skeleton of the cards and the pack rows, shown only if the numbers take longer than 150 ms, and builds once
// the page is in (documentation/skeleton-loading.md).
public partial class Stats : ContentPage, PageCache.IReopenable {
    private const double CardRadius = 18;
    private const double Gap = 10;
    private const double Cap = 1.3;   // every text size grows with the system text, up to 1.3

    private readonly StatCard[] _cards = new StatCard[8];
    private readonly Dictionary<string, PackRow> _rows = [];
    private string _shape = "";
    private bool _built;

    public Stats() {
        InitializeComponent();
        TitleLabel.Text = AppLanguages.Stats_Title;
        BackHost.Content = Sheet.IconButton("ic_back", AppLanguages.Common_Back, () => Navigation.PopAsync());
        ListSkeleton.Draw(Scroller, DrawList);
    }

    protected override async void OnAppearing() {
        base.OnAppearing();
        if (Application.Current != null) {
            Application.Current.RequestedThemeChanged += OnThemeChanged;
        }
        if (!_built) {
            // Built once the page is in (OnNavigatedTo), so the push starts at once.
            ListSkeleton.Begin();
            return;
        }
        await RefreshAsync();
    }

    protected override async void OnNavigatedTo(NavigatedToEventArgs args) {
        base.OnNavigatedTo(args);
        if (!_built) {
            _built = true;
            await RefreshAsync();
            ListSkeleton.End();
        }
    }

    protected override void OnDisappearing() {
        base.OnDisappearing();
        if (Application.Current != null) {
            Application.Current.RequestedThemeChanged -= OnThemeChanged;
        }
    }

    public void Reopen() => _ = Scroller.ScrollToAsync(0, 0, false);

    private void OnThemeChanged(object? sender, AppThemeChangedEventArgs e) => _ = RefreshAsync();

    private async Task RefreshAsync() {
        // Play's counts kept in memory are written first, so the screen and the stored values agree.
        AchievementBook.Flush();
        var summary = await GatherAsync();
        string shape = $"{summary.IsNew}|{string.Join(",", summary.Packs.Select(p => p.Id))}|{Application.Current?.RequestedTheme}|{AppSettings.BoardStyle}|{TextScale.Large}";
        if (shape != _shape) {
            _shape = shape;
            Build(summary);
        }
        Update(summary);
    }

    // The inputs: per-pack counts read every level's Preferences, so they are counted off the UI thread.
    private static async Task<StatsSummary> GatherAsync() {
        var packs = await LevelLibrary.GetAllAsync();
        var owned = packs.Select(p => Purchases.Owns(p.Info)).ToArray();
        var counters = AchievementBook.Counters();
        var history = DailyPuzzle.History();
        var today = DailyPuzzle.Today;
        var inputs = await Task.Run(() => packs.Select((p, i) => Count(p, owned[i])).ToList());
        // Reverse mode: levels of the owned packs solved in reverse (only the quiet line on Levels solved).
        int reverse = await Task.Run(() => packs.Where((p, i) => owned[i]).Sum(Progress.ReverseSolvedCount));
        return StatsSummary.Make(inputs, counters, history, today, reverse);
    }

    private static StatsPackInput Count(LevelPack pack, bool owned) {
        int solved = 0, stars = 0, fewest = 0;
        if (owned) {
            for (int i = 0; i < pack.Levels.Count; i++) {
                int s = Progress.Stars(pack.Id, i);
                if (s > 0) {
                    solved++;
                    stars += s;
                }
                if (s >= GameRules.StarsForFewestPushes) {
                    fewest++;
                }
            }
        }
        return new StatsPackInput(pack.Id, owned, pack.Levels.Count, solved, stars, fewest);
    }

    // ---------------------------------------------------------------------
    // Building (when the shape changes)
    // ---------------------------------------------------------------------

    private void Build(StatsSummary summary) {
        List.Children.Clear();
        _rows.Clear();
        if (summary.IsNew) {
            List.Children.Add(EmptyCard());
        } else {
            List.Children.Add(CardGrid());
        }
        List.Children.Add(SectionTitle(AppLanguages.Stats_PackCompletion));
        List.Children.Add(PackList(summary.Packs));
        List.Children.Add(Footer());
        Art.Redraw(List);
    }

    // The eight cards: two columns, each row as tall as its taller card; one column from 1.3 text.
    private View CardGrid() {
        int columns = TextScale.Large ? 1 : 2;
        int rows = _cards.Length / columns;
        var grid = new Grid {
            ColumnSpacing = Gap,
            RowSpacing = Gap - 3,   // the cards' 3 pt edge is part of the gap
            ColumnDefinitions = new ColumnDefinitionCollection(Enumerable.Range(0, columns).Select(_ => new ColumnDefinition(GridLength.Star)).ToArray()),
            RowDefinitions = new RowDefinitionCollection(Enumerable.Range(0, rows).Select(_ => new RowDefinition(GridLength.Auto)).ToArray()),
        };
        for (int i = 0; i < _cards.Length; i++) {
            _cards[i] = new StatCard();
            grid.Add(_cards[i].View, i % columns, i / columns);
        }
        return grid;
    }

    private static View SectionTitle(string text) {
        var label = new Label {
            Text = text.ToUpperInvariant(),
            FontFamily = "AtkinsonBold",
            FontSize = 13,
            CharacterSpacing = 2.2,
            Margin = new Thickness(4, 10, 4, 0),
        }.Capped(Cap);
        Sheet.Themed(label, Label.TextColorProperty, "TextMuted");
        SemanticProperties.SetHeadingLevel(label, SemanticHeadingLevel.Level2);
        SemanticProperties.SetDescription(label, text);
        return label;
    }

    // One row per free or owned pack, hairlines between them, on one card.
    private View PackList(IReadOnlyList<StatsPack> packs) {
        var stack = new VerticalStackLayout();
        for (int i = 0; i < packs.Count; i++) {
            if (i > 0) {
                var line = new BoxView { HeightRequest = 1 };
                Sheet.Themed(line, BoxView.ColorProperty, "Hairline");
                AutomationProperties.SetIsInAccessibleTree(line, false);
                stack.Children.Add(line);
            }
            var row = new PackRow(PackCatalog.Get(packs[i].Id));
            _rows[packs[i].Id] = row;
            stack.Children.Add(row.View);
        }
        return Surface(stack, new Thickness(14, 4), CardRadius);
    }

    // The lock and "Counted on this phone. Nothing is sent anywhere.", centred.
    private static View Footer() {
        double f = IconScale();
        var lockIcon = new SvgIcon { Source = "ic_lock", WidthRequest = 14 * f, HeightRequest = 14 * f, VerticalOptions = LayoutOptions.Center };
        Sheet.Themed(lockIcon, SvgIcon.ColorProperty, "TextMuted");
        var text = new Label { Text = AppLanguages.Stats_Footer, FontFamily = "Atkinson", FontSize = 12, VerticalOptions = LayoutOptions.Center }.Capped(Cap);
        Sheet.Themed(text, Label.TextColorProperty, "TextMuted");
        var grid = new Grid {
            ColumnDefinitions = new ColumnDefinitionCollection(new(GridLength.Auto), new(GridLength.Star)),
            ColumnSpacing = 6,
            HorizontalOptions = LayoutOptions.Center,
            Margin = new Thickness(0, 4, 0, 0),
        };
        grid.Add(lockIcon, 0);
        grid.Add(text, 1);
        return grid;
    }

    // A new player (nothing solved yet): the mascot, "Nothing counted yet" and how the numbers start.
    private static View EmptyCard() {
        bool dark = Application.Current?.RequestedTheme == AppTheme.Dark;
        var mascot = new SvgIcon {
            Folder = "mascot",
            Tinted = false,
            Source = dark ? "mascot_idle_down_dark" : "mascot_idle_down_light",
            WidthRequest = 72,
            HeightRequest = 72,
            HorizontalOptions = LayoutOptions.Center,
        };
        var title = new Label { Text = AppLanguages.Stats_EmptyTitle, FontFamily = "RoundedExtraBold", FontSize = 20, HorizontalTextAlignment = TextAlignment.Center }.Capped(Cap);
        Sheet.Themed(title, Label.TextColorProperty, "Text");
        var body = new Label {
            Text = AppLanguages.Stats_EmptyBody,
            FontFamily = "Atkinson",
            FontSize = 15,
            MaximumWidthRequest = 260 * IconScale(),
            HorizontalOptions = LayoutOptions.Center,
            HorizontalTextAlignment = TextAlignment.Center,
        }.Capped(Cap);
        Sheet.Themed(body, Label.TextColorProperty, "TextMuted");
        var content = new VerticalStackLayout { Spacing = 10, Children = { mascot, title, body } };
        AutomationProperties.SetIsInAccessibleTree(content, false);
        var card = Surface(content, new Thickness(20, 26, 20, 24), 22);
        SemanticProperties.SetDescription(card, $"{AppLanguages.Stats_EmptyTitle}. {AppLanguages.Stats_EmptyBody}");
        return card;
    }

    // A surface card with its hairline and 3 pt bottom edge (box-shadow: 0 3px 0 var(--line)).
    private static Grid Surface(View content, Thickness padding, double radius) {
        var face = new Border { StrokeThickness = 1, StrokeShape = new RoundRectangle { CornerRadius = radius }, Padding = padding, Content = content };
        Sheet.Themed(face, Border.BackgroundColorProperty, "Surface");
        Sheet.Themed(face, Border.StrokeProperty, "Hairline");
        var edge = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = radius }, TranslationY = 3, InputTransparent = true };
        Sheet.Themed(edge, Border.BackgroundColorProperty, "Hairline");
        AutomationProperties.SetIsInAccessibleTree(edge, false);
        return new Grid { Margin = new Thickness(0, 0, 0, 3), Children = { edge, face } };
    }

    // The skeleton: the list's padding, the eight cards (one column from 1.3 text), the section title and a card of
    // pack rows (a name line and a bar each).
    private static void DrawList(SkeletonPainter p, SKRect r) {
        float scale = (float)IconScale();
        float left = r.Left + 16, right = r.Right - 16, y = r.Top + 8;
        int columns = TextScale.Large ? 1 : 2;
        float gap = (float)Gap, width = (right - left - gap * (columns - 1)) / columns, height = 96 * scale;
        for (int i = 0; i < 8 && y < r.Bottom; i++) {
            float x = left + i % columns * (width + gap);
            p.Card(new SKRect(x, y, x + width, y + height), (float)CardRadius);
            if (i % columns == columns - 1) {
                y += height + gap;
            }
        }
        y += 10;
        float caption = 13 * 1.3f * scale;
        p.Line(new SKRect(left + 4, y, left + 4 + 150, y + caption));
        y += caption + gap;
        float name = 14 * 1.3f * scale, row = 12 + name + 7 + 6 + 7 + 12 * 1.3f * scale + 12;
        int rows = 4;
        p.Card(new SKRect(left, y, right, y + 8 + rows * row), (float)CardRadius);
        for (int i = 0; i < rows; i++) {
            float top = y + 4 + i * row + 12;
            p.Line(new SKRect(left + 14, top, left + 14 + (right - left - 28) * .6f, top + name));
            p.Block(new SKRect(left + 14, top + name + 7, right - 14, top + name + 13), 3);
        }
    }

    // Icons and fixed widths follow the text, up to the same 1.3 cap.
    private static double IconScale() => TextCap.Size(1, Cap);

    // ---------------------------------------------------------------------
    // The numbers (every visit)
    // ---------------------------------------------------------------------

    private void Update(StatsSummary s) {
        if (!s.IsNew && _cards[0] != null) {
            var culture = CultureInfo.CurrentCulture;
            string since = s.Since is { } day ? string.Format(AppLanguages.Stats_SinceFormat, day.ToString(AppLanguages.Stats_SinceDateFormat, culture)) : "";
            string sinceSpoken = s.Since is { } d ? string.Format(AppLanguages.Stats_SinceA11yFormat, d.ToString(AppLanguages.Stats_SinceA11yDateFormat, culture)) : "";

            string of = string.Format(AppLanguages.Stats_OfFormat, N(s.Levels));
            _cards[0].Show(AppLanguages.Stats_LevelsSolved, N(s.Solved), of, spoken: $"{N(s.Solved)} {of}",
                extra: s.ShowReverse ? string.Format(AppLanguages.Reverse_StatsLineFormat, N(s.ReverseSolved)) : null,
                extraSpoken: s.ShowReverse ? string.Format(AppLanguages.Reverse_StatsLineA11yFormat, N(s.ReverseSolved)) : null);
            _cards[1].Show(AppLanguages.Stats_FewestPushes, N(s.Fewest), string.Format(AppLanguages.Stats_FewestShareFormat, s.FewestPercent));
            _cards[2].Show(AppLanguages.Stats_Daily, N(s.DailySolved), string.Format(AppLanguages.Daily_PartsFormat,
                s.DailySolved == 1 ? AppLanguages.Stats_DaySolved : AppLanguages.Stats_DaysSolved,
                string.Format(AppLanguages.Stats_InFewestFormat, N(s.DailyFewest))));
            ShowStreak(_cards[3], s);
            _cards[4].Show(AppLanguages.Stats_TotalMoves, N(s.TotalMoves), PushesText(s.Pushes), since: since, sinceSpoken: sinceSpoken);
            if (s.Hours > 0) {
                _cards[5].Show(AppLanguages.Stats_TimePlayed, string.Format(AppLanguages.Stats_HoursFormat, N(s.Hours)), string.Format(AppLanguages.Stats_MinutesFormat, s.Minutes),
                    since: since, sinceSpoken: sinceSpoken,
                    spoken: $"{string.Format(AppLanguages.Stats_HoursA11yFormat, N(s.Hours))} {string.Format(AppLanguages.Stats_MinutesA11yFormat, s.Minutes)}");
            } else {
                _cards[5].Show(AppLanguages.Stats_TimePlayed, string.Format(AppLanguages.Stats_MinutesFormat, s.Minutes), "",
                    since: since, sinceSpoken: sinceSpoken, spoken: string.Format(AppLanguages.Stats_MinutesA11yFormat, s.Minutes));
            }
            _cards[6].Show(AppLanguages.Stats_DaysPlayed, N(s.DaysPlayed), s.DaysPlayed == 1 ? AppLanguages.Stats_DayWithSolve : AppLanguages.Stats_DaysWithSolve);
            _cards[7].Show(AppLanguages.Stats_Undos, N(s.Undos), s.CleanSolves == 1 ? AppLanguages.Stats_CleanOne : string.Format(AppLanguages.Stats_CleanFormat, N(s.CleanSolves)));
        }
        foreach (var pack in s.Packs) {
            if (_rows.TryGetValue(pack.Id, out var row)) {
                row.Show(pack);
            }
        }
    }

    // Running: "6", "days · best 14". At its longest: "14", "days · your longest so far". None running: "BEST STREAK",
    // "14", "days", "Today's puzzle starts a new one". Never: "0", "days", the Daily screen's invitation. Never "lost".
    private static void ShowStreak(StatCard card, StatsSummary s) {
        int shown = s.StreakShown;
        string days = shown == 1 ? AppLanguages.Stats_Day : AppLanguages.Stats_Days;
        switch (s.StreakKind) {
            case StreakCardKind.Running:
                card.Show(AppLanguages.Stats_Streak, N(shown), string.Format(AppLanguages.Daily_PartsFormat, days, string.Format(AppLanguages.Stats_BestFormat, N(s.StreakBest))));
                break;
            case StreakCardKind.Longest:
                card.Show(AppLanguages.Stats_Streak, N(shown), string.Format(AppLanguages.Daily_PartsFormat, days, AppLanguages.Stats_Longest));
                break;
            case StreakCardKind.BestOnly:
                card.Show(AppLanguages.Stats_BestStreak, N(shown), days, extra: AppLanguages.Stats_NewStreak);
                break;
            default:
                card.Show(AppLanguages.Stats_Streak, N(0), AppLanguages.Stats_Days, extra: Capitalize(AppLanguages.Daily_StartOne));
                break;
        }
    }

    private static string PushesText(long pushes) =>
        pushes == 1 ? AppLanguages.Count_PushOne : string.Format(AppLanguages.Count_PushesFormat, N(pushes));

    private static string N(long n) => n.ToString("N0", CultureInfo.CurrentCulture);

    private static string Capitalize(string text) =>
        text.Length == 0 ? text : char.ToUpper(text[0], CultureInfo.CurrentCulture) + text[1..];

    // ---------------------------------------------------------------------
    // Parts
    // ---------------------------------------------------------------------

    // One card: the caps label, the big number, the small line, an optional second line, and the "since" note pinned
    // to the bottom (so the notes of two cards side by side line up). Read as one item.
    private sealed class StatCard {
        private readonly Label _caption, _number, _sub, _extra, _since;
        private readonly View _sinceRow;
        private readonly Grid _face;

        public StatCard() {
            _caption = new Label { FontFamily = "AtkinsonBold", FontSize = 11, CharacterSpacing = 1.6 }.Capped(Cap);
            Sheet.Themed(_caption, Label.TextColorProperty, "TextMuted");
            _number = new Label { FontFamily = "AtkinsonBold", FontSize = 26, Margin = new Thickness(0, 4, 0, 0) }.Capped(Cap);
            Sheet.Themed(_number, Label.TextColorProperty, "Text");
            _sub = SmallLine();
            _extra = SmallLine();
            double f = IconScale();
            var clock = new SvgIcon { Source = "ic_clock", WidthRequest = 12 * f, HeightRequest = 12 * f, VerticalOptions = LayoutOptions.Center };
            Sheet.Themed(clock, SvgIcon.ColorProperty, "TextMuted");
            _since = new Label { FontFamily = "Atkinson", FontSize = 11, VerticalOptions = LayoutOptions.Center }.Capped(Cap);
            Sheet.Themed(_since, Label.TextColorProperty, "TextMuted");
            var sinceRow = new Grid {
                ColumnDefinitions = new ColumnDefinitionCollection(new(GridLength.Auto), new(GridLength.Star)),
                ColumnSpacing = 5,
                Padding = new Thickness(0, 8, 0, 0),
                Opacity = .85,
            };
            sinceRow.Add(clock, 0);
            sinceRow.Add(_since, 1);
            _sinceRow = sinceRow;

            var content = new Grid {
                RowDefinitions = new RowDefinitionCollection(new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)),
            };
            content.Add(_caption, 0, 0);
            content.Add(_number, 0, 1);
            content.Add(_sub, 0, 2);
            content.Add(_extra, 0, 3);
            content.Add(_sinceRow, 0, 5);
            AutomationProperties.SetIsInAccessibleTree(content, false);
            _face = Surface(content, new Thickness(14), CardRadius);
        }

        public View View => _face;

        // spoken: what a screen reader says for the number and the small line, when the two shown texts don't read well.
        // extraSpoken: what the screen reader says for the extra line, when it differs.
        public void Show(string caption, string number, string sub, string? extra = null, string since = "", string sinceSpoken = "", string? spoken = null,
            string? extraSpoken = null) {
            _caption.Text = caption.ToUpperInvariant();
            _number.Text = number;
            _sub.Text = sub;
            _sub.IsVisible = sub.Length > 0;
            _extra.Text = extra ?? "";
            _extra.IsVisible = !string.IsNullOrEmpty(extra);
            _since.Text = since;
            _sinceRow.IsVisible = since.Length > 0;
            // "Levels solved, 128 of 260", "Undos, 612, 23 solves without undo"
            string value = spoken ?? (sub.Length > 0 ? string.Format(AppLanguages.Stats_CardValueA11yFormat, number, sub) : number);
            string text = string.Format(AppLanguages.Stats_CardA11yFormat, caption, value);
            if (!string.IsNullOrEmpty(extra)) {
                text += $". {extraSpoken ?? extra}";
            }
            if (since.Length > 0) {
                text += $". {sinceSpoken}";
            }
            SemanticProperties.SetDescription(_face, text);
        }

        private static Label SmallLine() {
            var label = new Label { FontFamily = "Atkinson", FontSize = 12 }.Capped(Cap);
            Sheet.Themed(label, Label.TextColorProperty, "TextMuted");
            return label;
        }
    }

    // A pack's completion row: its crate and name, the "Complete" tag once every level is solved, "40/40", the bar in
    // the pack's accent on the track, and the stars ("54 of 80"). Read as one item.
    private sealed class PackRow {
        private readonly PackInfo _info;
        private readonly Label _count, _stars;
        private readonly View _tag;
        private readonly Grid _track;
        private readonly Border _fill;
        private double _share;

        public PackRow(PackInfo info) {
            _info = info;
            var theme = info.Theme;
            double f = IconScale();
            var name = new Label { Text = info.Name, FontFamily = "AtkinsonBold", FontSize = 14, VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.TailTruncation }.Capped(Cap);
            Sheet.Themed(name, Label.TextColorProperty, "Text");
            _count = new Label { FontFamily = "Atkinson", FontSize = 14, VerticalOptions = LayoutOptions.Center }.Capped(Cap);
            Sheet.Themed(_count, Label.TextColorProperty, "TextMuted");
            _tag = Tag(theme, f);

            var top = new Grid {
                ColumnDefinitions = new ColumnDefinitionCollection(new(18 * f), new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto)),
                ColumnSpacing = 10,
            };
            top.Add(PackArt.Crate(theme, 18 * f), 0);
            top.Add(name, 1);
            top.Add(_tag, 2);
            top.Add(_count, 3);

            _track = new Grid { HeightRequest = 6 };
            var back = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 3 } };
            Sheet.Themed(back, Border.BackgroundColorProperty, "Track");
            _fill = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 3 }, HorizontalOptions = LayoutOptions.Start, WidthRequest = 0 };
            _fill.SetAppThemeColor(Border.BackgroundColorProperty, theme.Light.Accent, theme.Dark.Accent);
            _track.Children.Add(back);
            _track.Children.Add(_fill);
            _track.SizeChanged += (_, _) => FitBar();

            var star = new SvgIcon { Source = "ic_star", WidthRequest = 12 * f, HeightRequest = 12 * f, VerticalOptions = LayoutOptions.Center };
            star.SetAppThemeColor(SvgIcon.ColorProperty, theme.Light.Accent, theme.Dark.Accent);
            _stars = new Label { FontFamily = "Atkinson", FontSize = 12, VerticalOptions = LayoutOptions.Center }.Capped(Cap);
            Sheet.Themed(_stars, Label.TextColorProperty, "TextMuted");
            var starRow = new HorizontalStackLayout { Spacing = 5, Children = { star, _stars } };

            var content = new VerticalStackLayout { Spacing = 7, Children = { top, _track, starRow } };
            AutomationProperties.SetIsInAccessibleTree(content, false);
            View = new ContentView { Padding = new Thickness(0, 12), Content = content };
        }

        public View View { get; }

        public void Show(StatsPack pack) {
            _count.Text = string.Format(AppLanguages.Stats_PackCountFormat, N(pack.Solved), N(pack.Levels));
            _stars.Text = string.Format(AppLanguages.Stats_StarsFormat, N(pack.Stars), N(pack.StarsPossible));
            _tag.IsVisible = pack.Complete;
            _share = pack.Share;
            FitBar();
            SemanticProperties.SetDescription(View, string.Format(
                pack.Complete ? AppLanguages.Stats_PackCompleteA11yFormat : AppLanguages.Stats_PackA11yFormat,
                _info.Name, N(pack.Solved), N(pack.Levels), N(pack.Stars), N(pack.StarsPossible)));
        }

        private void FitBar() {
            if (_track.Width > 0) {
                _fill.WidthRequest = _share > 0 ? Math.Max(6, _track.Width * _share) : 0;
            }
        }

        // "✓ Complete" on the accent at 14 %, so a finished pack doesn't rely on colour alone.
        private static View Tag(PackTheme theme, double f) {
            var check = new SvgIcon { Source = "ic_check", WidthRequest = 14 * f, HeightRequest = 14 * f, VerticalOptions = LayoutOptions.Center };
            check.SetAppThemeColor(SvgIcon.ColorProperty, theme.Light.Accent, theme.Dark.Accent);
            var text = new Label { Text = AppLanguages.Stats_Complete, FontFamily = "AtkinsonBold", FontSize = 12, VerticalOptions = LayoutOptions.Center }.Capped(Cap);
            text.SetAppThemeColor(Label.TextColorProperty, theme.Light.Accent, theme.Dark.Accent);
            var tag = new Border {
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 10 },
                MinimumHeightRequest = 20,
                Padding = new Thickness(6, 1, 8, 1),
                VerticalOptions = LayoutOptions.Center,
                IsVisible = false,
                Content = new HorizontalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center, Children = { check, text } },
            };
            tag.SetAppThemeColor(Border.BackgroundColorProperty, theme.Light.Accent.WithAlpha(.14f), theme.Dark.Accent.WithAlpha(.14f));
            return tag;
        }
    }
}
