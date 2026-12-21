namespace Hakobu.Screens;

using System.Diagnostics;
using Hakobu.Animation;

// The gameplay screen. It owns the GameState and the MoveQueue: every input becomes a queued step
// that changes the state through Hakobu.Core, then waits for the board's animation. Game rules never
// live here.
public partial class Play : ContentPage {
    private static readonly string[] IconNames = ["ic_menu", "ic_undo", "ic_redo", "ic_restart", "ic_hint", "ic_x", "ic_warn", "ic_check", "ic_chev", "ic_star"];

    private enum ToastKind { Stuck, Hint, Solved, Info }

    private readonly MoveQueue _queue = new();
    private readonly Stopwatch _elapsed = new();
    private IDispatcherTimer? _clockTimer;
    private IDispatcherTimer? _toastTimer;

    private LevelPack? _pack;
    private int _index;
    private GameState? _game;
    private bool _solving;
    private bool _loaded;
    private Action? _toastAction;
    private ToastKind _toastKind;
    // True while the menu sheet is open: board input and (on Windows) game keys wait.
    private bool _menuOpen;

    private PieceButton _undo = null!, _redo = null!, _restart = null!, _hint = null!, _menu = null!;

    public Play() {
        InitializeComponent();
        BuildButtons();
        BuildPad();

        Board.Swiped += OnSwiped;
        Board.SwipeHeld += OnSwipeHeld;
        Board.TileTapped += OnTileTapped;
        _queue.StepFailed += e => Debug.WriteLine($"Step failed: {e}");
        AppSettings.Changed += ApplySettings;
        if (Application.Current != null) {
            Application.Current.RequestedThemeChanged += (_, _) => Board.InvalidateSurface();
        }
    }

    // ---------------------------------------------------------------------
    // Lifecycle and levels
    // ---------------------------------------------------------------------

    protected override async void OnAppearing() {
        base.OnAppearing();
        Board.Resume();
        if (_loaded) {
            return;
        }
        _loaded = true;
        await SvgCache.PreloadAsync(BoardView.ArtPaths().Concat(IconNames.Select(n => $"Art/icons/{n}.svg")));
        foreach (var icon in this.GetVisualTreeDescendants().OfType<SvgIcon>()) {
            icon.InvalidateSurface();
        }

        _pack = await LevelLibrary.GetMicrobanAsync();
        foreach (var error in _pack.Errors) {
            Debug.WriteLine($"Microban: {error}");
        }
        ApplySettings();
        LoadLevel(Math.Clamp(AppSettings.LastLevelIndex(_pack.Id), 0, _pack.Levels.Count - 1));
#if WINDOWS
        HookKeyboard();
#endif
    }

    protected override void OnDisappearing() {
        base.OnDisappearing();
        Board.Pause();
    }

    // Levels are numbered by their position in the pack file: Microban.skbn has two levels titled 27.
    private void LoadLevel(int index) {
        if (_pack == null) {
            return;
        }
        _queue.Clear();
        int count = _pack.Levels.Count;
        _index = (index % count + count) % count;
        AppSettings.SetLastLevelIndex(_pack.Id, _index);
        var level = _pack.Levels[_index];
        _game = new GameState(level);
        _solving = false;
        _elapsed.Reset();
        PackLabel.Text = _pack.Name.ToUpperInvariant();
        LevelLabel.Text = string.Format(AppLanguages.Play_LevelFormat, _index + 1);
        SemanticProperties.SetDescription(LevelLabel, string.Format(AppLanguages.Play_LevelA11yFormat, _pack.Name, _index + 1, count));
        Board.Load(_game);
        HideToast();
        SetSelection(null);
        BuildPips(level.BoxCount);
        Refresh();
    }

    // Counters, buttons and the screen reader texts, after any change.
    private void Refresh() {
        if (_game == null) {
            return;
        }
        MovesValue.Text = _game.Moves.ToString();
        PushesValue.Text = _game.Pushes.ToString();
        GoalValue.Text = $"{_game.BoxesOnGoals}/{_game.Boxes.Count}";
        UpdateTime();
        UpdatePips();
        _undo.IsEnabled = _game.CanUndo && !_solving;
        _redo.IsEnabled = _game.CanRedo && !_solving;
        _restart.IsEnabled = _game.Moves > 0 && !_solving;
        _hint.IsEnabled = _game.Level.Solution != null && !_game.IsSolved && !_solving;
        SemanticProperties.SetDescription(CounterPanel, string.Format(AppLanguages.Counter_A11yFormat,
            _game.Moves, _game.Pushes, TimeValue.Text, _game.BoxesOnGoals, _game.Boxes.Count));
        // BoardDescriber (Hakobu.Core) speaks English only for now.
        SemanticProperties.SetDescription(Board, string.Format(AppLanguages.Play_BoardA11yFormat, BoardDescriber.Describe(_game)));
    }

