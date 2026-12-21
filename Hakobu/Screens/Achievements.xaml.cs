namespace Hakobu.Screens;

using System.Globalization;
using Microsoft.Maui.Controls.Shapes;

// The Achievements screen (Achievements.dc.html, screen 13 of the handoff, without the Stats tab for now):
// the unlocked count on the panel green, then general achievements and each owned pack's, one card each.
// An earned card shows its date and a share button (a picture of it through the system share sheet);
// a locked one shows its progress. focusId (from the unlock pop-up) scrolls to that card.
public partial class Achievements : ContentPage {
    private readonly string? _focusId;
    private readonly Dictionary<string, View> _cards = [];

    public Achievements(string? focusId = null) {
        _focusId = focusId;
        InitializeComponent();
        TitleLabel.Text = AppLanguages.Achievements_Title;
        BackHost.Content = Sheet.IconButton("ic_back", AppLanguages.Common_Back, () => Navigation.PopAsync());
    }

    protected override async void OnAppearing() {
        base.OnAppearing();
        AchievementBook.Changed += OnChanged;
        GameServices.Changed += OnChanged;
        if (Application.Current != null) {
            Application.Current.RequestedThemeChanged += OnThemeChanged;
        }
        await Art.LoadAsync();
        await BuildAsync();
        if (_focusId != null && _cards.TryGetValue(_focusId, out var card)) {
            // Wait for the cards to be measured, or the position is off
            await Task.Delay(250);
            await Scroller.ScrollToAsync(card, ScrollToPosition.Center, animated: true);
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

    private void OnChanged() => MainThread.BeginInvokeOnMainThread(() => _ = BuildAsync());

    private void OnThemeChanged(object? sender, AppThemeChangedEventArgs e) => _ = BuildAsync();

    private async Task BuildAsync() {
        var states = await AchievementBook.GetAsync();
        List.Children.Clear();
        _cards.Clear();
        List.Children.Add(Summary(states.Count(s => s.IsEarned), states.Count));
        if (ServiceRows() is { } rows) {
            List.Children.Add(rows);
        }
        List.Children.Add(Sheet.Caption(AppLanguages.Achievements_General));
        foreach (var s in states.Where(s => s.Achievement.Pack == null)) {
            List.Children.Add(_cards[s.Achievement.Id] = Card(s));
        }
        foreach (var group in states.Where(s => s.Achievement.Pack != null).GroupBy(s => s.Achievement.Pack!.Id)) {
            var list = group.ToList();
            var pack = list[0].Achievement.Pack!;
            List.Children.Add(Sheet.Caption($"{pack.Name} · {list.Count(s => s.IsEarned)}/{list.Count}"));
            foreach (var s in list) {
                List.Children.Add(_cards[s.Achievement.Id] = Card(s));
            }
        }
        Art.Redraw(List);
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

    // One achievement: badge, title with the date or progress on the right, description, a progress bar
    // while locked, and a share button once earned.
    private View Card(AchievementState s) {
        var a = s.Achievement;
        var badge = new AchievementBadge(48) { VerticalOptions = LayoutOptions.Center };
        badge.Show(a.Icon, s.IsEarned);

        var title = new Label { Text = a.Title, FontFamily = "AtkinsonBold", FontSize = 16, LineBreakMode = LineBreakMode.WordWrap };
        Sheet.Themed(title, Label.TextColorProperty, "Text");
        string corner = s.Earned is DateTime earned
            ? earned.ToLocalTime().ToString("MMM d", CultureInfo.CurrentCulture)
            : $"{s.Progress}/{a.Target}";
        var right = new Label { Text = corner, FontFamily = "Atkinson", FontSize = 12, VerticalOptions = LayoutOptions.Start, Margin = new Thickness(0, 2, 0, 0) };
        Sheet.Themed(right, Label.TextColorProperty, "TextMuted");
        var top = new Grid { ColumnDefinitions = new ColumnDefinitionCollection(new(GridLength.Star), new(GridLength.Auto)), ColumnSpacing = 8 };
        top.Add(title, 0);
        top.Add(right, 1);

        var desc = new Label { Text = a.Description, FontFamily = "Atkinson", FontSize = 13 };
        Sheet.Themed(desc, Label.TextColorProperty, "TextMuted");
        var text = new VerticalStackLayout { Spacing = 3, VerticalOptions = LayoutOptions.Center, Children = { top, desc } };
        if (!s.IsEarned && a.Target > 1) {
            text.Children.Add(Bar((double)s.Progress / a.Target));
        }

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitionCollection(new(48), new(GridLength.Star), new(GridLength.Auto)), ColumnSpacing = 12 };
        grid.Add(badge, 0);
        grid.Add(text, 1);
        if (s.IsEarned) {
            var share = Sheet.IconButton("ic_share", string.Format(AppLanguages.Achievements_ShareA11yFormat, a.Title), () => ShareCard.ShareAsync(s));
            share.WidthRequest = share.HeightRequest = 44;
            share.VerticalOptions = LayoutOptions.Center;
            grid.Add(share, 2);
        }

        var face = new Border { StrokeThickness = 1, StrokeShape = new RoundRectangle { CornerRadius = 18 }, Padding = 12, Content = grid };
        Sheet.Themed(face, Border.BackgroundColorProperty, "Surface");
        Sheet.Themed(face, Border.StrokeProperty, "Hairline");
        // The card's 3 pt edge (box-shadow: 0 3px 0 var(--line))
        var edge = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 18 }, TranslationY = 3, InputTransparent = true };
        Sheet.Themed(edge, Border.BackgroundColorProperty, "Hairline");
        var card = new Grid { Margin = new Thickness(0, 0, 0, 3), Children = { edge, face } };
        SemanticProperties.SetDescription(face, s.IsEarned
            ? string.Format(AppLanguages.Achievements_EarnedA11yFormat, a.Title, a.Description, corner)
            : string.Format(AppLanguages.Achievements_LockedA11yFormat, a.Title, a.Description, s.Progress, a.Target));
        return card;
    }

    // A thin 5 pt progress bar (Positive on the pip colour).
    private static View Bar(double share) {
        var track = new Grid { HeightRequest = 5, Margin = new Thickness(0, 3, 0, 0) };
        var back = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 3 } };
        Sheet.Themed(back, Border.BackgroundColorProperty, "PipEmpty");
        var fill = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 3 }, HorizontalOptions = LayoutOptions.Start };
        Sheet.Themed(fill, Border.BackgroundColorProperty, "Positive");
        track.Children.Add(back);
        track.Children.Add(fill);
        track.SizeChanged += (_, _) => fill.WidthRequest = track.Width * Math.Clamp(share, 0, 1);
        AutomationProperties.SetIsInAccessibleTree(track, false);
        return track;
    }
}
