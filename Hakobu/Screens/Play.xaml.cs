namespace Hakobu.Screens;

using System.Diagnostics;
using Hakobu.Animation;
using Hakobu.Theming;

// The gameplay screen. It owns the GameState and the MoveQueue: every input becomes a queued step
// that changes the state through Hakobu.Core, then waits for the board's animation. Game rules never
// live here.
// The page is kept for later games in the same pack (PageCache): Open names the level, and the page loads it
// when it appears, as a new page would.
public partial class Play : ContentPage {
    private enum ToastKind { Stuck, Hint, Solved, Info, Restarted, StartBlocked }

    private readonly MoveQueue _queue = new();
    private readonly Stopwatch _elapsed = new();
    // Time played before this session (a resumed game); the clock shows it plus _elapsed.
    private TimeSpan _timeBase;
    // The part of _elapsed already added to the time played counter (AchievementBook.AddPlayTime).
    private TimeSpan _counted;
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

    private PieceButton _undo = null!, _redo = null!, _restart = null!, _hint = null!, _menu = null!;

    private int _startIndex;
    private bool _startFresh;
    private bool _startReverse;
    private bool _openPending = true;   // Open was called: load its level when the page appears

    // Opens level index of pack: the saved game when it is on that level (unless fresh), else a new game. reverse: the
    // level in reverse mode (Play.Reverse.cs), with its own saved game.
    public Play(LevelPack pack, int index, bool fresh = false, bool reverse = false) {
        _pack = pack;
        _startIndex = index;
        _startFresh = fresh;
        _startReverse = reverse;
        InitializeComponent();
        BuildButtons();
        BuildPad();
        BuildGrab();
        UnlockToast.Opened += async (_, a) => await Navigation.PushAsync(PageCache.AchievementsPage(Navigation, a?.Id));
        UnlockToast.Blocked = () => Toast.IsVisible;
        UnlockToast.BottomInsetSource = () => Height - TopOf(PadRow.IsVisible ? PadRow : ButtonRow) + 12;

        Board.Theme = pack.Theme;
        Board.Swiped += OnSwiped;
        Board.SwipeHeld += OnSwipeHeld;
        Board.TileTapped += OnTileTapped;
        Sheet.Closed += OnSheetClosed;
        _queue.StepFailed += e => Debug.WriteLine($"Step failed: {e}");
        AppSettings.Changed += ApplySettings;
        if (Application.Current != null) {
            Application.Current.RequestedThemeChanged += (_, _) => Board.InvalidateSurface();
        }
    }

    // ---------------------------------------------------------------------
    // Lifecycle and levels
    // ---------------------------------------------------------------------

    public LevelPack Pack => _pack!;

    // A game with moves made and not solved: links wait until the player leaves (Navigation/DeepLinks).
    public bool HasMovesMade => _game is { Moves: > 0, IsSolved: false } || _solving;

    // The kept page opened again: level index, the saved game when it is on that level (unless fresh).
    public void Open(int index, bool fresh, bool reverse = false) {
        _startIndex = index;
        _startFresh = fresh;
        _startReverse = reverse;
        _openPending = true;
        _clockWasRunning = false;
        _ = Sheet.CloseAsync();
    }

    protected override async void OnAppearing() {
        base.OnAppearing();
#if WINDOWS
        _active = true;
#endif
        Board.Resume();
        if (!_openPending) {
            return;   // back from a page opened on top of this one
        }
        _openPending = false;
        if (!_loaded) {
            _loaded = true;
            await Art.LoadAsync(_pack!.Theme.Id);
            Art.Redraw(this);
#if WINDOWS
            HookKeyboard();
#endif
        }
        if (_startReverse) {
            await Art.LoadReverseAsync(_pack!.Theme.Id);
        }
        ApplySettings();
        LoadLevel(_startIndex, resume: !_startFresh);
    }

    protected override void OnDisappearing() {
        base.OnDisappearing();
#if WINDOWS
        _active = false;
#endif
        Board.Pause();
        SaveGame();
        AchievementBook.Flush();
        AppShortcuts.Request();   // the saved game may have changed (Continue)
        UnlockToast.Clear();
    }

