namespace Hakobu.Screens;

using Microsoft.Maui.Controls.Shapes;

// What a purchase sheet sells, and where its last button leads once it is bought.
public sealed record PurchaseItem(string ProductId, string Title, string Subtitle, string Price, PackInfo Art, string After, string Go, Func<Task> GoAction);

// The purchase dialog (Store.dc.html sheet, PurchaseStates.dc.html), one state at a time in the in-app
// Sheet: confirm, purchasing, done, failed, offline. The sheet stays open while the store works.
public static class PurchaseSheet {
    public static Task OpenAsync(Sheet sheet, PurchaseItem item) {
        sheet.ReduceMotion = AppSettings.ReduceMotion;
        return sheet.ShowAsync(Confirm(sheet, item));
    }

    private static View Confirm(Sheet sheet, PurchaseItem item) {
        var label = new Label { Text = AppLanguages.Purchase_OneTime, FontFamily = "Atkinson", FontSize = 15, VerticalOptions = LayoutOptions.Center };
        Sheet.Themed(label, Label.TextColorProperty, "Text");
        var price = new Label { Text = item.Price, FontFamily = "AtkinsonBold", FontSize = 15, VerticalOptions = LayoutOptions.Center };
        Sheet.Themed(price, Label.TextColorProperty, "Text");
        var row = new Grid { ColumnDefinitions = new ColumnDefinitionCollection(new(GridLength.Star), new(GridLength.Auto)) };
        row.Add(label, 0);
        row.Add(price, 1);
        return Sheet.Page(
            Top(item),
            Inset(row, new Thickness(14, 12)),
            Sheet.PrimaryButton(string.Format(AppLanguages.Purchase_BuyFormat, item.Price), null, () => BuyAsync(sheet, item)),
            Secondary(AppLanguages.Common_Cancel, sheet.CloseAsync));
    }

    private static async Task BuyAsync(Sheet sheet, PurchaseItem item) {
        sheet.Locked = true;
        PurchaseResult result;
        try {
            await sheet.SwapAsync(Busy(item));
            result = await Purchases.BuyAsync(item.ProductId);
        } finally {
            sheet.Locked = false;
        }
        switch (result) {
            case PurchaseResult.Bought:
                await sheet.SwapAsync(Done(sheet, item));
                SemanticScreenReader.Default.Announce(AppLanguages.Purchase_Done);
                break;
            case PurchaseResult.Cancelled:
                await sheet.CloseAsync();
                break;
            case PurchaseResult.Failed:
                await sheet.SwapAsync(Problem(sheet, item, "ic_warn", warning: true,
                    AppLanguages.Purchase_FailedTitle, AppLanguages.Purchase_FailedText, AppLanguages.Common_Cancel));
                break;
            default:
                await sheet.SwapAsync(Problem(sheet, item, "ic_cloud_off", warning: false,
                    AppLanguages.Purchase_OfflineTitle, AppLanguages.Purchase_OfflineText, AppLanguages.Common_Close));
                break;
        }
    }

    private static View Busy(PurchaseItem item) {
        var spinner = new ActivityIndicator { IsRunning = true, WidthRequest = 24, HeightRequest = 24, VerticalOptions = LayoutOptions.Center };
        Sheet.Themed(spinner, ActivityIndicator.ColorProperty, "PrimaryAction");
        var title = new Label { Text = AppLanguages.Purchase_Busy, FontFamily = "AtkinsonBold", FontSize = 15 };
        Sheet.Themed(title, Label.TextColorProperty, "Text");
        var note = new Label {
            Text = DeviceInfo.Platform == DevicePlatform.Android ? AppLanguages.Purchase_ConfirmAndroid : AppLanguages.Purchase_ConfirmApple,
            FontFamily = "Atkinson",
            FontSize = 15,
        };
        Sheet.Themed(note, Label.TextColorProperty, "TextMuted");
        var row = new Grid { ColumnSpacing = 12, ColumnDefinitions = new ColumnDefinitionCollection(new(GridLength.Auto), new(GridLength.Star)) };
        row.Add(spinner, 0);
        row.Add(new VerticalStackLayout { Spacing = 2, Children = { title, note } }, 1);
        SemanticProperties.SetDescription(row, $"{AppLanguages.Purchase_Busy} {note.Text}");
        return Sheet.Page(Top(item), Inset(row, new Thickness(16)));
    }

