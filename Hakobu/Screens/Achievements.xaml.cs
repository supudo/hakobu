namespace Hakobu.Screens;

using System.Globalization;
using Microsoft.Maui.Controls.Shapes;

// The Achievements screen (design/achievements, board 01; screen 13 of the handoff without its Stats tab):
// the unlocked count on the panel green, then one section per group in catalog order: General, then each owned
// pack (a small crate in the pack's colours, its name and "n of 5"). Cards keep catalog order and never move;
// earned pack badges take the pack's accent colour. Every card shows a chevron and opens the detail sheet
// (board 02, option B): earned, the large badge, date and Share (square or story card, Services/ShareCard);
// locked, its progress and no Share. focusId (from the unlock pop-up) scrolls to that card and opens its sheet.
// Building the cards takes a moment, so the page is pushed first with a skeleton of the count and the first
// cards (Controls/Skeleton) and the list is built once it is in. The built page is kept for later visits
// (PageCache), which rebuild the list only when something on it changed.
public partial class Achievements : ContentPage {
    private string? _focusId;
    private readonly Dictionary<string, View> _cards = [];
    private readonly Dictionary<string, AchievementState> _states = [];
    private bool _built;
    private string _listKey = "";   // what the list shows, to rebuild it only when that changes

    public Achievements() {
        InitializeComponent();
        TitleLabel.Text = AppLanguages.Achievements_Title;
        BackHost.Content = Sheet.IconButton("ic_back", AppLanguages.Common_Back, () => Navigation.PopAsync());
        ListSkeleton.Draw(Scroller, DrawList);
    }

    protected override async void OnAppearing() {
        base.OnAppearing();
        AchievementBook.Changed += OnChanged;
        GameServices.Changed += OnChanged;
        if (Application.Current != null) {
            Application.Current.RequestedThemeChanged += OnThemeChanged;
        }
        if (!_built) {
            // The list is built once the page is in (OnNavigatedTo), so the push starts at once.
            ListSkeleton.Begin(showAtOnce: true);
            return;
        }
        await BuildAsync();
    }

    // The card to scroll to and open on this visit (from the unlock pop-up), or none.
    public void FocusOn(string? id) => _focusId = id;

    protected override async void OnNavigatedTo(NavigatedToEventArgs args) {
        base.OnNavigatedTo(args);
        if (!_built) {
            _built = true;
            await Art.LoadAsync();
            await BuildAsync();
            ListSkeleton.End();
        }
        string? focus = _focusId;
        _focusId = null;
        if (focus != null && _cards.TryGetValue(focus, out var card)) {
            // Wait for the cards to be measured, or the position is off
            await Task.Delay(250);
            await Scroller.ScrollToAsync(card, ScrollToPosition.Center, animated: true);
            if (_states.TryGetValue(focus, out var state)) {
                await OpenAsync(state);
            }
        } else {
            // Each visit starts at the top, as a new page would.
            await Scroller.ScrollToAsync(0, 0, false);
        }
    }

    protected override void OnDisappearing() {
        base.OnDisappearing();
        AchievementBook.Changed -= OnChanged;
        GameServices.Changed -= OnChanged;
        if (Application.Current != null) {
            Application.Current.RequestedThemeChanged -= OnThemeChanged;
        }
    }

    protected override bool OnBackButtonPressed() {
        if (Sheet.IsVisible) {
            _ = Sheet.CloseAsync();
            return true;
        }
        return base.OnBackButtonPressed();
    }

    private void OnChanged() => MainThread.BeginInvokeOnMainThread(() => _ = BuildAsync());

    private void OnThemeChanged(object? sender, AppThemeChangedEventArgs e) => _ = BuildAsync();

