namespace Hakobu.Core;

using System.Text;

// Restore: a whole position changed at once (a restart undone or redone); the view syncs to it.
// Pull: reverse mode only (Level.IsReverse): the player stepped away from the grabbed box and it followed.
public enum MoveKind { Walk, Push, Blocked, Restore, Pull }

// What one step did, for the view to animate. For an undo, From/To describe the
// reverse motion and Dir is the original direction (the player keeps facing it).
// For a Restore, From/To are the player before and after and Dir is the new facing.
// A blocked pull (reverse mode: a wall or a box behind the player) is Blocked with PullBlocked set, BoxIndex the
// grabbed box and BlockedByBox telling which. In reverse mode "goal" means a target.
public sealed record MoveResult(
    MoveKind Kind,
    Dir Dir,
    Pos From,
    Pos To,
    int? BoxIndex = null,
    Pos? BoxFrom = null,
    Pos? BoxTo = null,
    bool BoxLandedOnGoal = false,
    bool BoxLeftGoal = false,
    bool Solved = false,
    bool IsUndo = false,
    bool PullBlocked = false,
    bool BlockedByBox = false) {
    public bool IsPush => Kind == MoveKind.Push;
    public bool IsPull => Kind == MoveKind.Pull;
}

// The rules of play for one level: moves and pushes, LURD history, undo and redo, and the win check.
// A restart is a step in the undo history: it keeps the attempt it threw away (a restart point), and an
// undo at the start of an attempt brings that attempt back. Moves, Lurd() and Replay() cover only the
// current attempt. Pure C#, no UI types.
//
// Reverse mode (a level from ReverseMode.Reversed): the player never pushes. A box beside the player can be grabbed
// (Grab); with a grab, a step straight away from the box pulls it into the square the player left. Any other step walks
// and lets go; the grab stays after a pull. Pulls count in Pushes (Pulls) and are upper case in LURD. Solved once every
// box is on a target (BoxesOnGoals) and the player can walk to Level.ReturnSquare. The grab is part of undo and redo.
public sealed partial class GameState {
    // BoxIndex = -1 for a walk, -2 for a restart (redo only); a push or a pull otherwise.
    // Grab: reverse mode, the box grabbed before the step (-1 for none), so undo gives it back.
    private readonly record struct Step(Dir Dir, int BoxIndex, int Grab = -1) {
        public bool IsPush => BoxIndex >= 0;
        public bool IsRestart => BoxIndex == RestartMark;
    }

    private const int RestartMark = -2;

    // An attempt a restart threw away: its steps from the start, where the player faced and the box held.
    private sealed record Attempt(Step[] Steps, Dir Facing, int Grabbed);

    private readonly List<Step> _history = [];   // the current attempt
    private readonly List<Step> _redo = [];
    private readonly List<Attempt> _attempts = [];   // restart points, oldest first
    private readonly Pos[] _boxes;
    private readonly Dictionary<Pos, int> _boxAt = [];

    public Level Level { get; }
    public Pos Player { get => _player; private set { _player = value; _version++; } }
    private Pos _player;
    // Bumped by every change of the position, for the reverse win check's cache.
    private int _version, _checkedVersion = -1;
    private bool _returnReachable;
    public IReadOnlyList<Pos> Boxes => _boxes;
    public Dir Facing { get; private set; } = Dir.Down;
    public int Moves => _history.Count;
    public int Pushes { get; private set; }
    public int BoxesOnGoals { get; private set; }
    public bool IsReverse => Level.IsReverse;
    // Reverse mode: the pulls so far (kept in Pushes).
    public int Pulls => Pushes;
    // Reverse mode: the grabbed box, or -1.
    public int Grabbed { get; private set; } = -1;
    public bool AllBoxesHome => BoxesOnGoals == _boxes.Length;
    // Reverse mode: the player can walk to the normal level's start square.
    public bool ReturnReachable {
        get {
            if (_checkedVersion != _version) {
                _checkedVersion = _version;
                _returnReachable = ReachableTiles().Contains(Level.ReturnSquare);
            }
            return _returnReachable;
        }
    }
    public bool IsSolved => AllBoxesHome && (!IsReverse || ReturnReachable);
    public bool CanUndo => _history.Count > 0 || _attempts.Count > 0;
    // The next Undo brings back the attempt before a restart (no move left in this one).
    public bool UndoRestoresAttempt => _history.Count == 0 && _attempts.Count > 0;
    // Earlier attempts that Undo can bring back.
    public int RestartPoints => _attempts.Count;
    public bool CanRedo => _redo.Count > 0;