    // Levels are numbered by their position in the pack file, not by the number written in it.
    private void LoadLevel(int index, bool resume = false) {
        if (_pack == null) {
            return;
        }
        _queue.Clear();
        int count = _pack.Levels.Count;
        _index = (index % count + count) % count;
        var level = _pack.Levels[_index];
        // Reverse mode: the level played backwards (a level without a stored solution has none: the normal game).
        _reverse = _startReverse && level.Reversed() is not null;
        if (_reverse) {
            level = level.Reversed()!;
        } else {
            AppSettings.SetLastLevelIndex(_pack.Id, _index);
            AppSettings.LastPack = _pack.Id;
        }
        _game = new GameState(level);
        _restartPoints.Clear();
        _usedUndo = _usedHint = false;
        _restarted = _stuckWarned = false;
        _solving = false;
        _solverSolution = null;
        ResetClock();
        _timeBase = TimeSpan.Zero;
        // Resume the saved game of this level: its moves are replayed (undo still works) and its time kept.
        if (resume && (_reverse ? Progress.ReverseSaved(_pack.Id) : Progress.Saved(_pack.Id)) is { } saved && saved.Index == _index && saved.Moves.Length > 0) {
            _game.Replay(saved.Moves);
            _timeBase = saved.Time;
            if (_game.IsSolved) {
                _game.ResetToStart();
                _timeBase = TimeSpan.Zero;
            }
        }
        SaveGame();
        PackLabel.Text = _pack.Name.ToUpperInvariant();
        LevelLabel.Text = string.Format(AppLanguages.Play_LevelFormat, _index + 1);
        SemanticProperties.SetDescription(LevelLabel, string.Format(AppLanguages.Play_LevelA11yFormat, _pack.Name, _index + 1, count));
        ShowMode();
        Board.Load(_game);
        HideToast();
        SetSelection(null);
        BuildPips(level.BoxCount);
        Refresh();
        if (_reverse) {
            AnnounceReverseOpen();
        }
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
        _hint.IsEnabled = !_game.IsSolved && !_solving && !_hintBusy;
        SemanticProperties.SetDescription(CounterPanel, string.Format(AppLanguages.Counter_A11yFormat,
            _game.Moves, _game.Pushes, TimeValue.Text, _game.BoxesOnGoals, _game.Boxes.Count));
        // BoardDescriber (Hakobu.Core) speaks English only for now.
        SemanticProperties.SetDescription(Board, string.Format(AppLanguages.Play_BoardA11yFormat, BoardDescriber.Describe(_game)));
        UpdateGrabControls();
    }

    private void UpdateTime() {
        var t = _timeBase + _elapsed.Elapsed;
        TimeValue.Text = t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : $"{(int)t.TotalMinutes}:{t.Seconds:00}";
    }

    // Adds the clock's increase since it was last counted to the time played (Statistics). Each second counts once: a
    // resumed game's earlier time was counted when it was played.
    private void CountTime() {
        var elapsed = _elapsed.Elapsed;
        AchievementBook.AddPlayTime(elapsed - _counted);
        _counted = elapsed;
    }

