namespace Hakobu.Screens;

using Hakobu.Theming;
using Microsoft.Maui.Controls.Shapes;

// The store (Store.dc.html): the All packs bundle, then every level pack with its price or "Owned".
// The design's hint packs and tips are left out: hints are free, and the base app has no other purchases.
// The page is kept for later visits (PageCache), which rebuild the list only when something on it changed.
// Opening it asks the store again (prices, owned packs). While the store can't be reached, the offline state
// (StoreOffline.dc.html) replaces the list and the store is asked again every RetryEvery.
public partial class Store : ContentPage, PageCache.IReopenable {
    private IReadOnlyList<LevelPack> _packs = [];
    private string _key = "";   // what the list shows, to rebuild it only when that changes
    private bool _reopened;
    private string? _offer;   // a pack a link asked for: its purchase card opens once the page is shown
    private static readonly TimeSpan RetryEvery = TimeSpan.FromSeconds(30);
    private IDispatcherTimer? _retry;
    private Label? _offlineNote;
    private bool _restoring;

    // A link to a pack that is not owned (Navigation/DeepLinks): its purchase card opens on the next appearance.
    public void Offer(string packId) => _offer = packId;

    public Store() {
        InitializeComponent();
        TitleLabel.Text = AppLanguages.Store_Title;
        RestoreLabel.Text = AppLanguages.Store_Restore;
        SemanticProperties.SetDescription(RestoreButton, AppLanguages.Store_RestoreA11y);
        BackHost.Content = Sheet.IconButton("ic_back", AppLanguages.Common_Back, () => Navigation.PopAsync());
    }

    protected override async void OnAppearing() {
        base.OnAppearing();
        Purchases.Changed += Refresh;
        if (Application.Current != null) {
            Application.Current.RequestedThemeChanged += OnThemeChanged;
        }
        _packs = await LevelLibrary.GetAllAsync();
        await Task.WhenAll(Art.LoadAsync(_packs.Select(p => p.Theme.Id)), PackArt.PrepareAsync(_packs.Select(p => p.Info), "thumb", "banner"));
        Refresh();
        _ = Purchases.RefreshAsync();
        _retry ??= CreateRetryTimer();
        _retry.Start();
        if (_reopened) {
            _reopened = false;
            await Scroller.ScrollToAsync(0, 0, false);
        }
        if (_offer != null && _packs.FirstOrDefault(p => p.Id == _offer) is { } pack && !Purchases.Owns(pack.Info) && !Sheet.IsVisible) {
            await PurchaseSheet.OpenAsync(Sheet, StoreItems.ForPack(pack, () => Navigation.PushAsync(PageCache.LevelsFor(pack, Navigation))));
        }
        _offer = null;
    }

    public void Reopen() {
        _reopened = true;
        _ = Sheet.CloseAsync();
    }

    protected override void OnDisappearing() {
        base.OnDisappearing();
        Purchases.Changed -= Refresh;
        if (Application.Current != null) {
            Application.Current.RequestedThemeChanged -= OnThemeChanged;
        }
        _retry?.Stop();
    }

    // While offline: ask the store again now and then, and keep "Last checked" current.
    private IDispatcherTimer CreateRetryTimer() {
        var timer = Dispatcher.CreateTimer();
        timer.Interval = RetryEvery;
        timer.Tick += (_, _) => {
            if (Purchases.StoreReachable == false) {
                _ = Purchases.RefreshAsync();
                UpdateOfflineNote();
            }
        };
        return timer;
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
        bool offline = Purchases.StoreReachable == false;
        Scroller.IsVisible = !offline;
        OfflineHost.IsVisible = offline;
        if (offline) {
            UpdateOfflineNote();
        }
        string key = $"{offline}:{Purchases.OwnsAllPacks}:{Purchases.AllPacksPrice}|{Application.Current?.RequestedTheme}|{AppSettings.BoardStyle}|"
            + string.Join(",", _packs.Select(p => $"{p.Id}:{Purchases.Owns(p.Info)}:{Purchases.Price(p.Info)}"));
        if (key == _key) {
            return;
        }
        _key = key;
        if (offline) {
            OfflineHost.Content = Offline();
            UpdateOfflineNote();
            Art.Redraw(this);
            return;
        }
        OfflineHost.Content = null;
        _offlineNote = null;
        StoreList.Children.Clear();
        // The bundle only makes sense once paid packs are in the app.
        if (_packs.Any(p => !p.Info.IsFree)) {
            StoreList.Children.Add(Bundle());
        }
        StoreList.Children.Add(Sheet.Caption(AppLanguages.Store_LevelPacks));
        // Packs to buy first, then the owned ones, then the free ones.
        foreach (var pack in _packs.OrderBy(p => p.Info.IsFree ? 2 : Purchases.Owns(p.Info) ? 1 : 0)) {
            StoreList.Children.Add(Row(pack));
        }
        var legal = new Label {
            Text = DeviceInfo.Platform == DevicePlatform.Android ? AppLanguages.Store_LegalAndroid : AppLanguages.Store_LegalApple,
            FontFamily = "Atkinson",
            FontSize = 12,
            LineHeight = 1.3,
            Margin = new Thickness(4, 8, 4, 0),
        };
        legal.SetAppThemeColor(Label.TextColorProperty, Sheet.Res("TextMutedLight"), Sheet.Res("TextMutedDark"));
        StoreList.Children.Add(legal);
        Art.Redraw(this);
    }

