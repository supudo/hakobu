namespace Hakobu.Screens;

using Hakobu.Rendering;
using Hakobu.Theming;
using Microsoft.Maui.Controls.Shapes;

// Dialog pages shared by several screens (shown in a Sheet): settings and credits.
// back returns to the page that opened them, or closes the sheet (close: true shows an X).
public static class SheetPages {
    public static View Settings(Sheet sheet, Func<Task> back, bool close = false) {
        // A control can refuse to turn off (the last one on): the row shows what was kept.
        static Func<bool, bool> Control(Action<bool> set, Func<bool> get) => value => {
            set(value);
            return get();
        };
        var note = Sheet.Note(AppLanguages.Settings_ControlsNote);
        Func<bool, bool> Checked(Func<bool, bool> change) => value => {
            bool kept = change(value);
            bool refused = kept != value;
            note.FontFamily = refused ? "AtkinsonBold" : "Atkinson";
            note.SetAppThemeColor(Label.TextColorProperty,
                Sheet.Res(refused ? "WarningLight" : "TextMutedLight"), Sheet.Res(refused ? "WarningDark" : "TextMutedDark"));
            return kept;
        };
        string[] themes = [AppLanguages.Theme_Light, AppLanguages.Theme_Dark, AppLanguages.Theme_System];
        int theme = AppSettings.Appearance switch {
            Appearance.Light => 0,
            Appearance.Dark => 1,
            _ => 2,
        };
        return Sheet.Page(
            Sheet.BackHeader(AppLanguages.Pause_Settings, close ? AppLanguages.Common_Close : AppLanguages.Common_Back, back, close ? "ic_x" : "ic_back"),
            Sheet.Caption(AppLanguages.Settings_SoundAndFeel),
            Sheet.Group(
                Sheet.SwitchRow("ic_sound", AppLanguages.Settings_SoundEffects, AppLanguages.Settings_SoundEffectsDesc, AppSettings.SoundEffects,
                    Control(v => AppSettings.SoundEffects = v, () => AppSettings.SoundEffects)),
                Sheet.SwitchRow("ic_haptic", AppLanguages.Settings_Haptics, AppLanguages.Settings_HapticsDesc, AppSettings.Haptics,
                    Control(v => AppSettings.Haptics = v, () => AppSettings.Haptics))),
            Sheet.Caption(AppLanguages.Settings_Controls),
            Sheet.Group(
                Sheet.SwitchRow("ic_swipe", AppLanguages.Settings_Swipe, AppLanguages.Settings_SwipeDesc, AppSettings.Swipe,
                    Checked(Control(v => AppSettings.Swipe = v, () => AppSettings.Swipe))),
                Sheet.SwitchRow("ic_tap", AppLanguages.Settings_TapToWalk, AppLanguages.Settings_TapToWalkDesc, AppSettings.TapToWalk,
                    Checked(Control(v => AppSettings.TapToWalk = v, () => AppSettings.TapToWalk))),
                Sheet.SwitchRow("ic_box", AppLanguages.Settings_TapToPush, AppLanguages.Settings_TapToPushDesc, AppSettings.TapToPush,
                    Checked(Control(v => AppSettings.TapToPush = v, () => AppSettings.TapToPush))),
                Sheet.SwitchRow("ic_dpad", AppLanguages.Settings_Arrows, AppLanguages.Settings_ArrowsDesc, AppSettings.Arrows,
                    Checked(Control(v => AppSettings.Arrows = v, () => AppSettings.Arrows))),
                Sheet.SwitchRow("ic_hand", AppLanguages.Settings_LeftHanded, AppLanguages.Settings_LeftHandedDesc, AppSettings.LeftHanded,
                    Control(v => AppSettings.LeftHanded = v, () => AppSettings.LeftHanded))),
            note,
            Sheet.Caption(AppLanguages.Settings_Gameplay),
            Sheet.Group(
                Sheet.SwitchRow("ic_warn", AppLanguages.Settings_Stuck, AppLanguages.Settings_StuckDesc, AppSettings.StuckWarning,
                    Control(v => AppSettings.StuckWarning = v, () => AppSettings.StuckWarning)),
                Sheet.SwitchRow("ic_eye", AppLanguages.Settings_ReduceMotion, AppLanguages.Settings_ReduceMotionDesc, AppSettings.ReduceMotion,
                    Control(v => AppSettings.ReduceMotion = v, () => AppSettings.ReduceMotion),
                    () => AppSettings.SystemReducesMotion, AppLanguages.Settings_ReduceMotionSystem)),
            Sheet.Caption(AppLanguages.Settings_Appearance),
            Sheet.Group(
                Sheet.SegmentRow("ic_moon", AppLanguages.Settings_LightOrDark, themes, theme, i =>
                    AppSettings.Appearance = i switch {
                        0 => Appearance.Light,
                        1 => Appearance.Dark,
                        _ => Appearance.System,
                    }),
                BoardStyleRow(),
                AppIcons.Offered
                    ? Sheet.ValueRow("ic_star", AppLanguages.Settings_AppIcon, AppIcons.Current.Name,
                        () => sheet.SwapAsync(AppIconPage(sheet, () => sheet.SwapAsync(Settings(sheet, back, close)))))
                    : new ContentView { IsVisible = false }),
            // From Home (close) the sheet has no other way to the credits; the pause card has its own How to play row.
            close ? Sheet.Caption(AppLanguages.Settings_About) : new ContentView { IsVisible = false },
            close ? About(sheet, () => sheet.SwapAsync(Settings(sheet, back, close))) : new ContentView { IsVisible = false });
    }