    public GameState(Level level) {
        Level = level;
        _boxes = new Pos[level.StartBoxes.Count];
        ResetToStart();
    }

    // Back to the start with no history at all: no undo, no redo, no restart point (a new game).
    public void ResetToStart() {
        _attempts.Clear();
        _redo.Clear();
        ResetPosition();
    }

    // The start position with an empty current attempt; the redo list and restart points are kept.
    private void ResetPosition() {
        Player = Level.Start;
        _boxAt.Clear();
        for (int i = 0; i < _boxes.Length; i++) {
            _boxes[i] = Level.StartBoxes[i];
            _boxAt[_boxes[i]] = i;
        }
        _history.Clear();
        Pushes = 0;
        Facing = Dir.Down;
        Grabbed = -1;
        BoxesOnGoals = _boxes.Count(Level.IsGoal);
        _version++;
    }

    // Index of the box on this tile, or -1.
    public int BoxAt(Pos p) => _boxAt.TryGetValue(p, out int i) ? i : -1;
    public bool HasBox(Pos p) => _boxAt.ContainsKey(p);

    // True when a step in this direction would move (walk or push).
    public bool CanMove(Dir d) {
        if (IsSolved) {
            return false;
        }

        var to = Player.Step(d);
        if (Level.IsWall(to)) {
            return false;
        }

        if (!HasBox(to)) {
            return true;
        }

        if (IsReverse) {
            return false;   // never a push
        }

        var dest = to.Step(d);
        return !Level.IsWall(dest) && !HasBox(dest);
    }

    // Tries one step. Never throws: returns MoveKind.Blocked when the step is impossible.
    // A new move clears the redo list. Reverse mode: a pull when the step leads straight away from the grabbed box.
    public MoveResult Move(Dir d) => Apply(d, clearRedo: true, pull: null);

    // Reverse mode: a step that pulls the box behind the player (grabbing it first) or, with pull false, walks (letting
    // go first). The same as Move in the normal game.
    public MoveResult MoveAs(Dir d, bool pull) => Apply(d, clearRedo: true, pull);

    // Reverse mode: the direction from the player to the grabbed box, or null.
    public Dir? GrabDir {
        get {
            if (Grabbed < 0) {
                return null;
            }
            foreach (var d in DirExtensions.All) {
                if (Player.Step(d) == _boxes[Grabbed]) {
                    return d;
                }
            }
            return null;
        }
    }

    // Reverse mode: the directions in which a box stands beside the player.
    public IEnumerable<Dir> BoxesBeside() => DirExtensions.All.Where(d => HasBox(Player.Step(d)));

    // Reverse mode: grabs the box beside the player in direction d; the player turns to face it. False when there is
    // none (or the game is normal or solved). Not a move: it isn't counted and changes no history.
    public bool Grab(Dir d) {
        if (!IsReverse || IsSolved) {
            return false;
        }
        int bi = BoxAt(Player.Step(d));
        if (bi < 0) {
            return false;
        }
        Grabbed = bi;
        Facing = d;
        return true;
    }

    // Reverse mode: lets go of the grabbed box.
    public void LetGo() => Grabbed = -1;