    // The All packs panel: its price against the packs bought one by one, or a thank-you once all are owned.
    private View Bundle() {
        var paid = _packs.Where(p => !p.Info.IsFree).ToList();
        var stack = new VerticalStackLayout { Spacing = 12 };
        stack.Children.Add(PanelLabel(AppLanguages.Store_BestValue, "AtkinsonBold", 12, muted: true, spacing: 1.7));
        var title = PanelLabel(AppLanguages.Store_AllPacks, "RoundedExtraBold", 26, muted: false);
        SemanticProperties.SetHeadingLevel(title, SemanticHeadingLevel.Level2);
        stack.Children.Add(title);
        int levels = paid.Sum(p => p.Levels.Count);
        string tagline = string.Format(AppLanguages.Pack_All_TaglineFormat, levels);
        var desc = PanelLabel(string.Format(AppLanguages.Store_AllPacksDescFormat, paid.Count, levels, tagline), "Atkinson", 15, muted: true);
        desc.MaximumWidthRequest = 240;
        desc.HorizontalOptions = LayoutOptions.Start;
        desc.LineHeight = 1.25;
        stack.Children.Add(desc);

        if (Purchases.OwnsAllPacks) {
            stack.Children.Add(PanelLabel(AppLanguages.Store_AllOwned, "AtkinsonBold", 15, muted: false));
        } else {
            string price = Purchases.AllPacksPrice;
            var buy = PriceButton(price, 50, 18, 18, "RoundedExtraBold",
                string.Format(AppLanguages.Store_BuyA11yFormat, AppLanguages.Store_AllPacks, price),
                () => PurchaseSheet.OpenAsync(Sheet, StoreItems.AllPacks(_packs, () => Navigation.PushAsync(PageCache.PacksPage(Navigation)))));
            var row = new HorizontalStackLayout { Spacing = 12 };
            row.Children.Add(buy);
            if (Purchases.Saving(paid.Select(p => p.Info)) is (string separately, int percent)) {
                var compare = new VerticalStackLayout { VerticalOptions = LayoutOptions.Center };
                var strike = PanelLabel(string.Format(AppLanguages.Store_SeparatelyFormat, separately), "Atkinson", 14, muted: true);
                strike.TextDecorations = TextDecorations.Strikethrough;
                compare.Children.Add(strike);
                compare.Children.Add(PanelLabel(string.Format(AppLanguages.Store_SaveFormat, percent), "AtkinsonBold", 14, muted: false));
                row.Children.Add(compare);
            }
            stack.Children.Add(row);
        }

        var panel = new Grid { Padding = 18 };
        View content = panel;
        if (PackArt.Banner(PackCatalog.All[0], new CornerRadius(24, 24, 0, 0), aspect: PackPictures.BannerWidest, maxHeight: 170, artId: "all") is { } banner) {
            // The bundle's banner across the top of the card, the text and price below it on the green.
            panel.Children.Add(stack);
            content = new VerticalStackLayout { Children = { banner, panel } };
        } else {
            panel.Children.Add(Tiles());
            panel.Children.Add(stack);
        }
        var frame = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 24 }, Content = content };
        frame.SetAppThemeColor(Border.BackgroundColorProperty, Sheet.Res("CounterPanelLight"), Sheet.Res("CounterPanelDark"));
        var edge = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 24 }, TranslationY = 4, BackgroundColor = Color.FromArgb("#33000000"), InputTransparent = true };
        return new Grid { Children = { edge, frame } };
    }

    // Without the bundle's banner: three tilted theme tiles in the corner (decoration).
    private static View Tiles() {
        var deco = new HorizontalStackLayout { Spacing = 6, Rotation = -8, Opacity = .9, HorizontalOptions = LayoutOptions.End, VerticalOptions = LayoutOptions.Start, Margin = new Thickness(0, -10, -18, 0), InputTransparent = true };
        foreach (var themeId in new[] { "yoru", "hoshi", "niwa" }) {
            var theme = PackThemes.All.First(t => t.Id == themeId);
            var tile = new Border { WidthRequest = 60, HeightRequest = 60, StrokeThickness = 2, StrokeShape = new RoundRectangle { CornerRadius = 14 } };
            tile.SetAppThemeColor(Border.BackgroundColorProperty, theme.Dark.Floor, theme.Dark.Floor);
            tile.SetAppThemeColor(Border.StrokeProperty, theme.Dark.Goal, theme.Dark.Goal);
            deco.Children.Add(tile);
        }
        AutomationProperties.SetIsInAccessibleTree(deco, false);
        return deco;
    }

    private View Row(LevelPack pack) {
        var info = pack.Info;
        bool owned = Purchases.Owns(info);
        var name = new Label { Text = info.Name, FontFamily = "RoundedExtraBold", FontSize = 17, LineBreakMode = LineBreakMode.TailTruncation };
        name.SetAppThemeColor(Label.TextColorProperty, Sheet.Res("TextLight"), Sheet.Res("TextDark"));
        // "80 levels · Easy · Move the stones…": the design's description slot holds the pack's tagline.
        string meta = string.Format(AppLanguages.Store_MetaFormat, pack.Levels.Count, PackCatalog.Byline(info));
        string tagline = PackCatalog.Tagline(info);
        if (tagline.Length > 0) {
            meta = string.Format(AppLanguages.Store_MetaTaglineFormat, meta, tagline);
        }
        var sub = new Label { Text = meta, FontFamily = "Atkinson", FontSize = 13 };
        sub.SetAppThemeColor(Label.TextColorProperty, Sheet.Res("TextMutedLight"), Sheet.Res("TextMutedDark"));
        var text = new VerticalStackLayout { Spacing = 3, VerticalOptions = LayoutOptions.Center, Children = { name, sub } };

        View action;
        if (owned) {
            var state = new HorizontalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center, Padding = new Thickness(4, 0) };
            var check = new SvgIcon { Source = "ic_check", WidthRequest = 16, HeightRequest = 16, VerticalOptions = LayoutOptions.Center };
            check.SetAppThemeColor(SvgIcon.ColorProperty, Sheet.Res("PositiveLight"), Sheet.Res("PositiveDark"));
            var label = new Label { Text = info.IsFree ? AppLanguages.Store_Free : AppLanguages.Store_Owned, FontFamily = "AtkinsonBold", FontSize = 14, VerticalOptions = LayoutOptions.Center };
            label.SetAppThemeColor(Label.TextColorProperty, Sheet.Res("PositiveLight"), Sheet.Res("PositiveDark"));
            state.Children.Add(check);
            state.Children.Add(label);
            action = state;
        } else {
            string price = Purchases.Price(info);
            action = PriceButton(price, 44, 16, 15, "AtkinsonBold", string.Format(AppLanguages.Store_BuyA11yFormat, info.Name, price),
                () => PurchaseSheet.OpenAsync(Sheet, StoreItems.ForPack(pack, () => Navigation.PushAsync(PageCache.LevelsFor(pack, Navigation)))));
            action.MinimumWidthRequest = 76;
        }

        var grid = new Grid {
            Padding = new Thickness(10, 10, 12, 10),
            ColumnSpacing = 12,
            ColumnDefinitions = new ColumnDefinitionCollection(new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)),
        };
        grid.Add(PackArt.Thumbnail(info, 76, 11, 14, badge: false), 0);
        grid.Add(text, 1);
        grid.Add(action, 2);
        SemanticProperties.SetDescription(text, $"{info.Name}, {meta}");

        // The pack's banner across the top of its card, when it has one: as wide as a banner may be.
        View content = grid;
        if (PackArt.Banner(info, new CornerRadius(19, 19, 0, 0), aspect: PackPictures.BannerWidest, maxHeight: 170) is { } banner) {
            content = new VerticalStackLayout { Children = { banner, grid } };
        }
        var face = new Border { StrokeThickness = 1, StrokeShape = new RoundRectangle { CornerRadius = 20 }, Content = content };
        face.SetAppThemeColor(Border.BackgroundColorProperty, Sheet.Res("SurfaceLight"), Sheet.Res("SurfaceDark"));
        face.SetAppThemeColor(Border.StrokeProperty, Sheet.Res("HairlineLight"), Sheet.Res("HairlineDark"));
        var edge = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 20 }, TranslationY = 3, InputTransparent = true };
        edge.SetAppThemeColor(Border.BackgroundColorProperty, Sheet.Res("HairlineLight"), Sheet.Res("HairlineDark"));
        return new Grid { Children = { edge, face } };
    }

    // A red price button.
    private static PieceButton PriceButton(string price, double height, double radius, double size, string font, string description, Func<Task> action) {
        var label = new Label { Text = price, FontFamily = font, FontSize = size, TextColor = Colors.White, Margin = new Thickness(18, 0), HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        var button = new PieceButton(label, radius, 3) { HeightRequest = height, VerticalOptions = LayoutOptions.Center, Description = description };
        button.Face.StrokeThickness = 0;
        button.Face.SetAppThemeColor(Border.BackgroundColorProperty, Sheet.Res("PrimaryActionLight"), Sheet.Res("PrimaryActionDark"));
        button.Edge.BackgroundColor = Color.FromArgb("#38000000");
        button.Activated += async (_, _) => await action();
        return button;
    }

    private static Label PanelLabel(string text, string font, double size, bool muted, double spacing = 0) {
        var label = new Label { Text = text, FontFamily = font, FontSize = size, CharacterSpacing = spacing };
        label.SetAppThemeColor(Label.TextColorProperty,
            Sheet.Res(muted ? "CounterPanelLabelLight" : "CounterPanelTextLight"), Sheet.Res(muted ? "CounterPanelLabelDark" : "CounterPanelTextDark"));
        return label;
    }

    // The offline state (StoreOffline.dc.html): the mascot with a cloud, Try again, a way to the owned packs, and when
    // the store was last asked.
    private View Offline() {
        bool dark = Application.Current?.RequestedTheme == AppTheme.Dark;
        var mascot = new SvgIcon {
            Folder = "mascot",
            Source = dark ? "mascot_idle_down_dark" : "mascot_idle_down_light",
            Tinted = false,
            WidthRequest = 120,
            HeightRequest = 120,
        };
        var cloud = new SvgIcon { Source = "ic_cloud_off", WidthRequest = 22, HeightRequest = 22, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        cloud.SetAppThemeColor(SvgIcon.ColorProperty, Sheet.Res("TextMutedLight"), Sheet.Res("TextMutedDark"));
        var badge = new Border {
            WidthRequest = 44,
            HeightRequest = 44,
            StrokeThickness = 0,
            StrokeShape = new Ellipse(),
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.Start,
            Margin = new Thickness(0, -6, -18, 0),
            Content = cloud,
        };
        badge.SetAppThemeColor(Border.BackgroundColorProperty, Sheet.Res("SurfaceLight"), Sheet.Res("SurfaceDark"));
        var art = new Grid { WidthRequest = 120, HeightRequest = 120, HorizontalOptions = LayoutOptions.Center, Children = { mascot, badge } };
        AutomationProperties.SetIsInAccessibleTree(art, false);

        var title = new Label { Text = AppLanguages.Store_OfflineTitle, FontFamily = "RoundedExtraBold", FontSize = 26, HorizontalTextAlignment = TextAlignment.Center }.Capped(1.3);
        title.SetAppThemeColor(Label.TextColorProperty, Sheet.Res("TextLight"), Sheet.Res("TextDark"));
        SemanticProperties.SetHeadingLevel(title, SemanticHeadingLevel.Level2);
        var text = new Label { Text = AppLanguages.Store_OfflineText, FontFamily = "Atkinson", FontSize = 16, LineHeight = 1.3, HorizontalTextAlignment = TextAlignment.Center };
        text.SetAppThemeColor(Label.TextColorProperty, Sheet.Res("TextMutedLight"), Sheet.Res("TextMutedDark"));

        var retry = Sheet.PrimaryButton(AppLanguages.Common_TryAgain, "ic_refresh", Purchases.RefreshAsync);
        retry.HorizontalOptions = LayoutOptions.Center;
        retry.WidthRequest = 220;   // the button does not size to its content when centred
        var packsLabel = new Label { Text = AppLanguages.Store_GoToPacks, FontFamily = "AtkinsonBold", FontSize = 16, TextDecorations = TextDecorations.Underline, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        packsLabel.SetAppThemeColor(Label.TextColorProperty, Sheet.Res("TextLight"), Sheet.Res("TextDark"));
        var packsHit = new Button { BackgroundColor = Colors.Transparent, BorderWidth = 0, Opacity = .011, Padding = 0, Text = "" };
        SemanticProperties.SetDescription(packsHit, AppLanguages.Store_GoToPacks);
        packsHit.Clicked += async (_, _) => await Navigation.PushAsync(PageCache.PacksPage(Navigation));
        var packs = new Grid { HeightRequest = 44, HorizontalOptions = LayoutOptions.Center, Children = { packsLabel, packsHit } };

        var center = new VerticalStackLayout {
            Spacing = 16,
            Padding = new Thickness(32, 0),
            VerticalOptions = LayoutOptions.Center,
            Children = { art, title, text, retry, packs },
        };

        var info = new SvgIcon { Source = "ic_info", WidthRequest = 20, HeightRequest = 20, VerticalOptions = LayoutOptions.Center };
        info.SetAppThemeColor(SvgIcon.ColorProperty, Sheet.Res("TextMutedLight"), Sheet.Res("TextMutedDark"));
        _offlineNote = new Label { FontFamily = "Atkinson", FontSize = 14, VerticalOptions = LayoutOptions.Center };
        _offlineNote.SetAppThemeColor(Label.TextColorProperty, Sheet.Res("TextMutedLight"), Sheet.Res("TextMutedDark"));
        var noteRow = new Grid { ColumnSpacing = 12, ColumnDefinitions = new ColumnDefinitionCollection(new(GridLength.Auto), new(GridLength.Star)) };
        noteRow.Add(info, 0);
        noteRow.Add(_offlineNote, 1);
        var note = new Border { StrokeThickness = 1, StrokeShape = new RoundRectangle { CornerRadius = 16 }, Padding = new Thickness(16, 12), Margin = new Thickness(16, 0, 16, 16), Content = noteRow };
        note.SetAppThemeColor(Border.BackgroundColorProperty, Sheet.Res("SurfaceLight"), Sheet.Res("SurfaceDark"));
        note.SetAppThemeColor(Border.StrokeProperty, Sheet.Res("HairlineLight"), Sheet.Res("HairlineDark"));

        var page = new Grid { RowDefinitions = new RowDefinitionCollection(new(GridLength.Star), new(GridLength.Auto)) };
        page.Add(center, 0, 0);
        page.Add(note, 0, 1);
        return page;
    }

    private void UpdateOfflineNote() {
        if (_offlineNote == null) {
            return;
        }
        int minutes = Purchases.LastChecked is { } at ? (int)(DateTime.Now - at).TotalMinutes : 0;
        _offlineNote.Text = minutes switch {
            < 1 => AppLanguages.Store_OfflineCheckedNow,
            1 => AppLanguages.Store_OfflineCheckedOne,
            _ => string.Format(AppLanguages.Store_OfflineCheckedFormat, minutes),
        };
    }

    // Restore (both stores): Android asks Play for the owned products (the same as the refresh at start), iOS asks the
    // App Store to restore earlier purchases.
    private async void OnRestore(object? sender, EventArgs e) {
        if (_restoring) {
            return;
        }
        _restoring = true;
        try {
            var result = await Purchases.RestoreAsync();
            if (result == PurchaseResult.Cancelled) {
                return;
            }
            var page = result == PurchaseResult.Bought
                ? Sheet.Page(Sheet.Header(AppLanguages.Store_Restored, mascot: true), Sheet.PrimaryButton(AppLanguages.Common_Ok, null, Sheet.CloseAsync))
                : Sheet.Page(Sheet.Header(AppLanguages.Purchase_OfflineTitle, AppLanguages.Purchase_OfflineText), Sheet.PrimaryButton(AppLanguages.Common_Ok, null, Sheet.CloseAsync));
            await Sheet.ShowAsync(page);
        } finally {
            _restoring = false;
        }
    }
}
