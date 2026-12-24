namespace Hakobu.Screens;

using Microsoft.Maui.Controls.Shapes;

// What a purchase sheet sells, and where its last button leads once it is bought.
public sealed record PurchaseItem(string ProductId, string Title, string Subtitle, string Price, PackInfo Art, string After, string Go, Func<Task> GoAction);

// The purchase dialog (Store.dc.html sheet, PurchaseStates.dc.html), one state at a time in the in-app
// Sheet: confirm, purchasing, done, pending, already owned, failed, offline. While the store works the sheet can be hidden (Hide, the
// scrim, Back): the purchase goes on, and the pack unlocks through Purchases.Changed without a sheet.
public static class PurchaseSheet {
    public static Task OpenAsync(Sheet sheet, PurchaseItem item) {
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
        var busy = Busy(sheet, item);
        // Locked only while the page changes, so a tap can't close the card half way.
        sheet.Locked = true;
        try {
            await sheet.SwapAsync(busy);
        } finally {
            sheet.Locked = false;
        }
        var result = await Purchases.BuyAsync(item.ProductId);
        if (sheet.Shown != busy) {
            // Hidden while the store worked (or the card now shows something else): nothing more to show.
            return;
        }
        await ShowResultAsync(sheet, item, result);
    }

    private static async Task ShowResultAsync(Sheet sheet, PurchaseItem item, PurchaseResult result) {
        switch (result) {
            case PurchaseResult.Bought:
                Sfx.Reward(Sound.Purchase);
                await sheet.SwapAsync(Done(sheet, item));
                SemanticScreenReader.Default.Announce(AppLanguages.Purchase_Done);
                break;
            case PurchaseResult.Pending:
                await sheet.SwapAsync(Pending(sheet, item));
                SemanticScreenReader.Default.Announce($"{AppLanguages.Purchase_PendingTitle}. {AppLanguages.Purchase_PendingText}");
                break;
            case PurchaseResult.AlreadyOwned:
                await sheet.SwapAsync(Owned(sheet, item));
                SemanticScreenReader.Default.Announce(string.Format(AppLanguages.Purchase_OwnedTitleFormat, item.Title));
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

    private static View Busy(Sheet sheet, PurchaseItem item) {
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
        return Sheet.Page(Top(item), Inset(row, new Thickness(16)), Secondary(AppLanguages.Purchase_Hide, sheet.CloseAsync));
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

    // The store waits for the money (Android cash or bank payments, iOS Ask to Buy): the pack unlocks once it is paid,
    // through Purchases.Changed, while the app runs or at a later start.
    private static View Pending(Sheet sheet, PurchaseItem item) {
        var glyph = new SvgIcon { Source = "ic_clock", WidthRequest = 22, HeightRequest = 22, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        Sheet.Themed(glyph, SvgIcon.ColorProperty, "Warning");
        var well = Circle(glyph);
        Sheet.Themed(well, Border.BackgroundColorProperty, "WarningBackground");
        return Sheet.Page(
            Top(item),
            Inset(Row(well, Message(AppLanguages.Purchase_PendingTitle, AppLanguages.Purchase_PendingText)), new Thickness(14)),
            Secondary(AppLanguages.Common_Ok, sheet.CloseAsync));
    }

    // The account bought it before (Google Play's "already owned"): nothing to pay, Restore unlocks it here.
    private static View Owned(Sheet sheet, PurchaseItem item) {
        var glyph = new SvgIcon { Source = "ic_refresh", WidthRequest = 22, HeightRequest = 22, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        Sheet.Themed(glyph, SvgIcon.ColorProperty, "TextMuted");
        var well = Circle(glyph);
        Sheet.Themed(well, Border.BackgroundColorProperty, "SurfaceInset");
        return Sheet.Page(
            Top(item),
            Inset(Row(well, Message(string.Format(AppLanguages.Purchase_OwnedTitleFormat, item.Title), AppLanguages.Purchase_OwnedText)), new Thickness(14)),
            Sheet.PrimaryButton(AppLanguages.Store_Restore, null, () => RestoreAsync(sheet, item)),
            Secondary(AppLanguages.Common_Close, sheet.CloseAsync));
    }

    // Restore from the already-owned state: done once the item is owned here; otherwise not found (the store answered
    // without it: another account, or the payment still pending) or offline, both with Try again restoring again.
    private static async Task RestoreAsync(Sheet sheet, PurchaseItem item) {
        sheet.Locked = true;
        PurchaseResult result;
        try {
            await sheet.SwapAsync(Waiting(item, AppLanguages.Purchase_Restoring));
            result = await Purchases.RestoreAsync();
        } finally {
            sheet.Locked = false;
        }
        if (result == PurchaseResult.Bought && Purchases.OwnsProduct(item.ProductId)) {
            await ShowResultAsync(sheet, item, PurchaseResult.Bought);
        } else if (result == PurchaseResult.Cancelled) {
            await ShowResultAsync(sheet, item, PurchaseResult.AlreadyOwned);
        } else if (result == PurchaseResult.Bought) {
            await sheet.SwapAsync(Problem(sheet, item, "ic_warn", warning: true,
                AppLanguages.Purchase_NotFoundTitle, AppLanguages.Purchase_NotFoundText, AppLanguages.Common_Close, () => RestoreAsync(sheet, item)));
        } else {
            await sheet.SwapAsync(Problem(sheet, item, "ic_cloud_off", warning: false,
                AppLanguages.Purchase_OfflineTitle, AppLanguages.Purchase_OfflineText, AppLanguages.Common_Close, () => RestoreAsync(sheet, item)));
        }
    }

    private static View Waiting(PurchaseItem item, string text) {
        var spinner = new ActivityIndicator { IsRunning = true, WidthRequest = 24, HeightRequest = 24, VerticalOptions = LayoutOptions.Center };
        Sheet.Themed(spinner, ActivityIndicator.ColorProperty, "PrimaryAction");
        var title = new Label { Text = text, FontFamily = "AtkinsonBold", FontSize = 15, VerticalOptions = LayoutOptions.Center };
        Sheet.Themed(title, Label.TextColorProperty, "Text");
        var row = new Grid { ColumnSpacing = 12, ColumnDefinitions = new ColumnDefinitionCollection(new(GridLength.Auto), new(GridLength.Star)) };
        row.Add(spinner, 0);
        row.Add(title, 1);
        SemanticProperties.SetDescription(row, text);
        return Sheet.Page(Top(item), Inset(row, new Thickness(16)));
    }

    // retry: Try again (buying again unless given).
    private static View Problem(Sheet sheet, PurchaseItem item, string icon, bool warning, string title, string text, string dismiss, Func<Task>? retry = null) {
        var glyph = new SvgIcon { Source = icon, WidthRequest = 22, HeightRequest = 22, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        Sheet.Themed(glyph, SvgIcon.ColorProperty, warning ? "Warning" : "TextMuted");
        var well = Circle(glyph);
        Sheet.Themed(well, Border.BackgroundColorProperty, warning ? "WarningBackground" : "SurfaceInset");
        return Sheet.Page(
            Top(item),
            Inset(Row(well, Message(title, text)), new Thickness(14)),
            Sheet.PrimaryButton(AppLanguages.Common_TryAgain, null, retry ?? (() => BuyAsync(sheet, item))),
            Secondary(dismiss, sheet.CloseAsync));
    }

#if DEBUG
    // Settings › About "Purchase states" (Debug only): each state of the sheet for the Yoru pack, without a store, to
    // check against the design's purchase-states board.
    public static View DebugStates(Sheet sheet, Func<Task> back) {
        var info = PackCatalog.Get("yoru");
        var item = new PurchaseItem(
            info.ProductId!,
            info.Name,
            string.Format(AppLanguages.Store_MetaFormat, info.LevelCount, PackCatalog.DifficultyName(info.Difficulty)),
            Purchases.Price(info),
            info,
            string.Format(AppLanguages.Purchase_DoneLevelsFormat, info.LevelCount),
            string.Format(AppLanguages.Purchase_PlayFormat, info.Name),
            () => Task.CompletedTask);
        return Sheet.Page(
            Sheet.BackHeader("Purchase states", AppLanguages.Common_Back, back),
            Sheet.Group(
                Sheet.LinkRow("ic_bag", "Confirm", "Debug only", () => sheet.SwapAsync(Confirm(sheet, item))),
                Sheet.LinkRow("ic_refresh", "Purchasing", "Debug only", () => sheet.SwapAsync(Busy(sheet, item))),
                Sheet.LinkRow("ic_clock", "Pending", "Debug only", () => ShowResultAsync(sheet, item, PurchaseResult.Pending)),
                Sheet.LinkRow("ic_check", "Done", "Debug only", () => ShowResultAsync(sheet, item, PurchaseResult.Bought)),
                Sheet.LinkRow("ic_refresh", "Already owned", "Debug only", () => ShowResultAsync(sheet, item, PurchaseResult.AlreadyOwned)),
                Sheet.LinkRow("ic_warn", "Failed", "Debug only", () => ShowResultAsync(sheet, item, PurchaseResult.Failed)),
                Sheet.LinkRow("ic_cloud_off", "Offline", "Debug only", () => ShowResultAsync(sheet, item, PurchaseResult.Unavailable))));
    }
#endif

    // The pack picture, the item's name and what it is.
    private static View Top(PurchaseItem item) {
        var title = new Label { Text = item.Title, FontFamily = "RoundedExtraBold", FontSize = 20 };
        Sheet.Themed(title, Label.TextColorProperty, "Text");
        SemanticProperties.SetHeadingLevel(title, SemanticHeadingLevel.Level1);
        var sub = new Label { Text = item.Subtitle, FontFamily = "Atkinson", FontSize = 14 };
        Sheet.Themed(sub, Label.TextColorProperty, "TextMuted");
        var text = new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center, Children = { title, sub } };
        return Row(PackArt.Thumbnail(item.Art, 64, 9, 16, badge: false, artId: item.ProductId == PackCatalog.AllPacksProductId ? "all" : null), text);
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
        var label = new Label { Text = text, FontFamily = "AtkinsonBold", FontSize = 16, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center }
            .Capped(1.4);   // a 50 pt button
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
