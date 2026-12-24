namespace Hakobu.Screens;

using Microsoft.Maui.Controls.Shapes;

// The pack library (Packs.dc.html): filter chips and one card per pack with its picture, size,
// difficulty and progress. An owned pack opens its level select; a locked one opens the purchase sheet.
// Surprise me, at the end of the chip row, opens a random unsolved level through the hakobu://surprise link.
// The page is kept for later visits (PageCache), which rebuild the cards only when something on them changed.
public partial class Packs : ContentPage, PageCache.IReopenable {
    private enum Filter {
        All,
        Free,
        Mine,
    }

    private IReadOnlyList<LevelPack> _packs = [];
    private Filter _filter = Filter.All;
    private string _key = "";   // what the chips and cards show, to rebuild them only when that changes
    private bool _reopened;

    public Packs() {
        InitializeComponent();
        TitleLabel.Text = AppLanguages.Packs_Title;
        BackHost.Content = Sheet.IconButton("ic_back", AppLanguages.Common_Back, () => Navigation.PopAsync());
        StoreHost.Content = Sheet.IconButton("ic_bag", AppLanguages.Store_Title, () => Navigation.PushAsync(PageCache.StorePage(Navigation)));
        SemanticProperties.SetDescription(Chips, AppLanguages.Packs_FilterA11y);
        SurpriseHost.Content = SurpriseButton();
        if (TextScale.Large) {
            Grid.SetRow(SurpriseHost, 1);
            Grid.SetColumn(SurpriseHost, 0);
            SurpriseHost.HorizontalOptions = LayoutOptions.Start;
            SurpriseHost.Margin = new Thickness(0, 8, 0, 0);
        }
    }

    protected override async void OnAppearing() {
        base.OnAppearing();
        Purchases.Changed += Refresh;
        if (Application.Current != null) {
            Application.Current.RequestedThemeChanged += OnThemeChanged;
        }
        _packs = await LevelLibrary.GetAllAsync();
        await Task.WhenAll(Art.LoadAsync(_packs.Select(p => p.Theme.Id)), PackArt.PrepareAsync(_packs.Select(p => p.Info), "thumb"));
        Refresh();
        Art.Redraw(this);
        if (_reopened) {
            _reopened = false;
            await Scroller.ScrollToAsync(0, 0, false);
        }
    }

    public void Reopen() {
        _filter = Filter.All;
        _reopened = true;
        _ = Sheet.CloseAsync();
    }