    // Settings › About: How to play, Send feedback, Rate Hakobu, Credits (and, in Debug builds, the test rows).
    private static View About(Sheet sheet, Func<Task> reopen) {
        var rows = new List<View> {
            Sheet.LinkRow("ic_info", AppLanguages.Help_Title, null, () => sheet.SwapAsync(HelpPages.List(sheet, reopen))),
            Sheet.LinkRow("ic_mail", AppLanguages.Settings_SendFeedback, null, () => sheet.SwapAsync(FeedbackPage(sheet, reopen, attach: false))),
        };
        if (StoreReview.RateOffered) {
            // The store page, never the in-app review card: that one is only asked for after a good solve.
            rows.Add(Sheet.LinkRow("ic_star", AppLanguages.Settings_Rate, null, StoreReview.OpenStorePageAsync));
        }
        rows.Add(Sheet.LinkRow("ic_heart", AppLanguages.Menu_Credits, null, () => sheet.SwapAsync(Credits(sheet, reopen))));
#if DEBUG
        // Test rows, never in Release: crash the app (the crash Sheet shows on the next launch) or ask for a review now.
        rows.Add(Sheet.LinkRow("ic_warn", "Crash now (main thread)", "Debug only", () => throw new InvalidOperationException("Test crash on the main thread (Debug)")));
        rows.Add(Sheet.LinkRow("ic_warn", "Crash now (background)", "Debug only", () => {
            new Thread(() => throw new InvalidOperationException("Test crash on a background thread (Debug)")).Start();
            return Task.CompletedTask;
        }));
        rows.Add(Sheet.LinkRow("ic_star", "Ask for a review now", "Debug only", StoreReview.ForceAsync));
        // The daily puzzle widget (Services/WidgetPublisher): move its date a day ahead or back to today, and reach its
        // "nothing left" states. Marking every level solved can't be undone (clear the app's data).
        rows.Add(Sheet.LinkRow("ic_cal", "Daily: next day", $"Debug only · day +{DailyPuzzle.DayOffset}", () => {
            DailyPuzzle.DayOffset++;
            WidgetPublisher.Request(TimeSpan.Zero);
            return reopen();   // the row shows the new offset
        }));
        rows.Add(Sheet.LinkRow("ic_cal", "Daily: back to today", "Debug only", () => {
            DailyPuzzle.DayOffset = 0;
            WidgetPublisher.Request(TimeSpan.Zero);
            return reopen();
        }));
        rows.Add(Sheet.LinkRow("ic_check", "Mark every level solved", "Debug only · can't be undone", async () => {
            foreach (var pack in await LevelLibrary.GetAllAsync()) {
                if (!Purchases.Owns(pack.Info)) {
                    continue;
                }
                for (int i = 0; i < pack.Levels.Count; i++) {
                    if (!Progress.IsSolved(pack.Id, i) && pack.Levels[i].Solution is { } solution) {
                        Progress.RecordSolved(pack.Id, i, solution.Length, solution.Count(char.IsUpper));
                    }
                }
            }
        }));
        rows.Add(Sheet.LinkRow("ic_bag", "Own every pack", "Debug only", Purchases.GrantAllForTesting));
        // The purchase sheet's states and the Store's offline state, without a store or a lost network.
        rows.Add(Sheet.LinkRow("ic_bag", "Purchase states", "Debug only", async () => {
            await Art.LoadAsync(PackCatalog.Get("yoru").Theme.Id);   // the pack picture's tiles
            await sheet.SwapAsync(PurchaseSheet.DebugStates(sheet, reopen));
        }));
        rows.Add(Sheet.LinkRow("ic_cloud_off", "Store: offline", $"Debug only · {(Purchases.DebugOffline ? "on" : "off")}", () => {
            Purchases.DebugOffline = !Purchases.DebugOffline;
            return reopen();   // the row shows the new value
        }));
#if ANDROID
        rows.Add(Sheet.LinkRow("ic_plus", "Widget: add 2 × 2 to home screen", "Debug only", () => Hakobu.Widgets.DailyWidgets.RequestPinAsync(wide: false)));
        rows.Add(Sheet.LinkRow("ic_plus", "Widget: add 4 × 2 to home screen", "Debug only", () => Hakobu.Widgets.DailyWidgets.RequestPinAsync(wide: true)));
#endif
#endif
        return Sheet.Group([.. rows]);
    }

