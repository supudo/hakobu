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

        sb.Append($" {game.BoxesOnGoals} of {game.Boxes.Count} boxes on goals.");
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
        if (game.HasBox(p)) {
            return goal ? "box on goal" : "box";
        }

        return goal ? "goal" : "floor";
    }

    // Where the boxes are, e.g. "Box 1, row 3, column 4, on a goal."
    public static string WhereAreTheBoxes(GameState game) {
        var sb = new StringBuilder();
        for (int i = 0; i < game.Boxes.Count; i++) {
            var b = game.Boxes[i];
            sb.Append($"Box {i + 1}, row {b.R + 1}, column {b.C + 1}{(game.Level.IsGoal(b) ? ", on a goal" : "")}. ");
        }
        return sb.ToString().TrimEnd();
    }
}