    protected override void OnDisappearing() {
        base.OnDisappearing();
        Purchases.Changed -= Refresh;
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

    private void OnThemeChanged(object? sender, AppThemeChangedEventArgs e) => Refresh();

    private void Refresh() {
        string key = $"{_filter}|{Application.Current?.RequestedTheme}|{AppSettings.BoardStyle}|" + string.Join(",", _packs.Select(p =>
            $"{p.Id}:{Purchases.Owns(p.Info)}:{Progress.SolvedCount(p)}:{Purchases.Price(p.Info)}"));
        if (key == _key) {
            return;
        }
        _key = key;
        Chips.Children.Clear();
        Chips.Children.Add(Chip(Filter.All, AppLanguages.Packs_FilterAll));
        Chips.Children.Add(Chip(Filter.Free, AppLanguages.Packs_FilterFree));
        Chips.Children.Add(Chip(Filter.Mine, AppLanguages.Packs_FilterOwned));

        PackList.Children.Clear();
        foreach (var pack in _packs) {
            bool owned = Purchases.Owns(pack.Info);
            bool keep = _filter switch {
                Filter.Free => pack.Info.IsFree,
                Filter.Mine => owned,
                _ => true,
            };
            if (keep) {
                PackList.Children.Add(Card(pack, owned));
            }
        }
        Art.Redraw(this);
    }

    // A filter chip: the selected one in the panel green.
    private PieceButton Chip(Filter filter, string text) {
        bool on = filter == _filter;
        var label = new Label { Text = text, FontFamily = "AtkinsonBold", FontSize = 14, Margin = new Thickness(16, 0), VerticalOptions = LayoutOptions.Center, HorizontalOptions = LayoutOptions.Center }
            .Capped(1.4);   // a 36 pt chip
        var chip = new PieceButton(label, 18, 0) { HeightRequest = 36, Description = on ? $"{text}, {AppLanguages.Common_Selected}" : text };
        chip.Edge.IsVisible = false;
        if (on) {
            label.SetAppThemeColor(Label.TextColorProperty, Sheet.Res("CounterPanelTextLight"), Sheet.Res("CounterPanelTextDark"));
            chip.Face.SetAppThemeColor(Border.BackgroundColorProperty, Sheet.Res("CounterPanelLight"), Sheet.Res("CounterPanelDark"));
            chip.Face.Stroke = Colors.Transparent;
        } else {
            label.SetAppThemeColor(Label.TextColorProperty, Sheet.Res("SecondaryButtonIconLight"), Sheet.Res("SecondaryButtonIconDark"));
            Sheet.StyleSecondary(chip);
        }
        chip.Activated += (_, _) => {
            _filter = filter;
            Refresh();
        };
        return chip;
    }

    // Surprise me: a chip in the secondary style, with an icon. It goes through the link, so it follows the link rules.
    private static PieceButton SurpriseButton() {
        var glyph = new SvgIcon { Source = "ic_shuffle", WidthRequest = 18, HeightRequest = 18, VerticalOptions = LayoutOptions.Center };
        glyph.SetAppThemeColor(SvgIcon.ColorProperty, Sheet.Res("SecondaryButtonIconLight"), Sheet.Res("SecondaryButtonIconDark"));
        var label = new Label { Text = AppLanguages.Surprise_Title, FontFamily = "AtkinsonBold", FontSize = 14, VerticalOptions = LayoutOptions.Center }.Capped(1.4);
        label.SetAppThemeColor(Label.TextColorProperty, Sheet.Res("SecondaryButtonIconLight"), Sheet.Res("SecondaryButtonIconDark"));
        var content = new HorizontalStackLayout {
            Spacing = 6,
            Padding = new Thickness(12, 0, 14, 0),
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            Children = { glyph, label },
        };
        var button = new PieceButton(content, 18, 0) { HeightRequest = 36, Description = AppLanguages.Surprise_A11y };
        button.Edge.IsVisible = false;
        Sheet.StyleSecondary(button);
        button.Activated += (_, _) => DeepLinks.Open(new AppLink(LinkTarget.Surprise));
        return button;
    }

    private PieceButton Card(LevelPack pack, bool owned) {
        var info = pack.Info;
        int count = pack.Levels.Count;
        string difficulty = PackCatalog.DifficultyName(info.Difficulty);

        var name = new Label { Text = info.Name, FontFamily = "RoundedExtraBold", FontSize = 18, LineBreakMode = LineBreakMode.TailTruncation };
        name.SetAppThemeColor(Label.TextColorProperty, Sheet.Res("TextLight"), Sheet.Res("TextDark"));

        // "40 levels · ▮▮▯▯▯ Beginner": the difficulty goes to the next line when it doesn't fit (large text).
        var meta = new FlexLayout { Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap, AlignItems = Microsoft.Maui.Layouts.FlexAlignItems.Center };
        meta.Children.Add(new HorizontalStackLayout {
            Spacing = 8,
            Margin = new Thickness(0, 0, 8, 0),
            Children = { Muted(string.Format(AppLanguages.Packs_LevelsFormat, count)), Muted("·") },
        });
        meta.Children.Add(new HorizontalStackLayout { Spacing = 8, Children = { Dots(info.Difficulty), Muted(difficulty) } });

        var body = new VerticalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center, Children = { name, meta } };
        string a11y;
        if (owned) {
            int solved = Progress.SolvedCount(pack);
            body.Children.Add(ProgressRow(solved, count));
            a11y = string.Format(AppLanguages.Packs_A11ySolvedFormat, info.Name, count, difficulty, solved);
        } else {
            body.Children.Add(PriceRow(Purchases.Price(info)));
            a11y = string.Format(AppLanguages.Packs_A11yLockedFormat, info.Name, count, difficulty, Purchases.Price(info));
        }

        var tag = new Label {
            Text = info.IsFree ? AppLanguages.Packs_TagFree : owned ? AppLanguages.Packs_TagOwned : "",
            FontFamily = "AtkinsonBold",
            FontSize = 12,
            CharacterSpacing = .8,
            VerticalOptions = LayoutOptions.Start,
            Margin = new Thickness(0, 2, 0, 0),
        };
        tag.SetAppThemeColor(Label.TextColorProperty, Sheet.Res("TextMutedLight"), Sheet.Res("TextMutedDark"));

        var content = new Grid {
            Padding = 12,
            ColumnSpacing = 14,
            ColumnDefinitions = new ColumnDefinitionCollection(new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)),
        };
        content.Add(PackArt.Thumbnail(info, 100, 14, 16, badge: true), 0);
        content.Add(body, 1);
        content.Add(tag, 2);

