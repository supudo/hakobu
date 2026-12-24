namespace Hakobu.Core;

using System.Text;

// Reverse mode (feature-ideas.md idea 32): a level the player has solved, played backwards. The boxes start on the
// goals, the player where the level's solution ends, and the player pulls the boxes back to the squares they started
// on (the targets), then must be able to walk to the level's start square. The moves of a reverse game, reversed, are
// a normal solution, so the fewest pulls equal the level's fewest pushes.
//
// The rules live in GameState (a game of a reversed level pulls and never pushes); this class makes the reversed level.
public static class ReverseMode {
    // The reverse of level: boxes on the goals, the start box squares as goals (the targets), the player where the
    // solution ends. Its Solution is the solution reversed (a fewest-pulls reverse solution when the solution has the
    // fewest pushes). Null when there is no solution (the level's own when none is given) or it doesn't solve the level.
    public static Level? Reversed(this Level level, string? solution = null) {
        if (level.IsReverse) {
            return null;
        }
        solution ??= level.Solution;
        if (string.IsNullOrWhiteSpace(solution)) {
            return null;
        }

        // Play the solution to its solve; letters after the solve are not part of it.
        var sim = new GameState(level);
        var played = new StringBuilder();
        foreach (char ch in solution) {
            if (sim.IsSolved) {
                break;
            }
            if (!DirExtensions.TryParseLurd(ch, out var d, out bool push)) {
                continue;
            }
            if (sim.HasBox(sim.Player.Step(d)) != push || sim.Move(d).Kind == MoveKind.Blocked) {
                return null;
            }
            played.Append(ch);
        }
        if (!sim.IsSolved) {
            return null;
        }

        var boxes = sim.BoxSet();
        var targets = new HashSet<Pos>(level.StartBoxes);
        var rows = new List<string>(level.Rows);
        for (int r = 0; r < level.Rows; r++) {
            var row = new char[level.Cols];
            for (int c = 0; c < level.Cols; c++) {
                var p = new Pos(r, c);
                bool box = boxes.Contains(p), target = targets.Contains(p);
                row[c] = level.Walls.Contains(p) ? '#'
                    : p == sim.Player ? (target ? '+' : '@')
                    : box ? (target ? '*' : '$')
                    : target ? '.'
                    : ' ';
            }
            rows.Add(new string(row));
        }

        return new Level(rows) {
            Number = level.Number,
            Title = level.Title,
            Solution = ReverseLurd(played.ToString()),
            Original = level,
        };
    }

    // Moves in reverse order with every direction flipped; case is kept (a push becomes a pull and back). The reverse
    // of a normal solution solves the reversed level, and the reverse of a reverse game's moves solves the normal level.
    public static string ReverseLurd(string lurd) {
        var sb = new StringBuilder(lurd.Length);
        for (int i = lurd.Length - 1; i >= 0; i--) {
            if (DirExtensions.TryParseLurd(lurd[i], out var d, out bool upper)) {
                sb.Append(d.Opposite().ToLurd(upper));
            }
        }
        return sb.ToString();
    }

    // The reversed level's fewest pulls, as far as the stored solution tells: its pulls.
    public static int? StoredPulls(Level reversed) =>
        string.IsNullOrEmpty(reversed.Solution) ? null : reversed.Solution.Count(char.IsUpper);
}