    private MoveResult Apply(Dir d, bool clearRedo, bool? pull) {
        if (IsReverse) {
            return ApplyReverse(d, clearRedo, pull);
        }
        Facing = d;
        var from = Player;
        if (!CanMove(d)) {
            return new(MoveKind.Blocked, d, from, from, Solved: IsSolved);
        }

        var to = from.Step(d);
        int bi = BoxAt(to);
        if (clearRedo) {
            _redo.Clear();
        }

        _history.Add(new Step(d, bi));
        Player = to;
        if (bi < 0) {
            return new(MoveKind.Walk, d, from, to);
        }

        var dest = to.Step(d);
        MoveBox(bi, dest);
        Pushes++;
        return new(MoveKind.Push, d, from, to, bi, to, dest,
            BoxLandedOnGoal: Level.IsGoal(dest) && !Level.IsGoal(to),
            BoxLeftGoal: Level.IsGoal(to) && !Level.IsGoal(dest),
            Solved: IsSolved);
    }

    private MoveResult ApplyReverse(Dir d, bool clearRedo, bool? pull) {
        var from = Player;
        var to = from.Step(d);
        if (pull == true) {
            if (!Grab(d.Opposite())) {
                return new(MoveKind.Blocked, d, from, from, Solved: IsSolved);
            }
        } else if (pull == false) {
            Grabbed = -1;
        }

        bool pulling = Grabbed >= 0 && GrabDir == d.Opposite();
        if (IsSolved || Level.IsWall(to) || HasBox(to)) {
            if (pulling) {
                // Facing stays on the grabbed box.
                return new(MoveKind.Blocked, d, from, from, Grabbed, Solved: IsSolved, PullBlocked: true, BlockedByBox: HasBox(to));
            }
            if (Grabbed < 0) {
                Facing = d;
            }
            return new(MoveKind.Blocked, d, from, from, Solved: IsSolved);
        }

        if (clearRedo) {
            _redo.Clear();
        }

        if (!pulling) {
            _history.Add(new Step(d, -1, Grabbed));
            Grabbed = -1;
            Facing = d;
            Player = to;
            return new(MoveKind.Walk, d, from, to, Solved: IsSolved);
        }

        int bi = Grabbed;
        var boxFrom = _boxes[bi];
        _history.Add(new Step(d, bi, bi));
        Player = to;
        MoveBox(bi, from);
        Pushes++;
        Facing = d.Opposite();   // the player keeps facing the box
        return new(MoveKind.Pull, d, from, to, bi, boxFrom, from,
            BoxLandedOnGoal: Level.IsGoal(from) && !Level.IsGoal(boxFrom),
            BoxLeftGoal: Level.IsGoal(boxFrom) && !Level.IsGoal(from),
            Solved: IsSolved);
    }

    private void MoveBox(int bi, Pos dest) {
        _version++;
        var src = _boxes[bi];
        _boxAt.Remove(src);
        _boxes[bi] = dest;
        _boxAt[dest] = bi;
        if (Level.IsGoal(src)) {
            BoxesOnGoals--;
        }

        if (Level.IsGoal(dest)) {
            BoxesOnGoals++;
        }
    }

    // Takes back the last move, or returns null when there is none. The result describes the reverse motion.
    // With no move left in this attempt, it undoes the restart: the attempt before it comes back (Restore).
    public MoveResult? Undo() {
        if (_history.Count == 0) {
            if (_attempts.Count == 0) {
                return null;
            }

            var attempt = _attempts[^1];
            _attempts.RemoveAt(_attempts.Count - 1);
            _redo.Add(new Step(Dir.Down, RestartMark));
            var before = Player;
            foreach (var s in attempt.Steps) {
                ApplyAgain(s);
            }

            Facing = attempt.Facing;
            Grabbed = attempt.Grabbed;
            return new(MoveKind.Restore, Facing, before, Player, Solved: IsSolved, IsUndo: true);
        }

        var step = _history[^1];
        _history.RemoveAt(_history.Count - 1);
        _redo.Add(step);

        var from = Player;
        var to = from.Step(step.Dir.Opposite());
        if (IsReverse) {
            return UndoReverse(step, from, to);
        }
        Player = to;
        Facing = step.Dir;
        if (!step.IsPush) {
            return new(MoveKind.Walk, step.Dir, from, to, IsUndo: true);
        }

        var boxFrom = _boxes[step.BoxIndex];
        MoveBox(step.BoxIndex, from);
        Pushes--;
        return new(MoveKind.Push, step.Dir, from, to, step.BoxIndex, boxFrom, from,
            BoxLandedOnGoal: Level.IsGoal(from) && !Level.IsGoal(boxFrom),
            BoxLeftGoal: Level.IsGoal(boxFrom) && !Level.IsGoal(from),
            IsUndo: true);
    }

