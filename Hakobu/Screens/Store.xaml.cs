namespace Hakobu.Screens;

using System.Globalization;
using Hakobu.Theming;
using Microsoft.Maui.Controls.Shapes;

// The store (Store.dc.html): the All packs bundle, then every level pack with its price or "Owned".
// The design's hint packs and tips are left out: hints are free, and the base app has no other purchases.
// The page is kept for later visits (PageCache), which rebuild the list only when something on it changed.
public partial class Store : ContentPage, PageCache.IReopenable {
    private IReadOnlyList<LevelPack> _packs = [];
    private string _key = "";   // what the list shows, to rebuild it only when that changes
    private bool _reopened;
    private string? _offer;   // a pack a link asked for: its purchase card opens once the page is shown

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
        await Art.LoadAsync(_packs.Select(p => p.Theme.Id));
        Refresh();
        if (_reopened) {
            _reopened = false;
            await Scroller.ScrollToAsync(0, 0, false);
        }
        if (_offer != null && _packs.FirstOrDefault(p => p.Id == _offer) is { } pack && !Purchases.Owns(pack.Info) && !Sheet.IsVisible) {
            Sheet.ReduceMotion = AppSettings.ReduceMotion;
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
        string key = $"{Purchases.OwnsAllPacks}:{Purchases.AllPacksPrice}|{Application.Current?.RequestedTheme}|"
            + string.Join(",", _packs.Select(p => $"{p.Id}:{Purchases.Owns(p.Info)}:{Purchases.Price(p.Info)}"));
        if (key == _key) {
            return;
        }
        _key = key;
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
            if (Saving(paid, price) is (string separately, int percent)) {
                var compare = new VerticalStackLayout { VerticalOptions = LayoutOptions.Center };
                var strike = PanelLabel(string.Format(AppLanguages.Store_SeparatelyFormat, separately), "Atkinson", 14, muted: true);
                strike.TextDecorations = TextDecorations.Strikethrough;
                compare.Children.Add(strike);
                compare.Children.Add(PanelLabel(string.Format(AppLanguages.Store_SaveFormat, percent), "AtkinsonBold", 14, muted: false));
                row.Children.Add(compare);
            }
            stack.Children.Add(row);
        }

        // Three tilted theme tiles in the corner (decoration).
        var deco = new HorizontalStackLayout { Spacing = 6, Rotation = -8, Opacity = .9, HorizontalOptions = LayoutOptions.End, VerticalOptions = LayoutOptions.Start, Margin = new Thickness(0, -10, -18, 0), InputTransparent = true };
        foreach (var themeId in new[] { "yoru", "hoshi", "niwa" }) {
            var theme = PackThemes.All.First(t => t.Id == themeId);
            var tile = new Border { WidthRequest = 60, HeightRequest = 60, StrokeThickness = 2, StrokeShape = new RoundRectangle { CornerRadius = 14 } };
            tile.SetAppThemeColor(Border.BackgroundColorProperty, theme.Dark.Floor, theme.Dark.Floor);
            tile.SetAppThemeColor(Border.StrokeProperty, theme.Dark.Goal, theme.Dark.Goal);
            deco.Children.Add(tile);
        }
        AutomationProperties.SetIsInAccessibleTree(deco, false);

        var panel = new Grid { Padding = 18 };
        panel.Children.Add(deco);
        panel.Children.Add(stack);
        var frame = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 24 }, Content = panel };
        frame.SetAppThemeColor(Border.BackgroundColorProperty, Sheet.Res("CounterPanelLight"), Sheet.Res("CounterPanelDark"));
        var edge = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 24 }, TranslationY = 4, BackgroundColor = Color.FromArgb("#33000000"), InputTransparent = true };
        return new Grid { Children = { edge, frame } };
    }

    // The packs' prices added up, and how much the bundle saves, when the prices can be read.
    private static (string, int)? Saving(List<LevelPack> paid, string bundle) {
        if (!TryPrice(bundle, out string symbol, out decimal total)) {
            return null;
        }
        decimal sum = 0;
        foreach (var pack in paid) {
            if (!TryPrice(Purchases.Price(pack.Info), out _, out decimal one)) {
                return null;
            }
            sum += one;
        }
        if (sum <= total) {
            return null;
        }
        return ($"{symbol}{sum.ToString("0.00", CultureInfo.InvariantCulture)}", (int)Math.Round((1 - total / sum) * 100));
    }

    private static bool TryPrice(string text, out string symbol, out decimal value) {
        symbol = new string([.. text.TakeWhile(c => !char.IsDigit(c))]);
        return decimal.TryParse(text[symbol.Length..], NumberStyles.Number, CultureInfo.InvariantCulture, out value);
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

        var face = new Border { StrokeThickness = 1, StrokeShape = new RoundRectangle { CornerRadius = 20 }, Content = grid };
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

    private async void OnRestore(object? sender, EventArgs e) {
        Sheet.ReduceMotion = AppSettings.ReduceMotion;
        bool ok = await Purchases.RestoreAsync();
        var page = ok
            ? Sheet.Page(Sheet.Header(AppLanguages.Store_Restored, mascot: true), Sheet.PrimaryButton(AppLanguages.Common_Ok, null, Sheet.CloseAsync))
            : Sheet.Page(Sheet.Header(AppLanguages.Purchase_OfflineTitle, AppLanguages.Purchase_OfflineText), Sheet.PrimaryButton(AppLanguages.Common_Ok, null, Sheet.CloseAsync));
        await Sheet.ShowAsync(page);
    }
}