        var card = new PieceButton(content, 22, 3) { Description = a11y };
        card.Face.SetAppThemeColor(Border.BackgroundColorProperty, Sheet.Res("SurfaceLight"), Sheet.Res("SurfaceDark"));
        card.Face.SetAppThemeColor(Border.StrokeProperty, Sheet.Res("HairlineLight"), Sheet.Res("HairlineDark"));
        card.Edge.SetAppThemeColor(Border.BackgroundColorProperty, Sheet.Res("HairlineLight"), Sheet.Res("HairlineDark"));
        card.Activated += async (_, _) => {
            if (Purchases.Owns(info)) {
                await Navigation.PushAsync(PageCache.LevelsFor(pack, Navigation));
            } else {
                await PurchaseSheet.OpenAsync(Sheet, StoreItems.ForPack(pack, () => Navigation.PushAsync(PageCache.LevelsFor(pack, Navigation))));
            }
        };
        return card;
    }

    private static Label Muted(string text) {
        var label = new Label { Text = text, FontFamily = "Atkinson", FontSize = 13, VerticalOptions = LayoutOptions.Center };
        label.SetAppThemeColor(Label.TextColorProperty, Sheet.Res("TextMutedLight"), Sheet.Res("TextMutedDark"));
        return label;
    }

    // Five bars, the first difficulty ones filled.
    private static View Dots(int difficulty) {
        var row = new HorizontalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center };
        for (int i = 1; i <= 5; i++) {
            var bar = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 2 }, WidthRequest = 6, HeightRequest = 10 };
            bar.SetAppThemeColor(Border.BackgroundColorProperty,
                Sheet.Res(i <= difficulty ? "TextLight" : "PipEmptyLight"), Sheet.Res(i <= difficulty ? "TextDark" : "PipEmptyDark"));
            row.Children.Add(bar);
        }
        AutomationProperties.SetIsInAccessibleTree(row, false);
        return row;
    }

    // A thin bar and "12/36", or "Complete" in the goal red.
    private static View ProgressRow(int solved, int count) {
        bool complete = solved >= count;
        var track = new Grid {
            HeightRequest = 6,
            VerticalOptions = LayoutOptions.Center,
            ColumnDefinitions = new ColumnDefinitionCollection(new(new GridLength(solved, GridUnitType.Star)), new(new GridLength(count - solved, GridUnitType.Star))),
        };
        var back = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 3 } };
        back.SetAppThemeColor(Border.BackgroundColorProperty, Sheet.Res("PipEmptyLight"), Sheet.Res("PipEmptyDark"));
        track.Add(back, 0);
        Grid.SetColumnSpan(back, 2);
        if (solved > 0) {
            var fill = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 3 } };
            fill.SetAppThemeColor(Border.BackgroundColorProperty,
                Sheet.Res(complete ? "GoalLight" : "PositiveLight"), Sheet.Res(complete ? "GoalDark" : "PositiveDark"));
            track.Add(fill, 0);
        }
        var label = new Label { Text = complete ? AppLanguages.Packs_Complete : $"{solved}/{count}", FontFamily = "AtkinsonBold", FontSize = 13, VerticalOptions = LayoutOptions.Center };
        label.SetAppThemeColor(Label.TextColorProperty, Sheet.Res("TextLight"), Sheet.Res("TextDark"));
        var row = new Grid { ColumnSpacing = 8, ColumnDefinitions = new ColumnDefinitionCollection(new(GridLength.Star), new(GridLength.Auto)) };
        row.Add(track, 0);
        row.Add(label, 1);
        return row;
    }

    // The price on a red pill with a lock, and "or in All packs".
    private static View PriceRow(string price) {
        var pill = new HorizontalStackLayout { Spacing = 6, Padding = new Thickness(12, 0), VerticalOptions = LayoutOptions.Center };
        pill.Children.Add(new SvgIcon { Source = "ic_lock", Color = Colors.White, WidthRequest = 14, HeightRequest = 14, VerticalOptions = LayoutOptions.Center });
        pill.Children.Add(new Label { Text = price, FontFamily = "AtkinsonBold", FontSize = 14, TextColor = Colors.White, VerticalOptions = LayoutOptions.Center }.Capped(1.4));
        var frame = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 12 }, HeightRequest = 32, Content = pill };
        frame.SetAppThemeColor(Border.BackgroundColorProperty, Sheet.Res("PrimaryActionLight"), Sheet.Res("PrimaryActionDark"));
        var note = Muted(AppLanguages.Packs_OrAllPacks);
        note.LineBreakMode = LineBreakMode.WordWrap;
        var row = new Grid { ColumnSpacing = 8, ColumnDefinitions = new ColumnDefinitionCollection(new(GridLength.Auto), new(GridLength.Star)) };
        row.Add(frame, 0);
        row.Add(note, 1);
        return row;
    }
}