    // Send feedback: what the mail will hold, the crash report switch (when there is a report), and Send.
    // attach is the switch's first value: off from Settings, on from the crash Sheet.
    public static View FeedbackPage(Sheet sheet, Func<Task> back, bool attach, bool close = false) {
        if (!Feedback.CanCompose) {
            return NoMailPage(sheet, back, close);
        }
        var parts = new List<View> {
            Sheet.BackHeader(AppLanguages.Settings_SendFeedback, close ? AppLanguages.Common_Close : AppLanguages.Common_Back, back, close ? "ic_x" : "ic_back"),
            Text(string.Format(AppLanguages.Feedback_Text, Feedback.Address)),
        };
        bool hasLog = CrashLogger.HasLog;
        if (hasLog) {
            parts.Add(Sheet.Group(Sheet.SwitchRow("ic_warn", AppLanguages.Feedback_Attach, AppLanguages.Feedback_AttachDesc, attach, value => {
                attach = value;
                return value;
            })));
        }
        parts.Add(Sheet.PrimaryButton(AppLanguages.Feedback_Send, "ic_mail", async () => {
            bool withReport = hasLog && attach;
            if (await Feedback.ComposeAsync(withReport)) {
                if (withReport) {
                    // The report was offered for sending: the crash Sheet does not ask about it again.
                    CrashLogger.Offered(later: false);
                }
                await back();
            } else {
                await sheet.SwapAsync(NoMailPage(sheet, back, close));
            }
        }));
        return Sheet.Page([.. parts]);
    }

    // No mail app: the address to copy, never a system alert.
    public static View NoMailPage(Sheet sheet, Func<Task> back, bool close = false) {
        var address = new Label { Text = Feedback.Address, FontFamily = "AtkinsonBold", FontSize = 18, HorizontalOptions = LayoutOptions.Center };
        Sheet.Themed(address, Label.TextColorProperty, "Text");
        var copied = Sheet.Note("");
        copied.HorizontalOptions = LayoutOptions.Center;
        return Sheet.Page(
            Sheet.BackHeader(AppLanguages.Settings_SendFeedback, close ? AppLanguages.Common_Close : AppLanguages.Common_Back, back, close ? "ic_x" : "ic_back"),
            Text(AppLanguages.Feedback_NoMail),
            address,
            Sheet.PrimaryButton(AppLanguages.Feedback_Copy, null, async () => {
                await Clipboard.Default.SetTextAsync(Feedback.Address);
                copied.Text = AppLanguages.Feedback_Copied;
                SemanticScreenReader.Announce(AppLanguages.Feedback_Copied);
            }),
            copied);
    }

    // A paragraph of body text in the sheet.
    private static Label Text(string text) {
        var label = new Label { Text = text, FontFamily = "Atkinson", FontSize = 16, LineHeight = 1.3, Margin = new Thickness(4, 0) };
        Sheet.Themed(label, Label.TextColorProperty, "Text");
        return label;
    }