    private static View Done(Sheet sheet, PurchaseItem item) {
        var check = new SvgIcon { Source = "ic_check", Color = Colors.White, WidthRequest = 20, HeightRequest = 20, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        var seal = Circle(check);
        Sheet.Themed(seal, Border.BackgroundColorProperty, "Goal");
        var text = Message(AppLanguages.Purchase_Done, item.After);
        return Sheet.Page(
            Top(item),
            Inset(Row(seal, text), new Thickness(14)),
            Sheet.PrimaryButton(item.Go, "ic_play", async () => {
                await sheet.CloseAsync();
                await item.GoAction();
            }));
    }

    private static View Problem(Sheet sheet, PurchaseItem item, string icon, bool warning, string title, string text, string dismiss) {
        var glyph = new SvgIcon { Source = icon, WidthRequest = 22, HeightRequest = 22, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        Sheet.Themed(glyph, SvgIcon.ColorProperty, warning ? "Warning" : "TextMuted");
        var well = Circle(glyph);
        Sheet.Themed(well, Border.BackgroundColorProperty, warning ? "WarningBackground" : "SurfaceInset");
        return Sheet.Page(
            Top(item),
            Inset(Row(well, Message(title, text)), new Thickness(14)),
            Sheet.PrimaryButton(AppLanguages.Common_TryAgain, null, () => BuyAsync(sheet, item)),
            Secondary(dismiss, sheet.CloseAsync));
    }

    // The pack picture, the item's name and what it is.
    private static View Top(PurchaseItem item) {
        var title = new Label { Text = item.Title, FontFamily = "RoundedExtraBold", FontSize = 20 };
        Sheet.Themed(title, Label.TextColorProperty, "Text");
        SemanticProperties.SetHeadingLevel(title, SemanticHeadingLevel.Level1);
        var sub = new Label { Text = item.Subtitle, FontFamily = "Atkinson", FontSize = 14 };
        Sheet.Themed(sub, Label.TextColorProperty, "TextMuted");
        var text = new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center, Children = { title, sub } };
        return Row(PackArt.Thumbnail(item.Art, 64, 9, 16, badge: false), text);
    }

    private static Grid Row(View lead, View body) {
        var row = new Grid { ColumnSpacing = 14, ColumnDefinitions = new ColumnDefinitionCollection(new(GridLength.Auto), new(GridLength.Star)) };
        row.Add(lead, 0);
        row.Add(body, 1);
        return row;
    }

    private static View Message(string title, string text) {
        var heading = new Label { Text = title, FontFamily = "AtkinsonBold", FontSize = 15 };
        Sheet.Themed(heading, Label.TextColorProperty, "Text");
        var body = new Label { Text = text, FontFamily = "Atkinson", FontSize = 15, LineHeight = 1.2 };
        Sheet.Themed(body, Label.TextColorProperty, "TextMuted");
        return new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center, Children = { heading, body } };
    }

    private static Border Circle(View content) => new() {
        StrokeThickness = 0,
        StrokeShape = new Ellipse(),
        WidthRequest = 44,
        HeightRequest = 44,
        VerticalOptions = LayoutOptions.Center,
        Content = content,
    };

    private static Border Inset(View content, Thickness padding) {
        var box = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 16 }, Padding = padding, Content = content };
        Sheet.Themed(box, Border.BackgroundColorProperty, "SurfaceInset");
        return box;
    }

    private static PieceButton Secondary(string text, Func<Task> action) {
        var label = new Label { Text = text, FontFamily = "AtkinsonBold", FontSize = 16, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        Sheet.Themed(label, Label.TextColorProperty, "SecondaryButtonIcon");
        var button = new PieceButton(label, 18, 3) { HeightRequest = 50, Description = text };
        Sheet.StyleSecondary(button);
        button.Activated += async (_, _) => await action();
        return button;
    }
}

// The purchase sheet items the store sells.
public static class StoreItems {
    public static PurchaseItem ForPack(LevelPack pack, Func<Task> play) {
        var info = pack.Info;
        int count = pack.Levels.Count;
        return new PurchaseItem(
            info.ProductId!,
            info.Name,
            string.Format(AppLanguages.Store_MetaFormat, count, PackCatalog.DifficultyName(info.Difficulty)),
            Purchases.Price(info),
            info,
            string.Format(AppLanguages.Purchase_DoneLevelsFormat, count),
            string.Format(AppLanguages.Purchase_PlayFormat, info.Name),
            play);
    }

    public static PurchaseItem AllPacks(IReadOnlyList<LevelPack> packs, Func<Task> seePacks) {
        var paid = packs.Where(p => !p.Info.IsFree).ToList();
        return new PurchaseItem(
            PackCatalog.AllPacksProductId,
            AppLanguages.Store_AllPacks,
            string.Format(AppLanguages.Store_MetaFormat, paid.Sum(p => p.Levels.Count), string.Join(", ", paid.Select(p => p.Name))),
            Purchases.AllPacksPrice,
            paid.Count > 0 ? paid[^1].Info : PackCatalog.All[0],
            AppLanguages.Purchase_DoneAllPacks,
            AppLanguages.Purchase_SeePacks,
            seePacks);
    }
}