    private void UpdateTime() {
        var t = _elapsed.Elapsed;
        TimeValue.Text = t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : $"{(int)t.TotalMinutes}:{t.Seconds:00}";
    }

    private void StartClock() {
        if (_elapsed.IsRunning || _game == null || _game.IsSolved) {
            return;
        }
        _elapsed.Start();
        if (_clockTimer == null) {
            _clockTimer = Dispatcher.CreateTimer();
            _clockTimer.Interval = TimeSpan.FromSeconds(1);
            _clockTimer.Tick += (_, _) => {
                UpdateTime();
                if (!_elapsed.IsRunning) {
                    _clockTimer.Stop();
                }
            };
        }
        _clockTimer.Start();
    }

    // ---------------------------------------------------------------------
    // Steps (all through the move queue, so nothing is dropped and order is kept)
    // ---------------------------------------------------------------------

    private void EnqueueMove(Dir d) => _queue.Enqueue(async () => {
        if (_game == null || _solving || _game.IsSolved) {
            return;
        }
        var r = _game.Move(d);
        if (r.Kind == MoveKind.Blocked) {
            Haptic();
        } else {
            AfterStep(r);
        }
        await Board.AnimateAsync(r);
        if (r.Solved) {
            await OnSolvedAsync();
        }
    });

    private void EnqueueMoves(IEnumerable<Dir> moves) {
        foreach (var d in moves) {
            EnqueueMove(d);
        }
    }

    private void EnqueueUndo() => _queue.Enqueue(async () => {
        if (_game == null || _solving) {
            return;
        }
        var r = _game.Undo();
        if (r == null) {
            return;
        }
        AfterStep(r);
        await Board.AnimateAsync(r);
    });

    private void EnqueueRedo() => _queue.Enqueue(async () => {
        if (_game == null || _solving) {
            return;
        }
        var r = _game.Redo();
        if (r == null) {
            return;
        }
        AfterStep(r);
        await Board.AnimateAsync(r);
        if (r.Solved) {
            await OnSolvedAsync();
        }
    });

    private void AfterStep(MoveResult r) {
        StartClock();
        Board.SetHint(null, null);
        if (Toast.IsVisible && _toastKind != ToastKind.Solved) {
            HideToast();
        }
        if (r.Kind == MoveKind.Push && _game != null) {
            var stuck = AppSettings.StuckWarning ? _game.CornerDeadlocks().ToHashSet() : [];
            Board.StuckBoxes = stuck;
            if (!r.IsUndo && r.BoxIndex is int bi && stuck.Contains(bi)) {
                ShowToast(ToastKind.Stuck, AppLanguages.Play_StuckToast, AppLanguages.Play_Undo, EnqueueUndo);
            }
        }
        Refresh();
    }

    // Solve animation (≈1.2 s), a short toast, then the next level. No results screen in this phase.
    private async Task OnSolvedAsync() {
        if (_game == null) {
            return;
        }
        _solving = true;
        _elapsed.Stop();
        UpdateTime();
        _queue.Clear();
        Refresh();
        SemanticScreenReader.Default.Announce(string.Format(AppLanguages.Play_SolvedAnnounceFormat, _game.Moves, _game.Pushes));
        await Board.AnimateSolvedAsync();
        ShowToast(ToastKind.Solved, string.Format(AppLanguages.Play_SolvedToastFormat, _game.Moves, _game.Pushes, TimeValue.Text), null, null);
        await Task.Delay((int)HakobuDurations.SolvedNextLevelPause);
        LoadLevel(_index + 1);
    }

    private static void Haptic() {
        try {
            HapticFeedback.Default.Perform(HapticFeedbackType.Click);
        } catch {
            // Not supported on this device (Windows).
        }
    }

