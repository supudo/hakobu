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
                    Control(v => {
                        AppSettings.ReduceMotion = v;
                        sheet.ReduceMotion = v;
                    }, () => AppSettings.ReduceMotion))),
            Sheet.Caption(AppLanguages.Settings_Appearance),
            Sheet.Group(
                Sheet.SegmentRow("ic_moon", AppLanguages.Settings_LightOrDark, themes, theme, i =>
                    AppSettings.Appearance = i switch {
                        0 => Appearance.Light,
                        1 => Appearance.Dark,
                        _ => Appearance.System,
                    }),
                BoardStyleRow()),
            // From Home (close) the sheet has no other way to the credits.
            close ? Sheet.Caption(AppLanguages.Settings_About) : new ContentView { IsVisible = false },
            close ? Sheet.Group(Sheet.RowButton("ic_heart", AppLanguages.Menu_Credits,
                () => sheet.SwapAsync(Credits(sheet, () => sheet.SwapAsync(Settings(sheet, back, close)))))) : new ContentView { IsVisible = false });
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