    // Reverse mode: a walk takes the player back and gives back the grab it let go; a pull takes the box back first,
    // then the player, still holding it.
    private MoveResult UndoReverse(Step step, Pos from, Pos to) {
        Grabbed = step.Grab;
        if (!step.IsPush) {
            Player = to;
            Facing = GrabDir ?? step.Dir;
            return new(MoveKind.Walk, step.Dir, from, to, IsUndo: true);
        }

        var boxFrom = _boxes[step.BoxIndex];   // where the player stood before the pull
        var boxTo = boxFrom.Step(step.Dir.Opposite());
        MoveBox(step.BoxIndex, boxTo);
        Player = to;
        Pushes--;
        Facing = step.Dir.Opposite();
        return new(MoveKind.Pull, step.Dir, from, to, step.BoxIndex, boxFrom, boxTo,
            BoxLandedOnGoal: Level.IsGoal(boxTo) && !Level.IsGoal(boxFrom),
            BoxLeftGoal: Level.IsGoal(boxFrom) && !Level.IsGoal(boxTo),
            IsUndo: true);
    }

    // Plays the last undone move again, or returns null when there is none.
    public MoveResult? Redo() {
        if (_redo.Count == 0) {
            return null;
        }

        var step = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        if (step.IsRestart) {
            var before = Player;
            KeepAttempt();
            return new(MoveKind.Restore, Facing, before, Player);
        }

        return ApplyAgain(step);
    }

    // A step played again (redo, an undone restart): in reverse mode with the grab it had.
    private MoveResult ApplyAgain(Step step) {
        if (IsReverse) {
            Grabbed = step.Grab;
        }
        return Apply(step.Dir, clearRedo: false, pull: null);
    }

    // Back to the start. With moves made, the attempt becomes a restart point that Undo can bring back;
    // on an empty board nothing is added. Clears the redo list, as a new move does.
    public void Restart() {
        _redo.Clear();
        KeepAttempt();
    }

    private void KeepAttempt() {
        if (_history.Count > 0) {
            _attempts.Add(new Attempt([.. _history], Facing, Grabbed));
        }

        ResetPosition();
    }

    // The moves so far in LURD notation (lower case = walk, upper case = push, or pull in reverse mode).
    public string Lurd() {
        var sb = new StringBuilder(_history.Count);
        foreach (var s in _history) {
            sb.Append(s.Dir.ToLurd(s.IsPush));
        }

        return sb.ToString();
    }

    // Plays a LURD string from the current state. Stops at the first step that is blocked, or whose case
    // (walk or push) does not match what happens. Returns the number of steps played.
    // Reverse mode: upper case pulls the box behind the player (grabbing it), lower case walks (letting go).
    public int Replay(string lurd) {
        int played = 0;
        foreach (char ch in lurd) {
            if (char.IsWhiteSpace(ch)) {
                continue;
            }

            if (!DirExtensions.TryParseLurd(ch, out var d, out bool push)) {
                break;
            }

            if (IsReverse) {
                var r = MoveAs(d, push);
                if (r.Kind == MoveKind.Blocked || r.IsPull != push) {
                    break;
                }
                played++;
                continue;
            }

            var to = Player.Step(d);
            if (HasBox(to) != push) {
                break;
            }

            if (Move(d).Kind == MoveKind.Blocked) {
                break;
            }

            played++;
        }
        return played;
    }

    // Box positions as a set, for comparing states.
    public HashSet<Pos> BoxSet() => [.. _boxes];
}