    private async Task BuildAsync() {
        var states = await AchievementBook.GetAsync();
        string key = string.Join(",", states.Select(s => $"{s.Achievement.Id}:{s.Progress}:{s.Earned?.Ticks}"))
            + $"|{GameServices.IsAvailable},{GameServices.IsSignedIn}|{Application.Current?.RequestedTheme}|{AppSettings.BoardStyle}";
        if (key == _listKey) {
            return;
        }
        _listKey = key;
        List.Children.Clear();
        _cards.Clear();
        _states.Clear();
        List.Children.Add(Summary(states.Count(s => s.IsEarned), states.Count));
        if (ServiceRows() is { } rows) {
            List.Children.Add(rows);
        }
        var general = states.Where(s => s.Achievement.Pack == null).ToList();
        List.Children.Add(SectionHeader(GeneralIcon(), AppLanguages.Achievements_General, general.Count(s => s.IsEarned), general.Count));
        AddCards(general);
        foreach (var group in states.Where(s => s.Achievement.Pack != null).GroupBy(s => s.Achievement.Pack!.Id)) {
            var list = group.ToList();
            var pack = list[0].Achievement.Pack!;
            List.Children.Add(SectionHeader(PackArt.Crate(pack.Theme, 24), pack.Name, list.Count(s => s.IsEarned), list.Count));
            AddCards(list);
        }
        Art.Redraw(List);
    }

    private void AddCards(IEnumerable<AchievementState> states) {
        foreach (var s in states) {
            _states[s.Achievement.Id] = s;
            List.Children.Add(_cards[s.Achievement.Id] = Card(s));
        }
    }

    // The list's padding, the count panel, a caption and the cards that fit the screen: a badge circle and
    // two lines each.
    private static void DrawList(SkeletonPainter p, SKRect r) {
        float scale = (float)TextScale.Factor();
        float left = r.Left + 16, right = r.Right - 16, y = r.Top + 4;
        float panel = MathF.Max(20, 14 * 1.3f * scale) + 24;
        p.Panel(new SKRect(left, y, right, y + panel), 16);
        p.Line(new SKRect(left + 14, y, left + 14 + (right - left) * .45f, y + panel), onPanel: true);
        y += panel + 10;
        float caption = 12 * 1.4f * scale;
        p.Line(new SKRect(left + 4, y, left + 4 + 72, y + caption));
        y += caption + 10;
        float title = 16 * 1.3f * scale, desc = 13 * 1.3f * scale;
        float card = 24 + MathF.Max(48, title + 3 + desc);
        for (int i = 0; i < 6 && y < r.Bottom; i++) {
            p.Card(new SKRect(left, y, right, y + card), 18);
            float cy = y + card / 2;
            p.Circle(left + 12 + 24, cy, 24);
            float text = left + 12 + 48 + 12, width = right - 12 - text;
            float top = cy - (title + 3 + desc) / 2;
            p.Line(new SKRect(text, top, text + width * (i % 2 == 0 ? .5f : .62f), top + title));
            p.Line(new SKRect(text, top + title + 3, text + width * (i % 2 == 0 ? .8f : .7f), top + title + 3 + desc));
            y += card + 3 + 10;
        }
    }

