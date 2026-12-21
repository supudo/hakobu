namespace Hakobu.Core;

// What kind of level Generator makes. Rows and Cols include the outer wall.
public sealed record GeneratorSettings {
    public int Rows { get; init; } = 8;
    public int Cols { get; init; } = 8;
    public int Boxes { get; init; } = 3;
    public double WallDensity { get; init; } = .18;   // share of the inside turned into wall pieces
    public int MinPushes { get; init; } = 10;
    public int MaxPushes { get; init; } = int.MaxValue;
    public int MinBoxChanges { get; init; } = 2;      // times the solution switches to another box
    public int MaxPullStates { get; init; } = 400_000;
    public int SolverStates { get; init; } = 200_000; // the app's background budget: every level must fit in it
}

// A generated level with its fewest-pushes solution.
public sealed record GeneratedLevel(Level Level, string Solution, int Pushes, int Moves, int BoxChanges) {
    // A rough difficulty to order levels in a pack.
    public double Score => Pushes + 2.5 * BoxChanges + 0.05 * Moves;
}

// Makes Sokoban levels that are solvable by construction (YASGen-style reverse search):
//  1. a random room: an open rectangle with cut corners and short wall pieces, dead ends filled;
//  2. boxes start on random goals, and a breadth-first search pulls them away; a box pull is a push run
//     backwards, so the deepest state found is a start whose fewest pushes is its depth;
//  3. floor the solution never uses becomes wall, and the app's Solver must solve the result within
//     its normal budget (hints and "fewest pushes" stay available on every level).
public static class Generator {
    private static readonly Dir[] Dirs = [Dir.Up, Dir.Down, Dir.Left, Dir.Right];

    // One attempt; null when this room or goal choice gives no good level (callers retry).
    public static GeneratedLevel? TryGenerate(Random rng, GeneratorSettings s, CancellationToken cancel = default) {
        var open = Room(rng, s);
        var cells = Cells(open);
        if (cells.Count < s.Boxes * 3 + 6) {
            return null;
        }
        var goals = cells.OrderBy(_ => rng.Next()).Take(s.Boxes).ToHashSet();
        var start = FarthestPull(open, goals, s, rng, cancel);
        if (start == null || start.Value.Depth < s.MinPushes) {
            return null;
        }

        var level = Build(open, goals, start.Value.Boxes, start.Value.Player);
        var lurd = Solver.Solve(new GameState(level), s.SolverStates, cancel);
        if (lurd == null) {
            return null;
        }

        // Drop the floor the solution never touches, then solve again (the fewest pushes can only grow).
        var used = Used(level, lurd);
        var tight = new bool[open.GetLength(0), open.GetLength(1)];
        foreach (var p in used) {
            tight[p.R, p.C] = true;
        }
        try {
            level = Build(tight, goals, start.Value.Boxes, start.Value.Player);
        } catch (FormatException) {
            return null;   // a box that never moves is cut off from the floor: not a good level anyway
        }
        var pushes = Solver.SolvePushes(new GameState(level), s.SolverStates, cancel);
        lurd = pushes == null ? null : Solver.Solve(new GameState(level), s.SolverStates, cancel);
        if (pushes == null || lurd == null) {
            return null;
        }

        int changes = BoxChanges(pushes, out int movedBoxes);
        if (pushes.Count < s.MinPushes || pushes.Count > s.MaxPushes || changes < s.MinBoxChanges || movedBoxes < s.Boxes) {
            return null;
        }
        return new GeneratedLevel(level, lurd, pushes.Count, lurd.Length, changes);
    }