    // ---------------------------------------------------------------------
    // Input
    // ---------------------------------------------------------------------

    private void OnSwiped(Dir d) {
        if (!AppSettings.Swipe || _menuOpen) {
            return;
        }
        SetSelection(null);
        EnqueueMove(d);
    }

    // Holding after a swipe keeps walking: one more tile only when the queue is empty.
    private void OnSwipeHeld(Dir d) {
        if (AppSettings.Swipe && _queue.IsIdle) {
            EnqueueMove(d);
        }
    }

    private void OnTileTapped(Pos tile) {
        if (_game == null || _solving || _game.IsSolved || _menuOpen) {
            return;
        }
        int box = _game.BoxAt(tile);

        // Tap to push: tap a box to select it, then a target. Plans use the fewest pushes.
        if (AppSettings.TapToPush) {
            if (Board.SelectedBox is int selected) {
                if (box == selected) {
                    SetSelection(null);
                    return;
                }
                if (box >= 0) {
                    SetSelection(box);
                    return;
                }
                RunWhenIdle(() => {
                    var plan = _game.PlanPush(selected, tile);
                    if (plan == null) {
                        Board.ShowCantGo(tile);
                    } else {
                        EnqueueMoves(plan);
                    }
                });
                SetSelection(null);
                return;
            }
            if (box >= 0) {
                SetSelection(box);
                return;
            }
        }

        if (!AppSettings.TapToWalk) {
            return;
        }
        if (box >= 0) {
            // Tapping a box next to the player pushes it once.
            RunWhenIdle(() => {
                foreach (var d in DirExtensions.All) {
                    if (_game.Player.Step(d) == tile) {
                        EnqueueMove(d);
                        return;
                    }
                }
                Board.ShowCantGo(tile);
            });
            return;
        }
        if (!_game.Level.IsFloor(tile)) {
            if (_game.Level.Walls.Contains(tile)) {
                Board.ShowCantGo(tile);
            }
            return;
        }
        RunWhenIdle(() => {
            var path = _game.PathTo(tile);
            if (path == null) {
                Board.ShowCantGo(tile);
            } else {
                EnqueueMoves(path);
            }
        });
    }

    // Plans start from where the player will be once the queued steps are done.
    private void RunWhenIdle(Action plan) {
        if (_queue.IsIdle) {
            plan();
        } else {
            _queue.Enqueue(plan);
        }
    }

    private void SetSelection(int? box) {
        Board.SelectedBox = box;
        SelectToast.IsVisible = box != null;
    }

    private void OnCancelSelection(object? sender, EventArgs e) => SetSelection(null);

    // The next push of the stored solution. No solution, or a position off its path: show nothing.
    private void OnHint() {
        if (_game == null) {
            return;
        }
        var hint = Hints.NextPush(_game, _game.Level.Solution);
        if (hint == null) {
            Board.SetHint(null, null);
            return;
        }
        var walk = _game.PathTo(hint.Stand);
        Board.SetHint(hint, walk);
        var dir = hint.Dir switch {
            Dir.Up => AppLanguages.Dir_Up,
            Dir.Down => AppLanguages.Dir_Down,
            Dir.Left => AppLanguages.Dir_Left,
            _ => AppLanguages.Dir_Right,
        };
        var text = walk is { Count: > 0 }
            ? string.Format(AppLanguages.Play_HintWalkFormat, dir)
            : string.Format(AppLanguages.Play_HintPushFormat, dir);
        ShowToast(ToastKind.Hint, text, null, null);
    }

    private void OnRestart() {
        if (_game == null || _solving) {
            return;
        }
        _queue.Clear();
        _queue.Enqueue(() => {
            _game.Restart();
            _elapsed.Reset();
            Board.Sync();
            HideToast();
            SetSelection(null);
            Refresh();
        });
    }

    // ---------------------------------------------------------------------
    // Toasts
    // ---------------------------------------------------------------------