    // "14 of 40 unlocked" on the counter-panel green, with the trophy.
    private static View Summary(int earned, int total) {
        var icon = new SvgIcon { Source = "ic_trophy", WidthRequest = 20, HeightRequest = 20, VerticalOptions = LayoutOptions.Center };
        icon.SetAppThemeColor(SvgIcon.ColorProperty, Sheet.Res("CounterPanelTextLight"), Sheet.Res("CounterPanelTextDark"));
        var text = new Label { FontFamily = "Atkinson", FontSize = 14, VerticalOptions = LayoutOptions.Center };
        var line = new FormattedString();
        line.Spans.Add(new Span { Text = string.Format(AppLanguages.Achievements_CountFormat, earned, total), FontFamily = "AtkinsonBold" });
        line.Spans.Add(new Span { Text = " " + AppLanguages.Achievements_UnlockedWord });
        string synced = GameServices.IsSignedIn ? " · " + string.Format(AppLanguages.Achievements_SyncedFormat, GameServices.ServiceName) : "";
        line.Spans.Add(new Span { Text = synced });
        text.FormattedText = line;
        text.SetAppThemeColor(Label.TextColorProperty, Sheet.Res("CounterPanelTextLight"), Sheet.Res("CounterPanelTextDark"));
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitionCollection(new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)), ColumnSpacing = 10 };
        grid.Add(icon, 0);
        grid.Add(text, 1);
        if (GameServices.IsSignedIn) {
            var check = new SvgIcon { Source = "ic_check", WidthRequest = 16, HeightRequest = 16, VerticalOptions = LayoutOptions.Center };
            check.SetAppThemeColor(SvgIcon.ColorProperty, Sheet.Res("CounterPanelTextLight"), Sheet.Res("CounterPanelTextDark"));
            grid.Add(check, 2);
        }
        var panel = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 16 }, Padding = new Thickness(14, 12), Content = grid };
        panel.SetAppThemeColor(BackgroundColorProperty, Sheet.Res("CounterPanelLight"), Sheet.Res("CounterPanelDark"));
        SemanticProperties.SetDescription(panel, string.Format(AppLanguages.Achievements_CountFormat, earned, total) + " " + AppLanguages.Achievements_UnlockedWord + synced);
        return panel;
    }

    // Game Center / Google Play Games: its leaderboards and achievements screens when signed in, a sign-in
    // button when not; nothing where the platform has no game service.
    private static View? ServiceRows() {
        if (!GameServices.IsAvailable) {
            return null;
        }
        string name = GameServices.ServiceName;
        if (!GameServices.IsSignedIn) {
            return Sheet.Group(Sheet.RowButton("ic_user", string.Format(AppLanguages.Achievements_SignInFormat, name), GameServices.SignInAsync));
        }
        return Sheet.Group(
            Sheet.RowButton("ic_medal", AppLanguages.Achievements_Leaderboards, GameServices.ShowLeaderboardsAsync),
            Sheet.RowButton("ic_trophy", string.Format(AppLanguages.Achievements_OpenServiceFormat, name), GameServices.ShowAchievementsAsync));
    }

    // A section's header: the icon (General: the trophy on the panel green; a pack: its crate), the name and "n of 5".
    private static View SectionHeader(View icon, string name, int earned, int total) {
        var title = new Label { Text = name, FontFamily = "RoundedExtraBold", FontSize = 18, VerticalOptions = LayoutOptions.Center };
        Sheet.Themed(title, Label.TextColorProperty, "Text");
        var count = new Label { Text = string.Format(AppLanguages.Achievements_CountFormat, earned, total), FontFamily = "AtkinsonBold", FontSize = 13, VerticalOptions = LayoutOptions.Center };
        Sheet.Themed(count, Label.TextColorProperty, "TextMuted");
        var grid = new Grid {
            ColumnDefinitions = new ColumnDefinitionCollection(new(24), new(GridLength.Star), new(GridLength.Auto)),
            ColumnSpacing = 10,
            Padding = new Thickness(2, 10, 4, 0),
        };
        grid.Add(icon, 0);
        grid.Add(title, 1);
        grid.Add(count, 2);
        AutomationProperties.SetIsInAccessibleTree(title, false);
        AutomationProperties.SetIsInAccessibleTree(count, false);
        SemanticProperties.SetDescription(grid, string.Format(AppLanguages.Achievements_SectionA11yFormat, name, earned, total));
        SemanticProperties.SetHeadingLevel(grid, SemanticHeadingLevel.Level2);
        return grid;
    }

    // General's header icon: the trophy on a panel-green tile.
    private static View GeneralIcon() {
        var glyph = new SvgIcon { Source = "ic_trophy", WidthRequest = 15, HeightRequest = 15, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        glyph.SetAppThemeColor(SvgIcon.ColorProperty, Sheet.Res("CounterPanelTextLight"), Sheet.Res("CounterPanelTextDark"));
        var tile = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 7 }, WidthRequest = 24, HeightRequest = 24, Content = glyph, VerticalOptions = LayoutOptions.Center };
        tile.SetAppThemeColor(BackgroundColorProperty, Sheet.Res("CounterPanelLight"), Sheet.Res("CounterPanelDark"));
        AutomationProperties.SetIsInAccessibleTree(tile, false);
        return tile;
    }

    // One achievement: badge, title with the date (earned), progress or "Locked" on the right, description,
    // a progress bar while a counted goal is locked, and a chevron. The whole card opens the detail sheet.
    private View Card(AchievementState s) {
        var a = s.Achievement;
        var badge = new AchievementBadge(48) { VerticalOptions = LayoutOptions.Center };
        badge.Show(a, s.IsEarned);

        var title = new Label { Text = a.Title, FontFamily = "AtkinsonBold", FontSize = 16, LineBreakMode = LineBreakMode.WordWrap };
        Sheet.Themed(title, Label.TextColorProperty, "Text");
        string corner = s.Earned is DateTime earned
            ? earned.ToLocalTime().ToString("MMM d", CultureInfo.CurrentCulture)
            : a.Target > 1 ? $"{s.Progress:N0}/{a.Target:N0}" : AppLanguages.Achievements_Locked;
        var right = new Label { Text = corner, FontFamily = "Atkinson", FontSize = 12, VerticalOptions = LayoutOptions.Start, Margin = new Thickness(0, 2, 0, 0) };
        Sheet.Themed(right, Label.TextColorProperty, "TextMuted");
        // Large text: the corner label goes under the title, so a long title keeps its words whole.
        View top;
        if (TextScale.Large) {
            right.Margin = 0;
            top = new VerticalStackLayout { Spacing = 1, Children = { title, right } };
        } else {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitionCollection(new(GridLength.Star), new(GridLength.Auto)), ColumnSpacing = 8 };
            row.Add(title, 0);
            row.Add(right, 1);
            top = row;
        }

        var desc = new Label { Text = a.Description, FontFamily = "Atkinson", FontSize = 13 };
        Sheet.Themed(desc, Label.TextColorProperty, "TextMuted");
        var text = new VerticalStackLayout { Spacing = 3, VerticalOptions = LayoutOptions.Center, Children = { top, desc } };
        if (!s.IsEarned && a.Target > 1) {
            text.Children.Add(Bar((double)s.Progress / a.Target, 5));
        }

        var chevron = new SvgIcon { Source = "ic_chev", WidthRequest = 18, HeightRequest = 18, VerticalOptions = LayoutOptions.Center };
        Sheet.Themed(chevron, SvgIcon.ColorProperty, "TextMuted");
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitionCollection(new(48), new(GridLength.Star), new(GridLength.Auto)), ColumnSpacing = 12 };
        grid.Add(badge, 0);
        grid.Add(text, 1);
        grid.Add(chevron, 2);

        var face = new Border { StrokeThickness = 1, StrokeShape = new RoundRectangle { CornerRadius = 18 }, Padding = new Thickness(12, 12, 8, 12), Content = grid };
        Sheet.Themed(face, Border.BackgroundColorProperty, "Surface");
        Sheet.Themed(face, Border.StrokeProperty, "Hairline");
        // The card's 3 pt edge (box-shadow: 0 3px 0 var(--line))
        var edge = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 18 }, TranslationY = 3, InputTransparent = true };
        Sheet.Themed(edge, Border.BackgroundColorProperty, "Hairline");
        AutomationProperties.SetIsInAccessibleTree(edge, false);
        AutomationProperties.SetIsInAccessibleTree(grid, false);

        // An invisible button over the card: the tap target and what TalkBack and VoiceOver read.
        var hit = new Button { BackgroundColor = Colors.Transparent, BorderWidth = 0, Opacity = .011, Padding = 0, Text = "" };
        SemanticProperties.SetDescription(hit, s.IsEarned
            ? string.Format(AppLanguages.Achievements_EarnedA11yFormat, a.Title, a.Description, corner)
            : string.Format(AppLanguages.Achievements_LockedA11yFormat, a.Title, a.Description, s.Progress, a.Target));
        SemanticProperties.SetHint(hit, AppLanguages.Achievements_CardHint);
        hit.Clicked += async (_, _) => await OpenAsync(_states.GetValueOrDefault(a.Id, s));
        return new Grid { Margin = new Thickness(0, 0, 0, 3), Children = { edge, face, hit } };
    }

    // A thin progress bar (Positive on the pip colour).
    private static View Bar(double share, double height) {
        var track = new Grid { HeightRequest = height, Margin = new Thickness(0, 3, 0, 0) };
        var back = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = height / 2 } };
        Sheet.Themed(back, Border.BackgroundColorProperty, "PipEmpty");
        var fill = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = height / 2 }, HorizontalOptions = LayoutOptions.Start };
        Sheet.Themed(fill, Border.BackgroundColorProperty, "Positive");
        track.Children.Add(back);
        track.Children.Add(fill);
        track.SizeChanged += (_, _) => fill.WidthRequest = track.Width * Math.Clamp(share, 0, 1);
        AutomationProperties.SetIsInAccessibleTree(track, false);
        return track;
    }

    // ---------------------------------------------------------------------
    // The detail sheet (board 02)
    // ---------------------------------------------------------------------

    private async Task OpenAsync(AchievementState s) {
        if (Sheet.IsOpen) {
            await Sheet.SwapAsync(DetailPage(s));
        } else {
            await Sheet.ShowAsync(DetailPage(s));
        }
    }

    // Earned: the large badge with sparks, "ACHIEVEMENT", title, description, the pack chip and date, Share.
    // Locked: the dashed badge, "LOCKED", the pack chip and "Not earned yet", progress (counted goals only) and a note.
    private View DetailPage(AchievementState s) {
        var a = s.Achievement;
        var close = Sheet.IconButton("ic_x", AppLanguages.Common_Close, Sheet.CloseAsync);
        close.HorizontalOptions = LayoutOptions.End;
        close.WidthRequest = close.HeightRequest = 44;

        var badge = new AchievementBadge(104, artSize: 118) { HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        badge.Show(a, s.IsEarned);
        var badgeBox = new Grid { WidthRequest = 168, HeightRequest = 132, HorizontalOptions = LayoutOptions.Center, Margin = new Thickness(0, -30, 0, 0) };
        if (s.IsEarned) {
            // Sparks as on board 02: hinoki gold and the badge colour, around the badge. Around the large art: its
            // frame colour and the art's gold, in both appearances (design round 2, decision 3).
            bool dark = Application.Current?.RequestedTheme == AppTheme.Dark;
            bool art = AchievementBadge.HasArt(a);
            var accent = art ? AchievementBadge.FrameOf(a)
                : a.Pack is { } pack ? (dark ? pack.Theme.Dark.Accent : pack.Theme.Light.Accent) : Sheet.Res(dark ? "GoalDark" : "GoalLight");
            var gold = art ? AchievementBadge.ArtGold : Sheet.Res(dark ? "BoxDark" : "BoxLight");
            (double X, double Y, double Size, bool Gold)[] sparks = [(-62, -42, 15, true), (54, -54, 12, false), (72, 22, 13, true), (-74, 12, 9, false), (-48, 50, 10, true), (60, 52, 11, false)];
            foreach (var (x, y, size, isGold) in sparks) {
                var spark = AchievementBadge.Spark(size, isGold ? gold : accent);
                spark.TranslationX = x;
                spark.TranslationY = y;
                badgeBox.Children.Add(spark);
            }
        }
        badgeBox.Children.Add(badge);

        var overline = new Label {
            Text = s.IsEarned ? AppLanguages.Achievements_SheetOverline : AppLanguages.Achievements_SheetLockedOverline,
            FontFamily = "AtkinsonBold",
            FontSize = 12,
            CharacterSpacing = 2,
            HorizontalTextAlignment = TextAlignment.Center,
        };
        Sheet.Themed(overline, Label.TextColorProperty, "TextMuted");
        var title = new Label { Text = a.Title, FontFamily = "RoundedExtraBold", FontSize = 26, HorizontalTextAlignment = TextAlignment.Center }.Capped(1.3);
        Sheet.Themed(title, Label.TextColorProperty, "Text");
        var desc = new Label { Text = a.Description, FontFamily = "Atkinson", FontSize = 15, HorizontalTextAlignment = TextAlignment.Center };
        Sheet.Themed(desc, Label.TextColorProperty, "TextMuted");

        // The pack chip and the date
        var meta = new HorizontalStackLayout { Spacing = 10, HorizontalOptions = LayoutOptions.Center, Margin = new Thickness(0, 4, 0, 6) };
        if (a.Pack is { } info) {
            meta.Children.Add(PackChip(info));
        }
        var calendar = new SvgIcon { Source = "ic_cal", WidthRequest = 16, HeightRequest = 16, VerticalOptions = LayoutOptions.Center };
        Sheet.Themed(calendar, SvgIcon.ColorProperty, "TextMuted");
        string when = s.Earned is DateTime earned
            ? string.Format(AppLanguages.Achievements_EarnedDateFormat, earned.ToLocalTime().ToString("MMM d, yyyy", CultureInfo.CurrentCulture))
            : AppLanguages.Achievements_NotEarned;
        var date = new Label { Text = when, FontFamily = "Atkinson", FontSize = 14, VerticalOptions = LayoutOptions.Center };
        Sheet.Themed(date, Label.TextColorProperty, "TextMuted");
        meta.Children.Add(new HorizontalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center, Children = { calendar, date } });

        var head = new VerticalStackLayout { Spacing = 6, Children = { close, badgeBox, overline, title, desc, meta } };
        foreach (var part in new View[] { overline, title, desc, meta }) {
            AutomationProperties.SetIsInAccessibleTree(part, false);
        }
        SemanticProperties.SetDescription(head, s.IsEarned
            ? string.Format(AppLanguages.Achievements_SheetEarnedA11yFormat, a.Title, a.Description, when)
            : string.Format(AppLanguages.Achievements_SheetLockedA11yFormat, a.Title, a.Description, s.Progress, a.Target));
        var page = Sheet.Page(head);
        if (s.IsEarned) {
            page.Children.Add(Sheet.PrimaryButton(AppLanguages.Achievements_Share, "ic_share", () => Sheet.SwapAsync(SharePage(s))));
        } else {
            if (a.Target > 1) {
                page.Children.Add(ProgressPanel(s));
            }
            var note = new Label { Text = AppLanguages.Achievements_LockedNote, FontFamily = "Atkinson", FontSize = 13, HorizontalTextAlignment = TextAlignment.Center, Margin = new Thickness(0, 2, 0, 0) };
            Sheet.Themed(note, Label.TextColorProperty, "TextMuted");
            page.Children.Add(note);
        }
        return page;
    }

    // "Progress   20 of 40" over a bar, on the inset colour.
    private static View ProgressPanel(AchievementState s) {
        var label = new Label { Text = AppLanguages.Achievements_Progress, FontFamily = "AtkinsonBold", FontSize = 14 };
        Sheet.Themed(label, Label.TextColorProperty, "Text");
        var value = new Label { Text = string.Format(AppLanguages.Achievements_CountFormat, s.Progress.ToString("N0", CultureInfo.CurrentCulture), s.Achievement.Target.ToString("N0", CultureInfo.CurrentCulture)), FontFamily = "Atkinson", FontSize = 14 };
        Sheet.Themed(value, Label.TextColorProperty, "TextMuted");
        var row = new Grid { ColumnDefinitions = new ColumnDefinitionCollection(new(GridLength.Star), new(GridLength.Auto)) };
        row.Add(label, 0);
        row.Add(value, 1);
        var panel = new Border {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 16 },
            Padding = new Thickness(14, 12),
            Content = new VerticalStackLayout { Spacing = 6, Children = { row, Bar((double)s.Progress / s.Achievement.Target, 6) } },
        };
        Sheet.Themed(panel, Border.BackgroundColorProperty, "SurfaceInset");
        AutomationProperties.SetIsInAccessibleTree(panel, false);
        return panel;
    }

    // The pack chip: the crate and the name on the pack theme's background.
    private static View PackChip(PackInfo pack) {
        var theme = pack.Theme;
        var name = new Label { Text = pack.Name, FontFamily = "AtkinsonBold", FontSize = 14, TextColor = Color.FromArgb("#232A24"), VerticalOptions = LayoutOptions.Center };
        var chip = new Border {
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 15 },
            Padding = new Thickness(6, 4, 12, 4),
            HeightRequest = 30,
            VerticalOptions = LayoutOptions.Center,
            Content = new HorizontalStackLayout { Spacing = 6, Children = { PackArt.Crate(theme, 18), name } },
        };
        chip.SetAppThemeColor(BackgroundColorProperty, theme.Light.Background, theme.Light.Background);
        chip.Stroke = new SolidColorBrush(theme.Light.Accent.WithAlpha(.25f));
        return chip;
    }

    // The share size: a square card for posts and chats, or a story card. Back returns to the details.
    private View SharePage(AchievementState s) => Sheet.Page(
        Sheet.BackHeader(AppLanguages.Achievements_ShareAsTitle, AppLanguages.Common_Back, () => Sheet.SwapAsync(DetailPage(s))),
        Sheet.Group(
            Sheet.LinkRow("ic_grid", AppLanguages.Achievements_ShareSquare, AppLanguages.Achievements_ShareSquareDesc, () => ShareAsync(s, story: false)),
            Sheet.LinkRow("ic_share", AppLanguages.Achievements_ShareStory, AppLanguages.Achievements_ShareStoryDesc, () => ShareAsync(s, story: true))));

    private async Task ShareAsync(AchievementState s, bool story) {
        await Sheet.CloseAsync();
        await ShareCard.ShareAsync(s, story);
    }
}
