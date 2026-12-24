namespace Hakobu.Screens;

using Hakobu.Theming;
using Microsoft.Maui.Controls.Shapes;

// How to play (feature-ideas.md item 21; Mojiri's Help, without its WebView and screen grabs): a topic list and a topic
// page with a back arrow, inside the Sheet like Settings and Credits. Opened from Settings › About and from the pause card
// (back returns to the paused game's card).
// The text is in the resx files (Help_<Topic>_Title, _Line, _Body, _Example): short enough for resource strings, and
// translated with the rest of the app. Numbers are never typed into it: named placeholders such as {unlock} are filled
// from Hakobu.Core/HelpFacts (the game's rules) and from the app at run time (the free pack, the controls that are on, the
// game service). HelpTests guards both languages.
// Five topics show an example board (Hakobu.Core/HelpBoards) drawn with BoardView in the free packs' board style: it plays
// its script on a loop, "Try it" lets the player push the box with arrows, and with reduce motion the board shows the end
// position and steps through one move per tap. The screen reader reads the example's description, not every move.
public static class HelpPages {
    private sealed record Topic(string Icon, string Key, HelpBoard? Board);

    private static readonly Topic[] Topics = [
        new("ic_box", "Goal", HelpBoards.Goal),
        new("ic_swipe", "Moving", HelpBoards.Moving),
        new("ic_undo", "Undo", null),
        new("ic_warn", "Stuck", HelpBoards.Stuck),
        new("ic_hint", "Hints", null),
        new("ic_star", "Stars", HelpBoards.Stars),
        new("ic_reverse", "Reverse", HelpBoards.Reverse),
        new("ic_grid", "Packs", null),
        new("ic_clock", "Progress", null),
        new("ic_trophy", "Achievements", null),
        new("ic_eye", "Access", null),
    ];

    // The topic list. back returns to the page that opened it (close: true shows an X).
    public static View List(Sheet sheet, Func<Task> back, bool close = false) {
        Task Reopen() => sheet.SwapAsync(List(sheet, back, close));
        var rows = Topics.Select(t => Sheet.LinkRow(t.Icon, Text(t, "Title"), Text(t, "Line"),
            async () => await sheet.SwapAsync(await TopicPageAsync(sheet, t, Reopen)))).ToArray();
        return Sheet.Page(
            Sheet.BackHeader(AppLanguages.Help_Title, close ? AppLanguages.Common_Close : AppLanguages.Common_Back, back, close ? "ic_x" : "ic_back"),
            Sheet.Group(rows));
    }

    private static async Task<View> TopicPageAsync(Sheet sheet, Topic topic, Func<Task> back) {
        var facts = await RuntimeFactsAsync();
        var parts = new List<View> { Sheet.BackHeader(Text(topic, "Title"), AppLanguages.Common_Back, back) };
        string body = Text(topic, "Body");
        if (topic.Key == "Achievements" && GameServices.IsAvailable) {
            body += "\n\n" + AppLanguages.Help_Achievements_Service;
        }
        foreach (var paragraph in HelpFacts.Fill(body, facts).Split("\n\n")) {
            var label = new Label { Text = paragraph, FontFamily = "Atkinson", FontSize = 16, LineHeight = 1.3, Margin = new Thickness(4, 0) };
            Sheet.Themed(label, Label.TextColorProperty, "Text");
            parts.Add(label);
        }
        if (topic.Board is { } board) {
            var theme = PackThemes.Get(AppSettings.BoardStyle);
            await Art.LoadAsync(theme.Id);
            if (board.Level.IsReverse) {
                await Art.LoadReverseAsync(theme.Id);
            }
            parts.Add(new Example(sheet, board, theme, Text(topic, "Example")));
        }
        parts.Add(Sheet.PrimaryButton(AppLanguages.Common_Ok, null, back));
        return Sheet.Page([.. parts]);
    }

    private static string Text(Topic topic, string part) => AppLanguages.ResourceManager.GetString($"Help_{topic.Key}_{part}", AppLanguages.Culture) ?? "";

