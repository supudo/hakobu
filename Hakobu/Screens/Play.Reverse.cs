namespace Hakobu.Screens;

using Hakobu.Animation;

// Reverse mode in Play (design/reverse-mode): a solved level played backwards. The rules are Hakobu.Core's (a reversed
// level's GameState pulls and never pushes); this part has the grab controls, tap to pull, the reverse texts and the
// reverse solve. Results and the saved game are kept apart from the normal ones (Progress), and a reverse solve changes
// nothing else: no achievements, daily puzzle, review card or next level.
public partial class Play {
    private bool _reverse;
    private PieceButton? _grabButton, _padGrab;
    private SvgIcon _grabIcon = null!;
    private Label _grabText = null!;

    // The Grab / Let go pill under the board: shown while a box is beside the mascot, a toggle for the screen reader.
    private void BuildGrab() {
        _grabIcon = new SvgIcon { Source = "ic_grab", WidthRequest = 18, HeightRequest = 18, VerticalOptions = LayoutOptions.Center };
        _grabText = new Label { FontFamily = "RoundedExtraBold", FontSize = 15, VerticalOptions = LayoutOptions.Center }.Capped(1.3);
        var content = new HorizontalStackLayout {
            Spacing = 6,
            Padding = new Thickness(16, 0),
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            Children = { _grabIcon, _grabText },
        };
        _grabButton = new PieceButton(content, 20, 2) { HeightRequest = 40, MinimumWidthRequest = 96 };
        _grabButton.Face.StrokeThickness = 2;
        _grabButton.Activated += (_, _) => ToggleGrab();
        GrabHost.Content = _grabButton;
    }

    // The arrow pad's centre: Grab (takes the box the mascot faces, or the only one beside it).
    private void BuildPadGrab() {
        _padGrab = SecondaryButton("ic_grab", 50, 16, 3);
        _padGrab.Description = AppLanguages.Reverse_GrabA11y;
        _padGrab.IsVisible = false;
        _padGrab.Activated += (_, _) => {
            if (_queue.Count == 0) {
                ToggleGrab();
            }
        };
        Pad.Add(_padGrab, 1, 1);
    }

    // The header and counters say which mode this is.
    private void ShowMode() {
        PackLabel.IsVisible = !_reverse;
        ReverseChip.IsVisible = _reverse;
        ReverseChipText.Text = $"{AppLanguages.Reverse_Chip} · {_pack!.Name.ToUpperInvariant()}";
        SemanticProperties.SetDescription(ReverseChip, string.Format(AppLanguages.Reverse_ChipA11yFormat, _pack.Name));
        PushesCaption.Text = _reverse ? AppLanguages.Counter_Pulls : AppLanguages.Counter_Pushes;
        GoalCaption.Text = _reverse ? AppLanguages.Counter_OnTarget : AppLanguages.Counter_OnGoal;
        KeysText.Text = $"{AppLanguages.Reverse_KeysPull} · {AppLanguages.Reverse_KeysGrab}";
    }

    private void AnnounceReverseOpen() {
        var game = _game!;
        var start = game.Level.ReturnSquare;
        SemanticScreenReader.Default.Announce(string.Format(AppLanguages.Reverse_BoardOpenA11yFormat, _pack!.Name, _index + 1,
            Counts.Boxes(game.Boxes.Count), game.BoxesOnGoals, start.R + 1, start.C + 1));
    }

    private static bool OnWindows => DeviceInfo.Platform == DevicePlatform.WinUI;

