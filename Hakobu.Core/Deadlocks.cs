namespace Hakobu.Core;

// Simple dead-lock check, used for the optional "This box is stuck" warning.
public static class Deadlocks {
    // True when a box on this tile can never move again and is not on a goal: it sits in a corner, with a
    // wall (or outside space) on one vertical side and one horizontal side.
    public static bool IsCornerDeadlock(Level level, Pos box) {
        if (level.IsGoal(box)) {
            return false;
        }

        bool vertical = level.IsWall(box.Step(Dir.Up)) || level.IsWall(box.Step(Dir.Down));
        bool horizontal = level.IsWall(box.Step(Dir.Left)) || level.IsWall(box.Step(Dir.Right));
        return vertical && horizontal;
    }

    // Indexes of the boxes stuck in a corner away from a goal.
    public static IEnumerable<int> CornerDeadlocks(this GameState game) {
        for (int i = 0; i < game.Boxes.Count; i++) {
            if (IsCornerDeadlock(game.Level, game.Boxes[i])) {
                yield return i;
            }
        }
    }
}