    private void ShowToast(ToastKind kind, string text, string? action, Action? onAction) {
        _toastKind = kind;
        bool warn = kind == ToastKind.Stuck;
        Toast.SetAppThemeColor(Border.BackgroundColorProperty,
            Res(warn ? "WarningBackgroundLight" : "SurfaceLight"), Res(warn ? "WarningBackgroundDark" : "SurfaceDark"));
        Toast.SetAppThemeColor(Border.StrokeProperty, Res("HairlineLight"), Res("HairlineDark"));
        ToastText.SetAppThemeColor(Label.TextColorProperty, Res("TextLight"), Res("TextDark"));
        ToastIcon.Source = kind switch {
            ToastKind.Stuck => "ic_warn",
            ToastKind.Hint => "ic_hint",
            ToastKind.Solved => "ic_star",
            _ => "ic_check",
        };
        string iconLight = warn ? "WarningLight" : kind == ToastKind.Hint ? "UndoLight" : "PositiveLight";
        string iconDark = warn ? "WarningDark" : kind == ToastKind.Hint ? "UndoDark" : "PositiveDark";
        ToastIcon.SetAppThemeColor(SvgIcon.ColorProperty, Res(iconLight), Res(iconDark));
        ToastText.Text = text;
        ToastAction.Text = action ?? "";
        ToastAction.IsVisible = action != null;
        _toastAction = onAction;
        Toast.IsVisible = true;
        SemanticScreenReader.Default.Announce(text);

        _toastTimer?.Stop();
        if (kind is ToastKind.Info or ToastKind.Solved) {
            _toastTimer ??= CreateToastTimer();
            _toastTimer.Start();
        }
    }

    private IDispatcherTimer CreateToastTimer() {
        var timer = Dispatcher.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(HakobuDurations.Toast);
        timer.IsRepeating = false;
        timer.Tick += (_, _) => HideToast();
        return timer;
    }

    private void HideToast() {
        Toast.IsVisible = false;
        _toastAction = null;
        _toastTimer?.Stop();
    }

    private void OnToastAction(object? sender, EventArgs e) {
        var action = _toastAction;
        HideToast();
        action?.Invoke();
    }

    // Colours are read from the app resources each time (HakobuColors.xaml), never cached.
    private static Color Res(string key) =>
        Application.Current!.Resources.TryGetValue(key, out var value) && value is Color color ? color : Colors.Magenta;

    // ---------------------------------------------------------------------
    // Buttons, arrow pad and pips
    // ---------------------------------------------------------------------