    // The pill (and the pad's centre) follow the grab; the pill shows only while a box is beside the mascot. Its row
    // keeps its height, so the board never jumps.
    private void UpdateGrabControls() {
        if (_grabButton == null || _padGrab == null) {
            return;
        }
        bool reverse = _game is { IsReverse: true };
        GrabRow.IsVisible = reverse && (!AppSettings.Arrows || OnWindows);
        _padGrab.IsVisible = reverse && AppSettings.Arrows;
        if (!reverse) {
            return;
        }
        var game = _game!;
        bool grabbed = game.Grabbed >= 0;
        bool beside = grabbed || game.BoxesBeside().Any();
        bool show = beside && !game.IsSolved && !_solving && !AppSettings.Arrows;
        _grabButton.Opacity = show ? 1 : 0;
        _grabButton.InputTransparent = !show;
        AutomationProperties.SetIsInAccessibleTree(_grabButton, show);
        KeysChip.IsVisible = OnWindows && beside && !game.IsSolved;
        _grabText.Text = grabbed ? AppLanguages.Reverse_LetGo : AppLanguages.Reverse_Grab;
        _grabButton.Description = grabbed ? AppLanguages.Reverse_LetGoA11y : AppLanguages.Reverse_GrabA11y;
        _padGrab.Description = _grabButton.Description;

        // Not grabbed: the surface with an accent outline. Grabbed: filled in the accent (pressed).
        _grabButton.Face.SetAppThemeColor(Border.BackgroundColorProperty,
            Res(grabbed ? "UndoLight" : "SurfaceLight"), Res(grabbed ? "UndoDark" : "SurfaceDark"));
        _grabButton.Face.SetAppThemeColor(Border.StrokeProperty, Res("UndoLight"), Res("UndoDark"));
        _grabButton.Edge.SetAppThemeColor(Border.BackgroundColorProperty, Res("ButtonEdgeLight"), Res("ButtonEdgeDark"));
        string ink = grabbed ? "UndoText" : "Text";
        _grabText.SetAppThemeColor(Label.TextColorProperty, Res(ink + "Light"), Res(ink + "Dark"));
        _grabIcon.SetAppThemeColor(SvgIcon.ColorProperty, Res(grabbed ? "UndoTextLight" : "UndoLight"), Res(grabbed ? "UndoTextDark" : "UndoDark"));

        _padGrab.Face.SetAppThemeColor(Border.BackgroundColorProperty,
            Res(grabbed ? "UndoLight" : "SecondaryButtonLight"), Res(grabbed ? "UndoDark" : "SecondaryButtonDark"));
        _padGrab.Face.SetAppThemeColor(Border.StrokeProperty, Res(grabbed ? "UndoLight" : "ButtonEdgeLight"), Res(grabbed ? "UndoDark" : "ButtonEdgeDark"));
        ((SvgIcon)_padGrab.Face.Content!).SetAppThemeColor(SvgIcon.ColorProperty,
            Res(grabbed ? "UndoTextLight" : "UndoLight"), Res(grabbed ? "UndoTextDark" : "UndoDark"));
    }

    // Grabs the box at (or the box the mascot faces, or the only one beside it), or lets go of the one held. Through the
    // queue, so it keeps its place among the steps. Not a move: nothing is counted.
    private void ToggleGrab(Dir? at = null) => _queue.Enqueue(() => {
        if (_game is not { IsReverse: true } game || _solving || game.IsSolved) {
            return;
        }
        if (game.Grabbed >= 0 && (at == null || game.GrabDir == at)) {
            game.LetGo();
            SemanticScreenReader.Default.Announce(AppLanguages.Reverse_LetGoA11y);
        } else {
            var beside = game.BoxesBeside().ToList();
            Dir? d = at ?? (beside.Contains(game.Facing) ? game.Facing : beside.Count > 0 ? beside[0] : null);
            if (d is not Dir dir || !game.Grab(dir)) {
                return;
            }
            Haptics.Click();
            SemanticScreenReader.Default.Announce(string.Format(AppLanguages.Reverse_GrabbedA11yFormat, Where(dir), DirWord(dir.Opposite())));
        }
        Board.UpdateGrab();
        SaveGame();
        Refresh();
    });

    // A pull with no room behind the player: an X on that square and what stopped it.
    private void OnPullBlocked(MoveResult r) {
        Board.ShowCantGo(_game!.Player.Step(r.Dir));
        SemanticScreenReader.Default.Announce(r.BlockedByBox ? AppLanguages.Reverse_BlockedBoxA11y : AppLanguages.Reverse_BlockedWallA11y);
    }

    // After a pull: what happened, for the screen reader, and the start square shut off.
    private void AfterReverseStep(MoveResult r) {
        var game = _game!;
        if (r.IsUndo || r.Kind != MoveKind.Pull) {
            return;
        }
        var text = string.Format(AppLanguages.Reverse_PulledA11yFormat, DirWord(r.Dir));
        if (r.BoxLandedOnGoal) {
            text += " " + string.Format(AppLanguages.Reverse_OnTargetA11yFormat, game.BoxesOnGoals, game.Boxes.Count);
        }
        SemanticScreenReader.Default.Announce(text);
        if (game.AllBoxesHome && !game.ReturnReachable && !(Toast.IsVisible && _toastKind == ToastKind.Stuck)) {
            ShowToast(ToastKind.StartBlocked, AppLanguages.Reverse_StartBlockedToast, null, null);
        }
    }

