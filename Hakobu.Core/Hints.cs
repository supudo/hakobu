namespace Hakobu.Core;

// The next push of a known solution: push the box on Box one tile toward Dir. In reverse mode (Pull) the next pull:
// stand beside the box on its Dir side, grab it and step toward Dir; Steps is how many pulls in a row the solution
// makes that way.
public sealed record PushHint(Pos Box, Dir Dir, bool Pull = false, int Steps = 1) {
    // Where the player stands for the push or the pull.
    public Pos Stand => Pull ? Box.Step(Dir) : Box.Step(Dir.Opposite());
    // Where the box ends up.
    public Pos Target => Box.Step(Dir);
    // Where the player ends up.
    public Pos PlayerEnd => Pull ? Stand.Step(Dir) : Box;
}

public static class Hints {
    // Finds the next push of solution that continues from the current position. The player
    // may have walked anywhere: a solution state matches when its boxes are where the current boxes are and
    // the player can walk to where the solution's player stood. Returns null when there is no solution, the
    // level is solved, or the current position is not on the solution's path. Reverse mode: the next pull (upper case
    // letters of the solution are pulls).
    public static PushHint? NextPush(GameState game, string? solution) {
        if (string.IsNullOrWhiteSpace(solution) || game.IsSolved) {
            return null;
        }

        var current = game.BoxSet();
        var reachable = game.ReachableTiles();
        var sim = new GameState(game.Level);
        PushHint? best = null;
        var letters = solution.Where(ch => DirExtensions.TryParseLurd(ch, out _, out _)).ToArray();

        for (int i = 0; i < letters.Length; i++) {
            DirExtensions.TryParseLurd(letters[i], out var d, out bool upper);
            if (game.IsReverse) {
                if (upper && reachable.Contains(sim.Player) && current.SetEquals(sim.Boxes)) {
                    int steps = 1;
                    while (i + steps < letters.Length && letters[i + steps] == letters[i]) {
                        steps++;
                    }
                    best = new PushHint(sim.Player.Step(d.Opposite()), d, Pull: true, Steps: steps);
                }
                if (sim.MoveAs(d, upper).Kind == MoveKind.Blocked) {
                    return best;
                }
                continue;
            }

            var to = sim.Player.Step(d);
            if (sim.HasBox(to)) {
                // A push from this state: keep the latest one that matches, so a position the solution visits
                // twice gets the later (closer to solved) hint.
                if (reachable.Contains(sim.Player) && current.SetEquals(sim.Boxes)) {
                    best = new PushHint(to, d);
                }
            }
            if (sim.Move(d).Kind == MoveKind.Blocked) {
                return best;
            }
        }
        return best;
    }
}
