namespace Hakobu.Core;

using System.Text;

// Restore: a whole position changed at once (a restart undone or redone); the view syncs to it.
public enum MoveKind { Walk, Push, Blocked, Restore }

// What one step did, for the view to animate. For an undo, From/To describe the
// reverse motion and Dir is the original direction (the player keeps facing it).
// For a Restore, From/To are the player before and after and Dir is the new facing.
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
    bool IsUndo = false) {
    public bool IsPush => Kind == MoveKind.Push;
}

// The rules of play for one level: moves and pushes, LURD history, undo and redo, and the win check.
// A restart is a step in the undo history: it keeps the attempt it threw away (a restart point), and an
// undo at the start of an attempt brings that attempt back. Moves, Lurd() and Replay() cover only the
// current attempt. Pure C#, no UI types.
public sealed partial class GameState {
    private readonly record struct Step(Dir Dir, int BoxIndex) // BoxIndex = -1 for a walk, -2 for a restart (redo only)
    {
        public bool IsPush => BoxIndex >= 0;
        public bool IsRestart => BoxIndex == RestartMark;
    }

    private const int RestartMark = -2;

    // An attempt a restart threw away: its steps from the start and where the player faced.
    private sealed record Attempt(Step[] Steps, Dir Facing);

    private readonly List<Step> _history = [];   // the current attempt
    private readonly List<Step> _redo = [];
    private readonly List<Attempt> _attempts = [];   // restart points, oldest first
    private readonly Pos[] _boxes;
    private readonly Dictionary<Pos, int> _boxAt = [];

    public Level Level { get; }
    public Pos Player { get; private set; }
    public IReadOnlyList<Pos> Boxes => _boxes;
    public Dir Facing { get; private set; } = Dir.Down;
    public int Moves => _history.Count;
    public int Pushes { get; private set; }
    public int BoxesOnGoals { get; private set; }
    public bool IsSolved => BoxesOnGoals == _boxes.Length;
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
        BoxesOnGoals = _boxes.Count(Level.IsGoal);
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

        var dest = to.Step(d);
        return !Level.IsWall(dest) && !HasBox(dest);
    }

    // Tries one step. Never throws: returns MoveKind.Blocked when the step is impossible.
    // A new move clears the redo list.
    public MoveResult Move(Dir d) => Apply(d, clearRedo: true);

    private MoveResult Apply(Dir d, bool clearRedo) {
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

    private void MoveBox(int bi, Pos dest) {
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
                Apply(s.Dir, clearRedo: false);
            }

            Facing = attempt.Facing;
            return new(MoveKind.Restore, Facing, before, Player, Solved: IsSolved, IsUndo: true);
        }

        var step = _history[^1];
        _history.RemoveAt(_history.Count - 1);
        _redo.Add(step);

        var from = Player;
        var to = from.Step(step.Dir.Opposite());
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

        return Apply(step.Dir, clearRedo: false);
    }

    // Back to the start. With moves made, the attempt becomes a restart point that Undo can bring back;
    // on an empty board nothing is added. Clears the redo list, as a new move does.
    public void Restart() {
        _redo.Clear();
        KeepAttempt();
    }

    private void KeepAttempt() {
        if (_history.Count > 0) {
            _attempts.Add(new Attempt([.. _history], Facing));
        }

        ResetPosition();
    }

    // The moves so far in LURD notation (lower case = walk, upper case = push).
    public string Lurd() {
        var sb = new StringBuilder(_history.Count);
        foreach (var s in _history) {
            sb.Append(s.Dir.ToLurd(s.IsPush));
        }

        return sb.ToString();
    }

    // Plays a LURD string from the current state. Stops at the first step that is blocked, or whose case
    // (walk or push) does not match what happens. Returns the number of steps played.
    public int Replay(string lurd) {
        int played = 0;
        foreach (char ch in lurd) {
            if (char.IsWhiteSpace(ch)) {
                continue;
            }

            if (!DirExtensions.TryParseLurd(ch, out var d, out bool push)) {
                break;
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
