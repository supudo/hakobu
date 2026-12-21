namespace Hakobu.Core;

// The next push of a known solution: push the box on Box one tile toward Dir.
public sealed record PushHint(Pos Box, Dir Dir) {
    public Pos Stand => Box.Step(Dir.Opposite());
    public Pos Target => Box.Step(Dir);
}

public static class Hints {
    // Finds the next push of solution that continues from the current position. The player
    // may have walked anywhere: a solution state matches when its boxes are where the current boxes are and
    // the player can walk to where the solution's player stood. Returns null when there is no solution, the
    // level is solved, or the current position is not on the solution's path.
    public static PushHint? NextPush(GameState game, string? solution) {
        if (string.IsNullOrWhiteSpace(solution) || game.IsSolved) {
            return null;
        }

        var current = game.BoxSet();
        var reachable = game.ReachableTiles();
        var sim = new GameState(game.Level);
        PushHint? best = null;

        foreach (char ch in solution) {
            if (!DirExtensions.TryParseLurd(ch, out var d, out _)) {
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