    // The level as map rows: walls only where they touch the floor, cropped to the floor plus its wall.
    public static IReadOnlyList<string> Rows(Level level) {
        int r0 = level.Floor.Min(p => p.R) - 1, r1 = level.Floor.Max(p => p.R) + 1;
        int c0 = level.Floor.Min(p => p.C) - 1, c1 = level.Floor.Max(p => p.C) + 1;
        var boxes = level.StartBoxes.ToHashSet();
        var rows = new List<string>();
        for (int r = r0; r <= r1; r++) {
            var line = new char[c1 - c0 + 1];
            for (int c = c0; c <= c1; c++) {
                var p = new Pos(r, c);
                char ch;
                if (level.Floor.Contains(p)) {
                    bool goal = level.IsGoal(p);
                    ch = boxes.Contains(p) ? (goal ? '*' : '$') : p == level.Start ? (goal ? '+' : '@') : goal ? '.' : ' ';
                } else {
                    bool touches = false;
                    for (int dr = -1; dr <= 1 && !touches; dr++) {
                        for (int dc = -1; dc <= 1 && !touches; dc++) {
                            touches = level.Floor.Contains(new Pos(r + dr, c + dc));
                        }
                    }
                    ch = touches ? '#' : ' ';
                }
                line[c - c0] = ch;
            }
            rows.Add(new string(line).TrimEnd());
        }
        return rows;
    }

    // ---------------------------------------------------------------------
    // Room
    // ---------------------------------------------------------------------

    private static bool[,] Room(Random rng, GeneratorSettings s) {
        int rows = s.Rows, cols = s.Cols;
        var open = new bool[rows, cols];
        for (int r = 1; r < rows - 1; r++) {
            for (int c = 1; c < cols - 1; c++) {
                open[r, c] = true;
            }
        }

        // Cut up to two corners for an irregular outline.
        int cuts = rng.Next(3);
        for (int i = 0; i < cuts; i++) {
            int h = rng.Next(1, Math.Max(2, (rows - 2) / 3 + 1));
            int w = rng.Next(1, Math.Max(2, (cols - 2) / 3 + 1));
            bool top = rng.Next(2) == 0, left = rng.Next(2) == 0;
            for (int r = 0; r < h; r++) {
                for (int c = 0; c < w; c++) {
                    open[top ? 1 + r : rows - 2 - r, left ? 1 + c : cols - 2 - c] = false;
                }
            }
        }

        // Wall pieces: single blocks and short bars.
        int inside = (rows - 2) * (cols - 2);
        int target = (int)(inside * s.WallDensity);
        for (int placed = 0, tries = 0; placed < target && tries < inside * 4; tries++) {
            int r = rng.Next(1, rows - 1), c = rng.Next(1, cols - 1);
            if (!open[r, c]) {
                continue;
            }
            open[r, c] = false;
            placed++;
            if (rng.NextDouble() < .45) {
                var d = Dirs[rng.Next(4)];
                var (dr, dc) = d.Delta();
                int r2 = r + dr, c2 = c + dc;
                if (r2 > 0 && c2 > 0 && r2 < rows - 1 && c2 < cols - 1 && open[r2, c2]) {
                    open[r2, c2] = false;
                    placed++;
                }
            }
        }

        KeepLargestArea(open);
        FillDeadEnds(open);
        return open;
    }

    private static void KeepLargestArea(bool[,] open) {
        int rows = open.GetLength(0), cols = open.GetLength(1);
        var seen = new bool[rows, cols];
        List<Pos> best = [];
        for (int r = 0; r < rows; r++) {
            for (int c = 0; c < cols; c++) {
                if (!open[r, c] || seen[r, c]) {
                    continue;
                }
                var area = new List<Pos>();
                var stack = new Stack<Pos>();
                stack.Push(new Pos(r, c));
                seen[r, c] = true;
                while (stack.Count > 0) {
                    var p = stack.Pop();
                    area.Add(p);
                    foreach (var d in Dirs) {
                        var n = p.Step(d);
                        if (open[n.R, n.C] && !seen[n.R, n.C]) {
                            seen[n.R, n.C] = true;
                            stack.Push(n);
                        }
                    }
                }
                if (area.Count > best.Count) {
                    best = area;
                }
            }
        }
        var keep = best.ToHashSet();
        for (int r = 0; r < rows; r++) {
            for (int c = 0; c < cols; c++) {
                open[r, c] = open[r, c] && keep.Contains(new Pos(r, c));
            }
        }
    }