    // The app icon picker: the five icons as the launcher shows them, the current one marked.
    public static View AppIconPage(Sheet sheet, Func<Task> back) {
        var grid = new Grid { ColumnSpacing = 10, RowSpacing = 14, Padding = new Thickness(4, 4, 4, 0) };
        const int Columns = 3;
        for (int c = 0; c < Columns; c++) {
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        }
        var frames = new List<(Border Frame, Label Name, AppIconInfo Icon)>();
        void Paint() {
            string current = AppIcons.Current.Id;
            foreach (var (frame, name, icon) in frames) {
                bool on = icon.Id == current;
                frame.StrokeThickness = on ? 3 : 1;
                Sheet.Themed(frame, Border.StrokeProperty, on ? "PrimaryAction" : "Hairline");
                name.FontFamily = on ? "AtkinsonBold" : "Atkinson";
                Sheet.Themed(name, Label.TextColorProperty, on ? "Text" : "TextMuted");
                SemanticProperties.SetDescription(frame, icon.Name + (on ? ", " + AppLanguages.Common_Selected : ""));
            }
        }
        for (int i = 0; i < AppIcons.All.Length; i++) {
            var icon = AppIcons.All[i];
            // The tile has the iOS corner radius (22 % of its side) in its picture; the frame follows it.
            var picture = new Image {
                Source = ImageSource.FromStream(_ => FileSystem.OpenAppPackageFileAsync(icon.Preview)),
                WidthRequest = 72,
                HeightRequest = 72,
                Aspect = Aspect.AspectFit,
            };
            var clip = new Border {
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 16 },
                WidthRequest = 72,
                HeightRequest = 72,
                HorizontalOptions = LayoutOptions.Center,
                Content = picture,
                InputTransparent = true,
            };
            var frame = new Border {
                StrokeShape = new RoundRectangle { CornerRadius = 21 },
                Padding = 4,
                HorizontalOptions = LayoutOptions.Center,
                Content = clip,
            };
            var name = new Label { Text = icon.Name, FontSize = 14, HorizontalOptions = LayoutOptions.Center };
            AutomationProperties.SetIsInAccessibleTree(name, false);
            var cell = new VerticalStackLayout { Spacing = 6, Children = { frame, name } };
            var tap = new TapGestureRecognizer();
            tap.Tapped += async (_, _) => {
                await AppIcons.SelectAsync(icon.Id);
                Paint();
            };
            frame.GestureRecognizers.Add(tap);
            frames.Add((frame, name, icon));
            grid.Add(cell, i % Columns, i / Columns);
        }
        Paint();
        return Sheet.Page(
            Sheet.BackHeader(AppLanguages.Settings_AppIcon, AppLanguages.Common_Back, back),
            grid,
            DeviceInfo.Platform == DevicePlatform.Android ? Sheet.Note(AppLanguages.Settings_AppIconNote) : new ContentView { IsVisible = false },
            Sheet.PrimaryButton(AppLanguages.Common_Ok, null, back));
    }

    // The board style of the free packs, each choice shown as a small board in that style.
    private static View BoardStyleRow() {
        var styles = PackThemes.BoardStyles;
        var options = styles.Select(t => (t == PackThemes.Kami ? AppLanguages.Theme_Kami : AppLanguages.Theme_Matcha, Preview(t))).ToList();
        int selected = Math.Max(0, styles.ToList().FindIndex(t => t.Id == AppSettings.BoardStyle));
        return Sheet.PictureChoiceRow("ic_grid", AppLanguages.Settings_BoardStyle, AppLanguages.Settings_BoardStyleDesc, options, selected,
            i => AppSettings.BoardStyle = styles[i].Id);
    }

    // A mini board in a theme on the theme's background, drawn once the theme's tiles are loaded.
    private static View Preview(PackTheme theme) {
        var holder = new Border {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            HeightRequest = 96,
            InputTransparent = true,
        };
        holder.SetAppThemeColor(VisualElement.BackgroundColorProperty, theme.Light.Background, theme.Dark.Background);
        AutomationProperties.SetIsInAccessibleTree(holder, false);
        _ = FillAsync();
        return holder;

        async Task FillAsync() {
            await Art.LoadAsync(theme.Id);
            holder.Content = PackArt.MiniBoard(theme, 15);
        }
    }

    public static View Credits(Sheet sheet, Func<Task> back, bool close = false) {
        var text = new Label { Text = AppLanguages.Credits_Text, FontFamily = "Atkinson", FontSize = 15, LineHeight = 1.3 };
        text.SetAppThemeColor(Label.TextColorProperty, Sheet.Res("TextLight"), Sheet.Res("TextDark"));
        return Sheet.Page(
            Sheet.BackHeader(AppLanguages.Menu_Credits, close ? AppLanguages.Common_Close : AppLanguages.Common_Back, back, close ? "ic_x" : "ic_back"),
            text,
            Sheet.PrimaryButton(AppLanguages.Common_Ok, null, back));
    }
}
