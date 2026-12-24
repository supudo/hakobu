namespace Hakobu.Core;

using System.Text;

// Plain-language board descriptions for screen readers. Rows and columns are 1-based.
public static class BoardDescriber {
    // E.g. "Player, row 4, column 5. Up: box, then goal. Down: box. Left: box. Right: box. 0 of 4 boxes on goals."
    public static string Describe(GameState game) {
        var sb = new StringBuilder();
        sb.Append($"Player, row {game.Player.R + 1}, column {game.Player.C + 1}.");
        foreach (var d in DirExtensions.All) {
            sb.Append($" {d}: {Look(game, d)}.");
        }

        if (game.IsReverse) {
            if (game.GrabDir is Dir held) {
                sb.Append($" Holding the box {Where(held)}. Move {held.Opposite().ToString().ToLowerInvariant()} to pull it.");
            }
            sb.Append($" {game.BoxesOnGoals} of {game.Boxes.Count} boxes on targets.");
            var start = game.Level.ReturnSquare;
            sb.Append($" Start square, row {start.R + 1}, column {start.C + 1}, {(game.ReturnReachable ? "reachable" : "not reachable yet")}.");
        } else {
            sb.Append($" {game.BoxesOnGoals} of {game.Boxes.Count} boxes on goals.");
        }
        if (game.IsSolved) {
            sb.Append(" Solved.");
        }

        return sb.ToString();
    }

    // What lies in one direction from the player: the first tile and, for a box, the tile behind it.
    public static string Look(GameState game, Dir d) {
        var p = game.Player.Step(d);
        var first = TileName(game, p);
        if (game.HasBox(p)) {
            var behind = p.Step(d);
            return $"{first}, then {TileName(game, behind)}";
        }
        return first;
    }

    public static string TileName(GameState game, Pos p) {
        if (game.Level.IsWall(p)) {
            return "wall";
        }

        bool goal = game.Level.IsGoal(p);
        if (game.IsReverse) {
            if (game.HasBox(p)) {
                return goal ? "box on a target" : "box";
            }
            return goal ? "target" : p == game.Level.ReturnSquare ? "start square" : "floor";
        }
        if (game.HasBox(p)) {
            return goal ? "box on goal" : "box";
        }

        return goal ? "goal" : "floor";
    }

    // A direction as the screen reader says where something is: above, below, to the left, to the right.
    public static string Where(Dir d) => d switch {
        Dir.Up => "above",
        Dir.Down => "below",
        Dir.Left => "to the left",
        _ => "to the right",
    };

    // Where the boxes are, e.g. "Box 1, row 3, column 4, on a goal."
    public static string WhereAreTheBoxes(GameState game) {
        var sb = new StringBuilder();
        for (int i = 0; i < game.Boxes.Count; i++) {
            var b = game.Boxes[i];
            string on = game.IsReverse ? ", on a target" : ", on a goal";
            sb.Append($"Box {i + 1}, row {b.R + 1}, column {b.C + 1}{(game.Level.IsGoal(b) ? on : "")}. ");
        }
        return sb.ToString().TrimEnd();
    }

    // Reverse mode: where the targets are, e.g. "Target 1, row 2, column 4, with a box."
    public static string WhereAreTheTargets(GameState game) {
        var sb = new StringBuilder();
        int n = 1;
        foreach (var t in game.Level.Goals.OrderBy(p => p.R).ThenBy(p => p.C)) {
            sb.Append($"Target {n++}, row {t.R + 1}, column {t.C + 1}{(game.HasBox(t) ? ", with a box" : "")}. ");
        }
        return sb.ToString().TrimEnd();
    }
}