    private void ResetClock() {
        CountTime();
        _elapsed.Reset();
        _counted = TimeSpan.Zero;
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

    // walkOnly: reverse mode's tap to walk, which never pulls (it lets go of a grab). pull: reverse mode's Shift + arrow,
    // which grabs the box behind the player and pulls it.
    private void EnqueueMove(Dir d, bool walkOnly = false, bool pull = false) => _queue.Enqueue(async () => {
        if (_game == null || _solving || _game.IsSolved) {
            return;
        }
        var r = !_game.IsReverse ? _game.Move(d)
            : pull ? _game.MoveAs(d, pull: true)
            : walkOnly ? _game.MoveAs(d, pull: false)
            : _game.Move(d);
        PlayStepSound(r);
        if (r.Kind == MoveKind.Blocked) {
            Haptics.Click();
            if (r.PullBlocked) {
                OnPullBlocked(r);
            }
        } else {
            AfterStep(r);
        }
        await Board.AnimateAsync(r);
        if (r.Solved) {
            await OnSolvedAsync();
        }
    });

    private void EnqueueMoves(IEnumerable<Dir> moves, bool walkOnly = false) {
        foreach (var d in moves) {
            EnqueueMove(d, walkOnly);
        }
    }

    // An undo. A held Undo (button repeat or key auto-repeat) stops at the start of the attempt:
    // bringing back the attempt before a restart needs a new tap.
    private void EnqueueUndo() => EnqueueUndo(held: false);

    private void EnqueueUndo(bool held) => _queue.Enqueue(async () => {
        if (_game == null || _solving) {
            return;
        }
        if (held && _game.UndoRestoresAttempt) {
            return;
        }
        var r = _game.Undo();
        if (r == null) {
            return;
        }
        PlayStepSound(r);
        if (r.Kind == MoveKind.Restore) {
            // An undone restart: the earlier attempt's whole position, its time and hint flag come back.
            RestoreAttempt();
            Board.Sync();   // before AfterStep, which marks the stuck boxes
            AfterStep(r);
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
        if (r.Kind == MoveKind.Restore) {
            // Redo of an undone restart: the restart again.
            Sfx.Play(Sound.Restart);
            KeepAttempt();
            Board.Sync();
            AfterStep(r);
            return;
        }
        PlayStepSound(r);
        AfterStep(r);
        await Board.AnimateAsync(r);
        if (r.Solved) {
            await OnSolvedAsync();
        }
    });

    // The game in progress is saved after every step, so it can be resumed from Home or Level select.
    private void SaveGame() {
        CountTime();
        if (_pack != null && _game != null && !_game.IsSolved) {
            if (_game.IsReverse) {
                Progress.SaveReverse(_pack.Id, _index, _game.Lurd(), _timeBase + _elapsed.Elapsed);
            } else {
                Progress.Save(_pack.Id, _index, _game.Lurd(), _timeBase + _elapsed.Elapsed);
            }
        }
    }

    private void AfterStep(MoveResult r) {
        if (r.IsUndo) {
            _usedUndo = true;
            AchievementBook.AddUndo();
        } else if (r.Kind == MoveKind.Push) {
            AchievementBook.AddPush();
        }
        // Reverse play is play: its steps count in Total moves, but pulls never count as pushes.
        if (!r.IsUndo && r.Kind is MoveKind.Walk or MoveKind.Push or MoveKind.Pull) {
            AchievementBook.AddMove();
        }
        if (r.Kind != MoveKind.Restore || r.IsUndo) {
            StartClock();   // a redone restart waits for the first move, as a restart does
        }
        SaveGame();
        Board.SetHint(null, null);
        if (Toast.IsVisible && _toastKind != ToastKind.Solved) {
            HideToast();
        }
        if (r.Kind == MoveKind.Restore) {
            SetSelection(null);
        }
        if ((r.Kind is MoveKind.Push or MoveKind.Pull or MoveKind.Restore) && _game != null) {
            var stuck = AppSettings.StuckWarning ? _game.StuckBoxes().ToHashSet() : [];
            Board.StuckBoxes = stuck;
            if (!r.IsUndo && r.BoxIndex is int bi && stuck.Contains(bi)) {
                _stuckWarned = true;
                Sfx.Play(Sound.Stuck);
                ShowToast(ToastKind.Stuck, _game.IsReverse ? AppLanguages.Reverse_StuckToast : AppLanguages.Play_StuckToast, AppLanguages.Play_Undo, EnqueueUndo);
            }
        }
        if (_game is { IsReverse: true }) {
            AfterReverseStep(r);
        }
        Refresh();
    }

    // Solve animation (≈1.2 s), a short toast, then the next level. No results screen in this phase.
    private async Task OnSolvedAsync() {
        if (_game == null) {
            return;
        }
        if (_game.IsReverse) {
            await OnReverseSolvedAsync();
            return;
        }
        _solving = true;
        _elapsed.Stop();
        CountTime();
        UpdateTime();
        _queue.Clear();
        Refresh();
        SemanticScreenReader.Default.Announce(string.Format(AppLanguages.Play_SolvedAnnounceFormat, Counts.Moves(_game.Moves), Counts.Pushes(_game.Pushes)));
        bool usedHint = _usedHint;
        // Timed with the solve animation: pack complete, else best (the fewest pushes), else solved.
        Sfx.Reward(SolvedSound());
        RecordSolved();
        await MarkReviewMomentAsync(_index, _game.Pushes, usedHint);
        _ = CheckAchievementsAsync();
        await Board.AnimateSolvedAsync();
        ShowToast(ToastKind.Solved, string.Format(AppLanguages.Play_SolvedToastFormat, Counts.Moves(_game.Moves), Counts.Pushes(_game.Pushes), TimeValue.Text), null, null);
        await Task.Delay((int)HakobuDurations.SolvedNextLevelPause);
        // A happy moment asks the store for a rating now, between levels; with an achievement pop-up still showing,
        // when the player next reaches Home or Level select (Services/StoreReview).
        if (!UnlockToast.IsVisible) {
            await StoreReview.RequestPendingAsync();
        }
        if (_index + 1 >= _pack!.Levels.Count) {
            await GoToLevelsAsync();   // the last level: back to the pack
            return;
        }
        LoadLevel(_index + 1, resume: true);
    }

    // A view's top edge in page coordinates.
    private static double TopOf(VisualElement view) {
        double y = 0;
        for (Element? e = view; e is VisualElement v and not Page; e = e.Parent) {
            y += v.Y + v.TranslationY;
        }
        return y;
    }

    // Undo or a hint used in this attempt (achievements: "Clean hands", "On your own").
    private bool _usedUndo, _usedHint;
    // A restart or a stuck-box warning in this attempt (the review rule).
    private bool _restarted, _stuckWarned;

    // What each of the game's restart points had before the restart: the time and whether a hint was used.
    // They live only in memory, next to GameState's restart points (one each); a new level drops them.
    private readonly List<(TimeSpan Time, bool UsedHint)> _restartPoints = [];

    // The game just kept the current attempt (a restart, or a redone one): keep its clock and hint flag,
    // then start the new attempt with a fresh clock.
    private void KeepAttempt() {
        if (_game != null && _game.RestartPoints > _restartPoints.Count) {
            _restartPoints.Add((_timeBase + _elapsed.Elapsed, _usedHint));
        }
        _usedUndo = _usedHint = false;
        _restarted = true;
        ResetClock();
        _timeBase = TimeSpan.Zero;
    }

    // An undone restart: the attempt's time and hint flag come back. The undo itself is counted in AfterStep.
    private void RestoreAttempt() {
        if (_restartPoints.Count == 0) {
            return;
        }
        var (time, usedHint) = _restartPoints[^1];
        _restartPoints.RemoveAt(_restartPoints.Count - 1);
        ResetClock();
        _timeBase = time;
        _usedHint = usedHint;
    }

    // The review rule's view of this solve (Hakobu.Core/ReviewRule, Services/StoreReview).
    private async Task MarkReviewMomentAsync(int index, int pushes, bool usedHint) {
        var pack = _pack!;
        bool restarted = _restarted, stuck = _stuckWarned;
        var packs = await LevelLibrary.GetAllAsync();
        int solved = packs.Where(p => Purchases.Owns(p.Info)).Sum(Progress.SolvedCount);
        // The fewest pushes: from the solver, else the pack's stored solution.
        var solution = pack.Levels[index].Solution;
        int? fewest = Progress.FewestPushes(pack.Id, index) ?? (string.IsNullOrEmpty(solution) ? null : solution.Count(char.IsUpper));
        StoreReview.Solved(new ReviewMoment(solved, AchievementBook.SolveDays, fewest is int f && pushes <= f,
            index == pack.Levels.Count - 1, usedHint, restarted, stuck, StoreReview.LastAsked, DateTime.UtcNow));
    }

    // New achievements pop up from the bottom; they stay on screen over the next level.
    private async Task CheckAchievementsAsync() {
        var fresh = await AchievementBook.CheckAsync();
        _ = GameServices.SyncAsync();   // unlocks, steps and the leaderboard totals
        if (fresh.Count > 0) {
            UnlockToast.Show(fresh);
        }
    }

    // Stores the result, and the fewest pushes for the stars when it isn't known yet (solved off the UI thread).
    private void RecordSolved() {
        var pack = _pack!;
        int index = _index;
        Progress.RecordSolved(pack.Id, index, _game!.Moves, _game.Pushes);
        DailyPuzzle.NoteSolved(pack.Id, index);   // today's daily puzzle: the streak and the calendar
        AchievementBook.RecordSolve(_usedUndo, _usedHint);
        Progress.ClearSaved(pack.Id);
        var level = pack.Levels[index];
        if (Progress.FewestPushes(pack.Id, index) == null && level.BoxCount <= Progress.SolverMaxBoxes) {
            _ = Task.Run(() => {
                var pushes = Solver.SolvePushes(new GameState(level));
                if (pushes != null) {
                    MainThread.BeginInvokeOnMainThread(() => {
                        Progress.SetFewestPushes(pack.Id, index, pushes.Count);
                        DailyPuzzle.NoteSolved(pack.Id, index);   // solved in the fewest pushes, if it was today's
                        _ = CheckAchievementsAsync();   // the stars may complete one
                    });
                }
            });
        }
    }

    // The step's sound, started with its animation. Redo plays what the move played; an undo plays undo.
    private static void PlayStepSound(MoveResult r) {
        if (r.IsUndo) {
            Sfx.Undo();
            return;
        }
        switch (r.Kind) {
            case MoveKind.Blocked:
                Sfx.Play(Sound.Blocked);
                break;
            case MoveKind.Walk:
                Sfx.Step();
                break;
            case MoveKind.Push or MoveKind.Pull when r.BoxLandedOnGoal:
                Sfx.Play(Sound.BoxOnGoal);
                Haptics.Light();
                break;
            case MoveKind.Push or MoveKind.Pull when r.BoxLeftGoal:
                Sfx.Play(Sound.BoxOffGoal);
                break;
            default:
                Sfx.Play(Sound.Push);
                break;
        }
    }

    // The solve's reward: pack complete when this solve finishes the pack, best in the fewest pushes, else solved.
    // Called before RecordSolved, so "already solved" is still the old state.
    private Sound SolvedSound() {
        var pack = _pack!;
        int index = _index;
        bool completes = !Progress.IsSolved(pack.Id, index)
            && Enumerable.Range(0, pack.Levels.Count).All(i => i == index || Progress.IsSolved(pack.Id, i));
        if (completes) {
            return Sound.PackComplete;
        }
        var solution = pack.Levels[index].Solution;
        int? fewest = Progress.FewestPushes(pack.Id, index) ?? (string.IsNullOrEmpty(solution) ? null : solution.Count(char.IsUpper));
        return fewest is int f && _game!.Pushes <= f ? Sound.Best : Sound.Solved;
    }

    // ---------------------------------------------------------------------
    // Input
    // ---------------------------------------------------------------------

    private void OnSwiped(Dir d) {
        if (!AppSettings.Swipe || Sheet.IsVisible) {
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
        if (_game == null || _solving || _game.IsSolved || Sheet.IsVisible) {
            return;
        }
        int box = _game.BoxAt(tile);
        if (_game.IsReverse) {
            OnReverseTileTapped(tile, box);
            return;
        }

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
        WalkTo(tile);
    }

    // Tap to walk: the shortest walk to a floor tile (reverse mode: walking only, never a pull).
    private void WalkTo(Pos tile) {
        var game = _game!;
        if (!game.Level.IsFloor(tile)) {
            if (game.Level.Walls.Contains(tile)) {
                Board.ShowCantGo(tile);
            }
            return;
        }
        RunWhenIdle(() => {
            var path = game.PathTo(tile);
            if (path == null) {
                Board.ShowCantGo(tile);
            } else {
                EnqueueMoves(path, walkOnly: true);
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
        // Reverse mode, tap to pull: dots where the box can be pulled in a line.
        Board.PullDots = box is int b && _game is { IsReverse: true } ? _game.PullLine(b).Keys.ToList() : [];
        SelectText.Text = AppLanguages.Play_TapWhereBoxGoes;
        SelectToast.IsVisible = box != null;
    }

    private void OnCancelSelection(object? sender, EventArgs e) => SetSelection(null);

    // The next push of the stored solution. No solution, or a position off its path: show nothing.
    // A solution the solver found, from the start of the level (the moves made so far, then the rest).
    // Hints follow it while the player stays on its path; when they leave it, the solver runs again.
    private string? _solverSolution;
    private bool _hintBusy;

    private async void OnHint() {
        if (_game == null || _game.IsSolved || _hintBusy) {
            return;
        }
        var game = _game;
        var hint = Hints.NextPush(game, game.Level.Solution) ?? Hints.NextPush(game, _solverSolution);
        if (hint == null) {
            // Solve from here on a copy, off the UI thread; most levels take a few milliseconds.
            _hintBusy = true;
            _hint.IsEnabled = false;
            string done = game.Lurd();
            var copy = new GameState(game.Level);
            copy.Replay(done);
            using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            var rest = await Task.Run(() => Solver.Solve(copy, 400_000, cancel.Token));
            _hintBusy = false;
            if (_game != game) {
                return; // another level was loaded meanwhile
            }
            Refresh();
            if (rest != null) {
                _solverSolution = done + rest;
                hint = Hints.NextPush(game, _solverSolution);
            }
        }
        if (hint == null) {
            Board.SetHint(null, null);
            ShowToast(ToastKind.Info, AppLanguages.Play_HintNone, null, null);
            return;
        }
        _usedHint = true;
        Sfx.Play(Sound.Hint);
        var walk = game.PathTo(hint.Stand);
        Board.SetHint(hint, walk);
        var dir = hint.Dir switch {
            Dir.Up => AppLanguages.Dir_Up,
            Dir.Down => AppLanguages.Dir_Down,
            Dir.Left => AppLanguages.Dir_Left,
            _ => AppLanguages.Dir_Right,
        };
        var text = hint.Pull ? PullHintText(hint, dir)
            : walk is { Count: > 0 }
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
            bool threwAway = _game.Moves > 0;
            if (threwAway) {
                Sfx.Play(Sound.Restart);
            }
            _game.Restart();
            KeepAttempt();
            SaveGame();
            Board.Sync();
            HideToast();
            SetSelection(null);
            Refresh();
            // Restart is undoable: say so, with Undo at hand.
            if (threwAway) {
                ShowToast(ToastKind.Restarted, AppLanguages.Play_RestartedToast, AppLanguages.Play_Undo, EnqueueUndo);
            }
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
            ToastKind.Restarted => "ic_restart",
            ToastKind.StartBlocked => "ic_reverse",
            _ => "ic_check",
        };
        bool undoTint = kind is ToastKind.Hint or ToastKind.Restarted;
        bool warnIcon = warn || kind == ToastKind.StartBlocked;
        string iconLight = warnIcon ? "WarningLight" : undoTint ? "UndoLight" : "PositiveLight";
        string iconDark = warnIcon ? "WarningDark" : undoTint ? "UndoDark" : "PositiveDark";
        ToastIcon.SetAppThemeColor(SvgIcon.ColorProperty, Res(iconLight), Res(iconDark));
        ToastText.Text = text;
        ToastAction.Text = action ?? "";
        ToastAction.IsVisible = action != null;
        _toastAction = onAction;
        Toast.IsVisible = true;
        SemanticScreenReader.Default.Announce(text);

        _toastTimer?.Stop();
        if (kind is ToastKind.Info or ToastKind.Solved or ToastKind.Restarted or ToastKind.StartBlocked) {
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
            HorizontalOptions = LayoutOptions.Center,
            LineBreakMode = LineBreakMode.NoWrap,
        }.Capped(1.15);   // under a 56 pt button: one line
        label.SetAppThemeColor(Label.TextColorProperty, Res("TextMutedLight"), Res("TextMutedDark"));
        AutomationProperties.SetIsInAccessibleTree(label, false);
        return new VerticalStackLayout { Spacing = 8, Children = { button, label } };
    }

    private void BuildButtons() {
        _menu = SecondaryButton("ic_menu", 48, 16, 2);
        _menu.Description = AppLanguages.Play_Menu;
        _menu.Hint = AppLanguages.Play_MenuA11yHint;
        _menu.Activated += async (_, _) => await ShowPauseAsync();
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
        var undoText = new Label { Text = AppLanguages.Play_Undo, FontFamily = "RoundedExtraBold", FontSize = 18, VerticalOptions = LayoutOptions.Center }.Capped(1.2);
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
                EnqueueUndo(held: _undo.IsRepeating);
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
        BuildPadGrab();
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
        if (_pack != null && Board.Theme.Id != _pack.Theme.Id) {
            _ = ApplyThemeAsync(_pack.Theme);
        }
        Board.SwipeEnabled = AppSettings.Swipe;
        Board.ReduceMotion = AppSettings.MotionReduced;
        bool large = DeviceInfo.Idiom == DeviceIdiom.Tablet || (DeviceInfo.Idiom == DeviceIdiom.Desktop && Width > 700);
        Board.MaxTile = large ? 84 : 48;
        PadRow.IsVisible = AppSettings.Arrows;
        Pad.HorizontalOptions = AppSettings.LeftHanded ? LayoutOptions.Start : LayoutOptions.End;
        ButtonRow.FlowDirection = AppSettings.LeftHanded ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        if (!AppSettings.TapToPush) {
            SetSelection(null);
        }
        if (_game != null) {
            Board.StuckBoxes = AppSettings.StuckWarning ? _game.StuckBoxes().ToHashSet() : [];
        }
        UpdateGrabControls();
        Board.InvalidateSurface();
    }

    // A new board style (free packs): the board switches once that theme's tiles are loaded.
    private async Task ApplyThemeAsync(PackTheme theme) {
        await Art.LoadAsync(theme.Id);
        if (_reverse) {
            await Art.LoadReverseAsync(theme.Id);
        }
        Board.Theme = theme;
        Board.InvalidateSurface();
    }

    protected override void OnSizeAllocated(double width, double height) {
        base.OnSizeAllocated(width, height);
        if (_loaded) {
            ApplySettings();
        }
    }

    // ---------------------------------------------------------------------
    // Pause card (Sheet): resume, restart, level select, settings, credits
    // ---------------------------------------------------------------------

    private bool _clockWasRunning;

    private async Task ShowPauseAsync() {
        if (_pack == null || _game == null || Sheet.IsVisible) {
            return;
        }
        _clockWasRunning = _elapsed.IsRunning;
        _elapsed.Stop();
        CountTime();
        SetSelection(null);
        await Sheet.ShowAsync(PausePage());
    }

    private void OnSheetClosed(object? sender, EventArgs e) {
        if (_clockWasRunning) {
            _clockWasRunning = false;
            StartClock();
        }
    }

    // Android Back closes the card first.
    protected override bool OnBackButtonPressed() {
        if (Sheet.IsVisible) {
            _ = Sheet.CloseAsync();
            return true;
        }
        return base.OnBackButtonPressed();
    }

    private View PausePage() {
        UpdateTime();
        var subtitle = string.Format(AppLanguages.Pause_SubtitleFormat, _pack!.Name, _index + 1, Counts.Moves(_game!.Moves), TimeValue.Text);
        return Sheet.Page(
            Sheet.Header(AppLanguages.Pause_Title, subtitle, mascot: true),
            Sheet.PrimaryButton(AppLanguages.Pause_Resume, "ic_play", Sheet.CloseAsync),
            Sheet.RowButton("ic_restart", AppLanguages.Pause_Restart, async () => {
                _clockWasRunning = false;
                await Sheet.CloseAsync();
                OnRestart();
            }),
            Sheet.RowButton("ic_grid", AppLanguages.Pause_LevelSelect, async () => {
                await Sheet.CloseAsync();
                await GoToLevelsAsync();
            }),
            Sheet.RowButton("ic_gear", AppLanguages.Pause_Settings, () => Sheet.SwapAsync(SheetPages.Settings(Sheet, () => Sheet.SwapAsync(PausePage())))),
            Sheet.RowButton("ic_info", AppLanguages.Help_Title, () => Sheet.SwapAsync(HelpPages.List(Sheet, () => Sheet.SwapAsync(PausePage())))),
            Sheet.RowButton("ic_home", AppLanguages.Pause_QuitHome, async () => {
                await Sheet.CloseAsync();
                await Navigation.PopToRootAsync();
            }));
    }

    // Level select is the page under this one when the player came from it; otherwise it is put there.
    // reverseSolved: a level just solved in reverse, selected there with its Reverse row's stars stamping in.
    private async Task GoToLevelsAsync(int? reverseSolved = null) {
        var stack = Navigation.NavigationStack;
        int at = stack.ToList().IndexOf(this);
        Levels levels;
        if (at >= 1 && stack[at - 1] is Levels below) {
            levels = below;
        } else {
            levels = PageCache.LevelsFor(_pack!, Navigation);
            Navigation.InsertPageBefore(levels, this);
        }
        if (reverseSolved is int index) {
            levels.ShowReverseSolved(index);
        }
        await Navigation.PopAsync();
    }

    // ---------------------------------------------------------------------
    // Keyboard (Windows): arrows / WASD move, Z or Backspace undo, Y redo, R restart, H hint
    // ---------------------------------------------------------------------

#if WINDOWS
    private bool _keysHooked;
    private bool _active;   // the page is shown: a kept page that is away gets no keys
    // Quick taps are all kept, but a held key (auto-repeat, ~30 a second) must not pile up steps:
    // a key press is dropped only while this many steps already wait. KeyStatus.WasKeyDown can't be
    // used for this: it reports quick taps of the same key (Left, Left) as repeats.
    private const int KeyQueueLimit = 2;
    // An undo key is down (Z or Backspace): its auto-repeats are a held Undo, which stops at a restart point.
    private bool _undoKeyDown;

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
        root.AddHandler(Microsoft.UI.Xaml.UIElement.PreviewKeyUpEvent,
            new Microsoft.UI.Xaml.Input.KeyEventHandler(OnKeyUp), handledEventsToo: true);

    }

    private void OnKeyUp(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e) {
        if (e.Key is Windows.System.VirtualKey.Z or Windows.System.VirtualKey.Back) {
            _undoKeyDown = false;
        }
    }

    private void OnKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e) {
        if (!_active) {
            return;
        }
        if (Sheet.IsVisible) {
            // The card has the keys; Esc closes it.
            if (e.Key == Windows.System.VirtualKey.Escape) {
                _ = Sheet.CloseAsync();
                e.Handled = true;
            }
            return;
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
                // Reverse mode: Shift + arrow pulls the box behind the player (Shift is the grab while held).
                bool shift = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Shift)
                    .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
                bool pull = shift && _game is { IsReverse: true } && _game.HasBox(_game.Player.Step(d.Opposite()));
                EnqueueMove(d, pull: pull);
            }
            return;
        }
        switch (e.Key) {
            case Windows.System.VirtualKey.Z:
            case Windows.System.VirtualKey.Back:
                e.Handled = true;
                bool held = _undoKeyDown;
                _undoKeyDown = true;
                if (!full) {
                    EnqueueUndo(held);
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
            case Windows.System.VirtualKey.Space when _game is { IsReverse: true } && !e.KeyStatus.WasKeyDown:
                e.Handled = true;
                ToggleGrab();
                break;
            case Windows.System.VirtualKey.Escape:
                e.Handled = true;
                SetSelection(null);
                break;
        }
    }
#endif
}