    // Reverse mode's taps. Tap to pull (the tap to push setting): tap a box, then one of the dots. Otherwise a tap on the
    // box beside the mascot grabs it or lets go. Tap to walk never pulls.
    private void OnReverseTileTapped(Pos tile, int box) {
        var game = _game!;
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
                SetSelection(null);
                RunWhenIdle(() => {
                    var plan = game.PlanPull(selected, tile);
                    if (plan == null) {
                        Board.ShowCantGo(tile);
                    } else {
                        EnqueuePullPlan(plan);
                    }
                });
                return;
            }
            if (box >= 0) {
                SetSelection(box);
                return;
            }
        } else if (box >= 0) {
            RunWhenIdle(() => {
                foreach (var d in DirExtensions.All) {
                    if (game.Player.Step(d) == tile) {
                        ToggleGrab(d);
                        return;
                    }
                }
                Board.ShowCantGo(tile);
            });
            return;
        }

        if (AppSettings.TapToWalk && box < 0) {
            WalkTo(tile);
        }
    }

    // Tap to pull's plan from the queue: walk round (letting go), grab, then the pulls; "Pulling n squares" meanwhile.
    private void EnqueuePullPlan(PullPlan plan) {
        SelectText.Text = string.Format(AppLanguages.Reverse_TapPlanFormat, Counts.Squares(plan.Pulls));
        SelectToast.IsVisible = true;
        EnqueueMoves(plan.Walk, walkOnly: true);
        _queue.Enqueue(() => {
            if (_game is { IsReverse: true } game && game.Grab(plan.Dir.Opposite())) {
                Board.UpdateGrab();
                Refresh();
            }
        });
        for (int i = 0; i < plan.Pulls; i++) {
            EnqueueMove(plan.Dir);
        }
        _queue.Enqueue(() => {
            if (Board.SelectedBox == null) {
                SelectToast.IsVisible = false;
            }
        });
    }

    // The hint's words for a pull: where to pull, then how (once, or several times in a line).
    private static string PullHintText(PushHint hint, string dir) {
        var title = string.Format(AppLanguages.Reverse_HintTitleFormat, dir);
        var body = hint.Steps > 1 ? string.Format(AppLanguages.Reverse_HintBodyStepsFormat, hint.Steps) : AppLanguages.Reverse_HintBody;
        return $"{title} {body}";
    }

    // Solved in reverse: the normal solve animation, the toast at 0.4 s, then back to Level select at 2.4 s, where the
    // level's Reverse row stamps its stars. Only the reverse result is stored.
    private async Task OnReverseSolvedAsync() {
        var game = _game!;
        var pack = _pack!;
        int index = _index;
        _solving = true;
        _elapsed.Stop();
        CountTime();
        UpdateTime();
        _queue.Clear();
        Refresh();
        int pulls = game.Pulls;
        bool fewest = Progress.FewestPulls(pack, index) is int f && pulls <= f;
        int stars = fewest ? GameRules.StarsForFewestPushes : GameRules.StarsForSolve;
        Progress.RecordReverseSolved(pack.Id, index, game.Moves, pulls);
        Progress.ClearReverseSaved(pack.Id);
        Sfx.Reward(fewest ? Sound.Best : Sound.Solved);
        SemanticScreenReader.Default.Announce(string.Format(AppLanguages.Reverse_SolvedA11yFormat, Counts.Pulls(pulls), stars, GameRules.StarsForFewestPushes));

        var solved = Board.AnimateSolvedAsync();
        await Task.Delay(400);
        if (_game != game) {
            return;
        }
        ShowToast(ToastKind.Solved, string.Format(fewest ? AppLanguages.Reverse_SolvedFewestFormat : AppLanguages.Reverse_SolvedToastFormat, Counts.Pulls(pulls)), null, null);
        await solved;
        await Task.Delay((int)(HakobuDurations.ReverseSolvedBack - HakobuDurations.ResultsAfter));
        if (_game != game) {
            return;
        }
        await GoToLevelsAsync(reverseSolved: index);
    }

    private static string DirWord(Dir d) => d switch {
        Dir.Up => AppLanguages.Dir_Up,
        Dir.Down => AppLanguages.Dir_Down,
        Dir.Left => AppLanguages.Dir_Left,
        _ => AppLanguages.Dir_Right,
    };

    // Where something is, as the screen reader says it: above, below, to the left, to the right.
    private static string Where(Dir d) => d switch {
        Dir.Up => AppLanguages.Where_Above,
        Dir.Down => AppLanguages.Where_Below,
        Dir.Left => AppLanguages.Where_Left,
        _ => AppLanguages.Where_Right,
    };
}