    private static PieceButton SecondaryButton(string icon, double size, double radius, float edge) {
        var glyph = new SvgIcon { Source = icon, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        glyph.SetAppThemeColor(SvgIcon.ColorProperty, Res("SecondaryButtonIconLight"), Res("SecondaryButtonIconDark"));
        var button = new PieceButton(glyph, radius, edge) { WidthRequest = size, HeightRequest = size };
        button.Face.SetAppThemeColor(Border.BackgroundColorProperty, Res("SecondaryButtonLight"), Res("SecondaryButtonDark"));
        button.Face.SetAppThemeColor(Border.StrokeProperty, Res("ButtonEdgeLight"), Res("ButtonEdgeDark"));
        button.Edge.SetAppThemeColor(Border.BackgroundColorProperty, Res("ButtonEdgeLight"), Res("ButtonEdgeDark"));
        return button;
    }

    private static View WithCaption(PieceButton button, string caption) {
        var label = new Label {
            Text = caption,
            FontFamily = "Atkinson",
            FontSize = 12,
            HorizontalTextAlignment = TextAlignment.Center,
        };
        label.SetAppThemeColor(Label.TextColorProperty, Res("TextMutedLight"), Res("TextMutedDark"));
        AutomationProperties.SetIsInAccessibleTree(label, false);
        return new VerticalStackLayout { Spacing = 8, Children = { button, label } };
    }

    private void BuildButtons() {
        _menu = SecondaryButton("ic_menu", 48, 16, 2);
        _menu.Description = AppLanguages.Play_Menu;
        _menu.Hint = AppLanguages.Play_MenuA11yHint;
        _menu.Activated += async (_, _) => await ShowMenuAsync();
        MenuHost.Content = _menu;

        _restart = SecondaryButton("ic_restart", 56, 20, 3);
        _restart.Description = AppLanguages.Play_RestartA11y;
        _restart.Activated += (_, _) => OnRestart();

        _redo = SecondaryButton("ic_redo", 56, 20, 3);
        _redo.Description = AppLanguages.Play_Redo;
        _redo.Activated += (_, _) => EnqueueRedo();

        _hint = SecondaryButton("ic_hint", 56, 20, 3);
        _hint.Description = AppLanguages.Play_Hint;
        _hint.Hint = AppLanguages.Play_HintA11yHint;
        _hint.Activated += (_, _) => OnHint();
        ((SvgIcon)_hint.Face.Content!).SetAppThemeColor(SvgIcon.ColorProperty, Res("UndoLight"), Res("UndoDark"));

        // Undo: the most prominent control, shu red, icon and word. Hold to repeat (380 ms, then 110 ms).
        var undoIcon = new SvgIcon { Source = "ic_undo", VerticalOptions = LayoutOptions.Center };
        undoIcon.SetAppThemeColor(SvgIcon.ColorProperty, Res("UndoTextLight"), Res("UndoTextDark"));
        var undoText = new Label { Text = AppLanguages.Play_Undo, FontFamily = "RoundedExtraBold", FontSize = 18, VerticalOptions = LayoutOptions.Center };
        undoText.SetAppThemeColor(Label.TextColorProperty, Res("UndoTextLight"), Res("UndoTextDark"));
        var undoContent = new HorizontalStackLayout {
            Spacing = 8,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            Children = { undoIcon, undoText },
        };
        _undo = new PieceButton(undoContent, 20, 4) {
            HeightRequest = 56,
            VerticalOptions = LayoutOptions.Start,
            HoldRepeat = true,
            RepeatDelay = HakobuDurations.UndoRepeatDelay,
            RepeatEvery = HakobuDurations.UndoRepeatEvery,
            Description = AppLanguages.Play_Undo,
            Hint = AppLanguages.Play_UndoA11yHint,
        };
        _undo.Face.StrokeThickness = 0;
        _undo.Face.SetAppThemeColor(Border.BackgroundColorProperty, Res("UndoLight"), Res("UndoDark"));
        _undo.Edge.BackgroundColor = Color.FromArgb("#38000000");
        _undo.Activated += (_, _) => {
            // A held button adds a step only when the queue is empty, so releasing stops at once.
            if (_queue.Count == 0) {
                EnqueueUndo();
            }
        };

        ButtonRow.Add(WithCaption(_restart, AppLanguages.Play_Restart), 0);
        ButtonRow.Add(_undo, 1);
        ButtonRow.Add(WithCaption(_redo, AppLanguages.Play_Redo), 2);
        ButtonRow.Add(WithCaption(_hint, AppLanguages.Play_Hint), 3);
    }

    // D-pad of 50 pt buttons: press moves one tile, hold repeats (300 ms, then every 150 ms).
    private void BuildPad() {
        (Dir dir, int row, int col, string label)[] keys = [
            (Dir.Up, 0, 1, AppLanguages.Pad_Up),
            (Dir.Left, 1, 0, AppLanguages.Pad_Left),
            (Dir.Right, 1, 2, AppLanguages.Pad_Right),
            (Dir.Down, 2, 1, AppLanguages.Pad_Down),
        ];
        foreach (var (dir, row, col, label) in keys) {
            var button = SecondaryButton("ic_chev", 50, 16, 3);
            ((SvgIcon)button.Face.Content!).Rotation = dir switch { Dir.Up => -90, Dir.Down => 90, Dir.Left => 180, _ => 0 };
            button.Description = label;
            button.HoldRepeat = true;
            button.RepeatDelay = HakobuDurations.ArrowRepeatDelay;
            button.RepeatEvery = HakobuDurations.ArrowRepeatEvery;
            button.Activated += (_, _) => {
                if (_queue.Count == 0) {
                    SetSelection(null);
                    EnqueueMove(dir);
                }
            };
            Pad.Add(button, col, row);
        }
    }

    private void BuildPips(int count) {
        Pips.Clear();
        Pips.IsVisible = count > 0;
        for (int i = 0; i < Math.Min(count, 4); i++) {
            Pips.Add(new BoxView { CornerRadius = 2, WidthRequest = 7, HeightRequest = 7 }, i % 2, i / 2);
        }
        UpdatePips();
    }

    // Up to four pips; with more than four boxes each pip stands for a quarter of them.
    private void UpdatePips() {
        if (_game == null) {
            return;
        }
        int total = _game.Boxes.Count;
        int lit = total <= 4 ? _game.BoxesOnGoals : (int)Math.Floor(4.0 * _game.BoxesOnGoals / total);
        for (int i = 0; i < Pips.Children.Count; i++) {
            var pip = (BoxView)Pips.Children[i];
            if (i < lit) {
                pip.SetAppThemeColor(BoxView.ColorProperty, Res("UndoLight"), Res("UndoDark"));
            } else {
                pip.SetAppThemeColor(BoxView.ColorProperty, Res("PipEmptyLight"), Res("PipEmptyDark"));
            }
        }
    }

    // ---------------------------------------------------------------------
    // Settings and the temporary menu (Home, level select and Settings come later)
    // ---------------------------------------------------------------------

    private void ApplySettings() {
        Board.SwipeEnabled = AppSettings.Swipe;
        Board.ReduceMotion = AppSettings.ReduceMotion;
        bool large = DeviceInfo.Idiom == DeviceIdiom.Tablet || (DeviceInfo.Idiom == DeviceIdiom.Desktop && Width > 700);
        Board.MaxTile = large ? 84 : 48;
        PadRow.IsVisible = AppSettings.Arrows;
        Pad.HorizontalOptions = AppSettings.LeftHanded ? LayoutOptions.Start : LayoutOptions.End;
        ButtonRow.FlowDirection = AppSettings.LeftHanded ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        if (!AppSettings.TapToPush) {
            SetSelection(null);
        }
        if (_game != null) {
            Board.StuckBoxes = AppSettings.StuckWarning ? _game.CornerDeadlocks().ToHashSet() : [];
        }
        Board.InvalidateSurface();
    }

    protected override void OnSizeAllocated(double width, double height) {
        base.OnSizeAllocated(width, height);
        if (_loaded) {
            ApplySettings();
        }
    }

    private async Task ShowMenuAsync() {
        if (_pack == null) {
            return;
        }
        static string OnOff(bool value) => value ? AppLanguages.Menu_On : AppLanguages.Menu_Off;
        string appearance = AppSettings.Appearance switch {
            Appearance.Light => AppLanguages.Theme_Light,
            Appearance.Dark => AppLanguages.Theme_Dark,
            _ => AppLanguages.Theme_System,
        };
        string next = AppLanguages.Menu_Next;
        string previous = AppLanguages.Menu_Previous;
        string choose = AppLanguages.Menu_Choose;
        string swipe = string.Format(AppLanguages.Menu_SwipeFormat, OnOff(AppSettings.Swipe));
        string walk = string.Format(AppLanguages.Menu_TapToWalkFormat, OnOff(AppSettings.TapToWalk));
        string push = string.Format(AppLanguages.Menu_TapToPushFormat, OnOff(AppSettings.TapToPush));
        string arrows = string.Format(AppLanguages.Menu_ArrowsFormat, OnOff(AppSettings.Arrows));
        string hand = string.Format(AppLanguages.Menu_LeftHandedFormat, OnOff(AppSettings.LeftHanded));
        string motion = string.Format(AppLanguages.Menu_ReduceMotionFormat, OnOff(AppSettings.ReduceMotion));
        string stuck = string.Format(AppLanguages.Menu_StuckWarningFormat, OnOff(AppSettings.StuckWarning));
        string theme = string.Format(AppLanguages.Menu_ThemeFormat, appearance);
        string credits = AppLanguages.Menu_Credits;

        var title = string.Format(AppLanguages.Menu_TitleFormat, _pack.Name, _index + 1, _pack.Levels.Count);
        string? choice;
        _menuOpen = true;
        try {
            choice = await DisplayActionSheetAsync(title, AppLanguages.Menu_Close, null,
                next, previous, choose, swipe, walk, push, arrows, hand, motion, stuck, theme, credits);
        } finally {
            _menuOpen = false;
        }

        if (choice == next) {
            LoadLevel(_index + 1);
        } else if (choice == previous) {
            LoadLevel(_index - 1);
        } else if (choice == choose) {
            var text = await DisplayPromptAsync(AppLanguages.Menu_ChooseTitle,
                string.Format(AppLanguages.Menu_ChoosePromptFormat, _pack.Levels.Count),
                AppLanguages.Common_Ok, AppLanguages.Menu_Close,
                keyboard: Keyboard.Numeric, initialValue: (_index + 1).ToString(), maxLength: 3);
            if (int.TryParse(text, out int n) && n >= 1 && n <= _pack.Levels.Count) {
                LoadLevel(n - 1);
            }
        } else if (choice == swipe) {
            Toggle(() => AppSettings.Swipe = !AppSettings.Swipe, () => AppSettings.Swipe);
        } else if (choice == walk) {
            Toggle(() => AppSettings.TapToWalk = !AppSettings.TapToWalk, () => AppSettings.TapToWalk);
        } else if (choice == push) {
            Toggle(() => AppSettings.TapToPush = !AppSettings.TapToPush, () => AppSettings.TapToPush);
        } else if (choice == arrows) {
            Toggle(() => AppSettings.Arrows = !AppSettings.Arrows, () => AppSettings.Arrows);
        } else if (choice == hand) {
            AppSettings.LeftHanded = !AppSettings.LeftHanded;
        } else if (choice == motion) {
            AppSettings.ReduceMotion = !AppSettings.ReduceMotion;
        } else if (choice == stuck) {
            AppSettings.StuckWarning = !AppSettings.StuckWarning;
        } else if (choice == theme) {
            AppSettings.Appearance = (Appearance)(((int)AppSettings.Appearance + 1) % 3);
        } else if (choice == credits) {
            await DisplayAlertAsync(AppLanguages.Menu_Credits, AppLanguages.Credits_Text, AppLanguages.Common_Ok);
        }
    }

    private void Toggle(Action flip, Func<bool> read) {
        bool before = read();
        flip();
        if (read() == before) {
            ShowToast(ToastKind.Info, AppLanguages.Play_OneControlStaysOn, null, null);
        }
    }

    // ---------------------------------------------------------------------
    // Keyboard (Windows): arrows / WASD move, Z or Backspace undo, Y redo, R restart, H hint
    // ---------------------------------------------------------------------

#if WINDOWS
    private bool _keysHooked;
    // Quick taps are all kept, but a held key (auto-repeat, ~30 a second) must not pile up steps:
    // a key press is dropped only while this many steps already wait. KeyStatus.WasKeyDown can't be
    // used for this: it reports quick taps of the same key (Left, Left) as repeats.
    private const int KeyQueueLimit = 2;

    private void HookKeyboard() {
        if (_keysHooked) {
            return;
        }
        if (Window?.Handler?.PlatformView is not Microsoft.UI.Xaml.Window native || native.Content is not Microsoft.UI.Xaml.UIElement root) {
            return;
        }
        _keysHooked = true;
        // Preview (tunnelling) so the arrows reach the game before focus navigation takes them.
        root.AddHandler(Microsoft.UI.Xaml.UIElement.PreviewKeyDownEvent,
            new Microsoft.UI.Xaml.Input.KeyEventHandler(OnKeyDown), handledEventsToo: true);

    }

    private void OnKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e) {
        if (_menuOpen) {
            return; // the menu sheet has the keys
        }
        bool full = _queue.Count >= KeyQueueLimit;
        Dir? dir = e.Key switch {
            Windows.System.VirtualKey.Up or Windows.System.VirtualKey.W => Dir.Up,
            Windows.System.VirtualKey.Down or Windows.System.VirtualKey.S => Dir.Down,
            Windows.System.VirtualKey.Left or Windows.System.VirtualKey.A => Dir.Left,
            Windows.System.VirtualKey.Right or Windows.System.VirtualKey.D => Dir.Right,
            _ => null,
        };
        if (dir is Dir d) {
            e.Handled = true;
            if (!full) {
                SetSelection(null);
                EnqueueMove(d);
            }
            return;
        }
        switch (e.Key) {
            case Windows.System.VirtualKey.Z:
            case Windows.System.VirtualKey.Back:
                e.Handled = true;
                if (!full) {
                    EnqueueUndo();
                }
                break;
            case Windows.System.VirtualKey.Y:
                e.Handled = true;
                if (!full) {
                    EnqueueRedo();
                }
                break;
            case Windows.System.VirtualKey.R when !e.KeyStatus.WasKeyDown:
                e.Handled = true;
                OnRestart();
                break;
            case Windows.System.VirtualKey.H when !e.KeyStatus.WasKeyDown:
                e.Handled = true;
                OnHint();
                break;
            case Windows.System.VirtualKey.Escape:
                e.Handled = true;
                SetSelection(null);
                break;
        }
    }
#endif
}