    // A floor square with three walls around it is a dead end: no box can leave it, so fill it.
    private static void FillDeadEnds(bool[,] open) {
        bool changed = true;
        while (changed) {
            changed = false;
            for (int r = 1; r < open.GetLength(0) - 1; r++) {
                for (int c = 1; c < open.GetLength(1) - 1; c++) {
                    if (open[r, c] && Dirs.Count(d => { var n = new Pos(r, c).Step(d); return !open[n.R, n.C]; }) >= 3) {
                        open[r, c] = false;
                        changed = true;
                    }
                }
            }
        }
    }

    private static List<Pos> Cells(bool[,] open) {
        var cells = new List<Pos>();
        for (int r = 0; r < open.GetLength(0); r++) {
            for (int c = 0; c < open.GetLength(1); c++) {
                if (open[r, c]) {
                    cells.Add(new Pos(r, c));
                }
            }
        }
        return cells;
    }

    // ---------------------------------------------------------------------
    // Reverse search
    // ---------------------------------------------------------------------

    private readonly record struct PullState(int[] Boxes, int Player, int Depth);

    // Breadth-first over pulls from every solved position (boxes on the goals, the player in any free
    // area). Returns one of the deepest states: its fewest pushes to solve is its depth.
    private static (Pos[] Boxes, Pos Player, int Depth)? FarthestPull(bool[,] open, HashSet<Pos> goals, GeneratorSettings s, Random rng, CancellationToken cancel) {
        var tiles = Cells(open).ToArray();
        var index = new Dictionary<Pos, int>();
        for (int i = 0; i < tiles.Length; i++) {
            index[tiles[i]] = i;
        }
        var next = new int[tiles.Length, 4];
        for (int i = 0; i < tiles.Length; i++) {
            for (int d = 0; d < 4; d++) {
                next[i, d] = index.TryGetValue(tiles[i].Step(Dirs[d]), out int n) ? n : -1;
            }
        }

        var occupied = new bool[tiles.Length];
        var seen = new HashSet<string>();
        var queue = new Queue<PullState>();
        var goalBoxes = goals.Select(g => index[g]).Order().ToArray();

        foreach (int b in goalBoxes) {
            occupied[b] = true;
        }
        var covered = new bool[tiles.Length];
        for (int i = 0; i < tiles.Length; i++) {
            if (occupied[i] || covered[i]) {
                continue;
            }
            var reach = Reach(next, i, occupied);
            for (int j = 0; j < reach.Length; j++) {
                covered[j] |= reach[j];
            }
            if (seen.Add(Key(goalBoxes, Array.IndexOf(reach, true)))) {
                queue.Enqueue(new PullState(goalBoxes, i, 0));
            }
        }
        foreach (int b in goalBoxes) {
            occupied[b] = false;
        }

        int deepest = 0;
        var deep = new List<PullState>();
        while (queue.Count > 0 && seen.Count < s.MaxPullStates) {
            if (cancel.IsCancellationRequested) {
                return null;
            }
            var state = queue.Dequeue();
            if (state.Depth > deepest) {
                deepest = state.Depth;
                deep.Clear();
            }
            if (state.Depth == deepest) {
                deep.Add(state);
            }

            foreach (int b in state.Boxes) {
                occupied[b] = true;
            }
            var reach = Reach(next, state.Player, occupied);
            for (int i = 0; i < state.Boxes.Length; i++) {
                int b = state.Boxes[i];
                for (int d = 0; d < 4; d++) {
                    int stand = next[b, d];               // the player next to the box…
                    int back = stand >= 0 ? next[stand, d] : -1; // …steps back, pulling it
                    if (stand < 0 || back < 0 || !reach[stand] || occupied[back]) {
                        continue;
                    }
                    var boxes = (int[])state.Boxes.Clone();
                    boxes[i] = stand;
                    Array.Sort(boxes);
                    occupied[b] = false;
                    occupied[stand] = true;
                    var area = Reach(next, back, occupied);
                    occupied[stand] = false;
                    occupied[b] = true;
                    if (seen.Add(Key(boxes, Array.IndexOf(area, true)))) {
                        queue.Enqueue(new PullState(boxes, back, state.Depth + 1));
                    }
                }
            }
            foreach (int b in state.Boxes) {
                occupied[b] = false;
            }
        }
        if (deep.Count == 0 || deepest == 0) {
            return null;
        }

        // Several deepest states: take one at random, with the player on a random square of its area.
        var pick = deep[rng.Next(deep.Count)];
        foreach (int b in pick.Boxes) {
            occupied[b] = true;
        }
        var spots = Reach(next, pick.Player, occupied);
        var choices = Enumerable.Range(0, tiles.Length).Where(i => spots[i]).ToArray();
        int player = choices[rng.Next(choices.Length)];
        return (pick.Boxes.Select(b => tiles[b]).ToArray(), tiles[player], deepest);
    }