    // The facts known only at run time: the free packs in the app and their levels, the controls that are on, the game service.
    private static async Task<IReadOnlyDictionary<string, string>> RuntimeFactsAsync() {
        var free = (await LevelLibrary.GetAllAsync()).Where(p => p.Info.IsFree).ToList();
        var controls = new List<string>();
        if (AppSettings.Swipe) {
            controls.Add(AppLanguages.Settings_Swipe);
        }
        if (AppSettings.TapToWalk) {
            controls.Add(AppLanguages.Settings_TapToWalk);
        }
        if (AppSettings.TapToPush) {
            controls.Add(AppLanguages.Settings_TapToPush);
        }
        if (AppSettings.Arrows) {
            controls.Add(AppLanguages.Settings_Arrows);
        }
        return new Dictionary<string, string> {
            ["freepack"] = JoinNames(free.Select(p => p.Name).ToList()),
            ["freelevels"] = free.Sum(p => p.Levels.Count).ToString(System.Globalization.CultureInfo.CurrentCulture),
            ["controls"] = string.Join(", ", controls.Select((c, i) => i == 0 ? c : c.ToLower(System.Globalization.CultureInfo.CurrentCulture))),
            ["service"] = GameServices.ServiceName,
        };
    }

    // "Hajime", "Hajime and Ocha", "A, B and C".
    private static string JoinNames(IReadOnlyList<string> names) => names.Count <= 1
        ? string.Join("", names)
        : string.Format(AppLanguages.Common_AndFormat, string.Join(", ", names.Take(names.Count - 1)), names[^1]);

    // An example board: plays its script on a loop (or steps through it with reduce motion), and lets the player try.
    private sealed class Example : VerticalStackLayout {
        private const int Tile = 34;

        private readonly Sheet _sheet;
        private readonly HelpBoard _board;
        private readonly BoardView _view;
        private readonly bool _reduceMotion;
        private readonly HorizontalStackLayout _buttons = new() { Spacing = 10, HorizontalOptions = LayoutOptions.Center };
        private readonly Grid _pad = new() { ColumnSpacing = 6, RowSpacing = 6, HorizontalOptions = LayoutOptions.Center, IsVisible = false };
        private GameState _game;
        private CancellationTokenSource? _loop;
        private bool _trying;
        private int _step;   // reduce motion: the next move of the script to show
        private bool _busy;

        public Example(Sheet sheet, HelpBoard board, PackTheme theme, string description) {
            _sheet = sheet;
            _board = board;
            _reduceMotion = sheet.ReduceMotion;
            Spacing = 10;
            var level = board.Level;
            _game = new GameState(level);
            _view = new BoardView {
                Theme = theme,
                ReduceMotion = _reduceMotion,
                SwipeEnabled = false,
                Inset = new Thickness(0),
                MaxTile = Tile,
                WidthRequest = level.Cols * Tile,
                HeightRequest = level.Rows * Tile,
                HorizontalOptions = LayoutOptions.Center,
                InputTransparent = true,
            };
            // One description of what the example shows; the moves themselves are not announced.
            SemanticProperties.SetDescription(_view, $"{AppLanguages.Help_ExampleA11y}. {description}");
            var frame = new Border {
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 16 },
                Padding = 12,
                Content = _view,
            };
            frame.SetAppThemeColor(VisualElement.BackgroundColorProperty, theme.Light.Background, theme.Dark.Background);
            Children.Add(frame);
            BuildPad();
            Children.Add(_pad);
            Children.Add(_buttons);
            _view.Load(_game);
            Loaded += (_, _) => Start();
            Unloaded += (_, _) => Stop();
        }

        private void Start() {
            _trying = false;
            ShowPad(false);
            if (_reduceMotion) {
                // No loop: the end position, then one move per tap.
                ShowEnd();
                SetButtons((AppLanguages.Help_Step, StepAsync), (AppLanguages.Help_Try, TryAsync));
                return;
            }
            SetButtons((AppLanguages.Help_Try, TryAsync));
            Stop();
            _loop = new CancellationTokenSource();
            _ = LoopAsync(_loop.Token);
        }

        private void Stop() {
            _loop?.Cancel();
            _loop = null;
        }

        private async Task LoopAsync(CancellationToken cancel) {
            try {
                while (!cancel.IsCancellationRequested) {
                    Reset();
                    await Task.Delay(900, cancel);
                    foreach (char c in _board.Script) {
                        await MoveAsync(Lurd(c), char.IsUpper(c));
                        await Task.Delay(320, cancel);
                    }
                    await Task.Delay(1800, cancel);
                }
            } catch (OperationCanceledException) {
                // The page was left, or the player tries it.
            }
        }