    private static bool[] Reach(int[,] next, int start, bool[] occupied) {
        var reach = new bool[occupied.Length];
        var stack = new Stack<int>();
        reach[start] = true;
        stack.Push(start);
        while (stack.Count > 0) {
            int p = stack.Pop();
            for (int d = 0; d < 4; d++) {
                int n = next[p, d];
                if (n >= 0 && !reach[n] && !occupied[n]) {
                    reach[n] = true;
                    stack.Push(n);
                }
            }
        }
        return reach;
    }

    private static string Key(int[] boxes, int area) {
        var key = new char[boxes.Length + 1];
        for (int i = 0; i < boxes.Length; i++) {
            key[i] = (char)boxes[i];
        }
        key[^1] = (char)area;
        return new string(key);
    }

    // ---------------------------------------------------------------------
    // Checks
    // ---------------------------------------------------------------------

    private static Level Build(bool[,] open, HashSet<Pos> goals, Pos[] boxes, Pos player) {
        var rows = new List<string>();
        var boxSet = boxes.ToHashSet();
        for (int r = 0; r < open.GetLength(0); r++) {
            var line = new char[open.GetLength(1)];
            for (int c = 0; c < open.GetLength(1); c++) {
                var p = new Pos(r, c);
                bool goal = goals.Contains(p);
                line[c] = !open[r, c] ? '#'
                    : boxSet.Contains(p) ? (goal ? '*' : '$')
                    : p == player ? (goal ? '+' : '@')
                    : goal ? '.' : ' ';
            }
            rows.Add(new string(line));
        }
        return new Level(rows);
    }

    // Every square the player or a box stands on while the solution plays.
    private static HashSet<Pos> Used(Level level, string lurd) {
        var game = new GameState(level);
        var used = new HashSet<Pos> { game.Player };
        used.UnionWith(game.Boxes);
        foreach (char ch in lurd) {
            if (DirExtensions.TryParseLurd(ch, out var d, out _)) {
                game.Move(d);
                used.Add(game.Player);
                used.UnionWith(game.Boxes);
            }
        }
        return used;
    }

    // How often the solution moves on to another box, and how many boxes it moves at all.
    private static int BoxChanges(List<(Pos Box, Dir Dir)> pushes, out int movedBoxes) {
        int changes = 0;
        Pos? last = null;
        var moved = new HashSet<Pos>();     // start squares of the boxes moved, tracked as they travel
        var origin = new Dictionary<Pos, Pos>();
        foreach (var (box, dir) in pushes) {
            var from = origin.TryGetValue(box, out var o) ? o : box;
            origin.Remove(box);
            var to = box.Step(dir);
            origin[to] = from;
            moved.Add(from);
            if (last != null && last != box) {
                changes++;
            }
            last = to;
        }
        movedBoxes = moved.Count;
        return changes;
    }
}