        // Reduce motion: the next move of the script, from the start again after the last one.
        private async Task StepAsync() {
            if (_busy) {
                return;
            }
            if (_trying || _step >= _board.Script.Length) {
                _trying = false;
                ShowPad(false);
                Reset();
                return;
            }
            char next = _board.Script[_step++];
            await MoveAsync(Lurd(next), char.IsUpper(next));
        }

        // The player pushes the box with the arrows.
        private Task TryAsync() {
            Stop();
            _trying = true;
            Reset();
            ShowPad(true);
            SetButtons((AppLanguages.Help_Reset, () => {
                Reset();
                return Task.CompletedTask;
            }
            ), (AppLanguages.Help_Watch, () => {
                Start();
                return Task.CompletedTask;
            }
            ));
            return Task.CompletedTask;
        }

        private void ShowPad(bool show) {
            if (_pad.IsVisible != show) {
                _pad.IsVisible = show;
                _sheet.Refit();
            }
        }

        private void Reset() {
            _game = new GameState(_board.Level);
            _step = 0;
            _view.Load(_game);
        }

        private void ShowEnd() {
            _game = new GameState(_board.Level);
            _game.Replay(_board.Script);
            _step = _board.Script.Length;
            _view.Load(_game);
            _view.StuckBoxes = _game.StuckBoxes().ToHashSet();
        }

        // pull: a reverse mode board's pull (grab the box behind, step away). Trying a reverse board with the arrows, a
        // step away from a box beside the player pulls it.
        private async Task MoveAsync(Dir dir, bool? pull = null) {
            if (_busy || _game.IsSolved) {
                return;
            }
            _busy = true;
            try {
                var result = !_game.IsReverse ? _game.Move(dir)
                    : _game.MoveAs(dir, pull ?? _game.HasBox(_game.Player.Step(dir.Opposite())));
                await _view.AnimateAsync(result);
                if (result.Kind is MoveKind.Push or MoveKind.Pull) {
                    _view.StuckBoxes = _game.StuckBoxes().ToHashSet();
                }
                if (result.Solved) {
                    await _view.AnimateSolvedAsync();
                }
            } finally {
                _busy = false;
            }
        }

        private void SetButtons(params (string Text, Func<Task> Action)[] buttons) {
            _buttons.Children.Clear();
            foreach (var (text, action) in buttons) {
                var label = new Label { Text = text, FontFamily = "AtkinsonBold", FontSize = 15, Margin = new Thickness(16, 0), VerticalOptions = LayoutOptions.Center }
                    .Capped(1.4);   // a 44 pt button
                Sheet.Themed(label, Label.TextColorProperty, "SecondaryButtonIcon");
                var button = new PieceButton(label, 16, 3) { HeightRequest = 44, Description = text };
                Sheet.StyleSecondary(button);
                button.Activated += async (_, _) => await action();
                _buttons.Children.Add(button);
            }
        }

        // Four arrows for "Try it".
        private void BuildPad() {
            (Dir dir, int row, int col, string label)[] keys = [
                (Dir.Up, 0, 1, AppLanguages.Pad_Up),
                (Dir.Left, 1, 0, AppLanguages.Pad_Left),
                (Dir.Right, 1, 2, AppLanguages.Pad_Right),
                (Dir.Down, 1, 1, AppLanguages.Pad_Down),
            ];
            foreach (var (dir, row, col, label) in keys) {
                var glyph = new SvgIcon {
                    Source = "ic_chev",
                    HorizontalOptions = LayoutOptions.Center,
                    VerticalOptions = LayoutOptions.Center,
                    Rotation = dir switch { Dir.Up => -90, Dir.Down => 90, Dir.Left => 180, _ => 0 },
                };
                Sheet.Themed(glyph, SvgIcon.ColorProperty, "SecondaryButtonIcon");
                var button = new PieceButton(glyph, 14, 3) { WidthRequest = 46, HeightRequest = 46, Description = label };
                Sheet.StyleSecondary(button);
                button.Activated += async (_, _) => await MoveAsync(dir);
                _pad.Add(button, col, row);
            }
        }

        private static Dir Lurd(char c) => char.ToLowerInvariant(c) switch {
            'l' => Dir.Left,
            'u' => Dir.Up,
            'r' => Dir.Right,
            _ => Dir.Down,
        };
    }
}
