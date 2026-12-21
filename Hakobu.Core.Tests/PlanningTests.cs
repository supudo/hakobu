namespace Hakobu.Core.Tests;

using Hakobu.Core;

public class PlanningTests {
    private static void Play(GameState game, IEnumerable<Dir> moves) {
        foreach (var d in moves) {
            Assert.NotEqual(MoveKind.Blocked, game.Move(d).Kind);
        }
    }

    [Fact]
    public void PathTo_finds_the_shortest_walk_around_boxes() {
        //  #######
        //  #@ $ .#
        //  #     #
        //  #######
        var game = new GameState(TestLevels.Map("#######|#@ $ .#|#     #|#######"));
        var path = game.PathTo(new Pos(1, 4));
        Assert.NotNull(path);
        Assert.Equal(5, path!.Count);           // around the box: d r r r u, or similar
        Play(game, path);
        Assert.Equal(new Pos(1, 4), game.Player);
        Assert.Equal(0, game.Pushes);
    }

    [Fact]
    public void PathTo_returns_null_for_walls_boxes_and_closed_areas() {
        var game = new GameState(TestLevels.Map("#######|#@$ #.#|#######"));
        Assert.Null(game.PathTo(new Pos(0, 0)));   // wall / outside
        Assert.Null(game.PathTo(new Pos(1, 2)));   // box
        Assert.Null(game.PathTo(new Pos(1, 3)));   // behind the box
        Assert.Empty(game.PathTo(new Pos(1, 1))!); // already there
    }

    [Fact]
    public void PlanPush_moves_the_box_to_the_target() {
        var game = new GameState(TestLevels.Microban5);
        // The player starts boxed in; only the box on its left, at (3,3), can move. Push it left once.
        int box = game.BoxAt(new Pos(3, 3));
        var plan = game.PlanPush(box, new Pos(3, 2));
        Assert.NotNull(plan);
        Assert.Equal([Dir.Left], plan);
        Play(game, plan!);
        Assert.Equal(new Pos(3, 2), game.Boxes[box]);
        Assert.Equal(1, game.Pushes);
        // A box the player cannot get behind has no plan.
        Assert.Null(new GameState(TestLevels.Microban5).PlanPush(game.BoxAt(new Pos(2, 4)), new Pos(2, 3)));
    }

    [Fact]
    public void PlanPush_uses_the_fewest_pushes() {
        var game = new GameState(TestLevels.Map("########|#@     #|# $    #|#      #|#    . #|########"));
        var plan = game.PlanPush(0, new Pos(4, 5));
        Assert.NotNull(plan);
        Play(game, plan!);
        Assert.Equal(new Pos(4, 5), game.Boxes[0]);
        Assert.Equal(5, game.Pushes);           // 3 right + 2 down is the minimum
        Assert.True(game.IsSolved);
    }

    [Fact]
    public void PlanPush_returns_null_when_impossible() {
        var game = new GameState(TestLevels.Map("######|#@ $.#|######"));
        Assert.Null(game.PlanPush(0, new Pos(1, 2)));   // cannot pull a box back
        Assert.Null(game.PlanPush(0, new Pos(0, 0)));   // wall
        Assert.Empty(game.PlanPush(0, new Pos(1, 3))!); // already there
    }

    [Fact]
    public void PlanPush_does_not_move_other_boxes() {
        var game = new GameState(TestLevels.Microban5);
        var before = game.Boxes.ToArray();
        int box = game.BoxAt(new Pos(3, 3));
        var plan = game.PlanPush(box, new Pos(4, 2));   // left, walk round, then down
        Assert.NotNull(plan);
        Play(game, plan!);
        Assert.Equal(2, game.Pushes);
        Assert.Equal(new Pos(4, 2), game.Boxes[box]);
        for (int i = 0; i < before.Length; i++) {
            if (i != box) {
                Assert.Equal(before[i], game.Boxes[i]);
            }
        }
    }

    [Fact]
    public void Corner_dead_lock_is_detected_away_from_goals_only() {
        var game = new GameState(TestLevels.Map("######|#    #|# $@ #|#  . #|######"));
        Assert.Empty(game.CornerDeadlocks());
        // Push the box left against the wall: (2,1) has a wall on the left but is open up and down.
        Assert.Equal(MoveKind.Push, game.Move(Dir.Left).Kind);
        Assert.Empty(game.CornerDeadlocks());

        var cornered = new GameState(TestLevels.Map("######|# $  #|#  @ #|#  . #|######"));
        cornered.Move(Dir.Up);   // player (1,3)
        cornered.Move(Dir.Left); // pushes box from (1,2) to (1,1): top-left corner
        Assert.Equal([0], cornered.CornerDeadlocks());
        Assert.True(Deadlocks.IsCornerDeadlock(cornered.Level, new Pos(1, 1)));
        Assert.False(Deadlocks.IsCornerDeadlock(cornered.Level, new Pos(3, 3)));   // a goal in a spot is fine
    }

    [Fact]
    public void Box_on_a_goal_in_a_corner_is_not_a_dead_lock() {
        var game = new GameState(TestLevels.Map("#####|#*@ #|#   #|#####"));
        Assert.Empty(game.CornerDeadlocks());
    }

    [Fact]
    public void Hint_follows_the_solution_from_the_start() {
        var game = new GameState(TestLevels.Microban5);
        var hint = Hints.NextPush(game, TestLevels.Microban5Solution);
        Assert.Equal(new PushHint(new Pos(3, 3), Dir.Left), hint);
    }

    [Fact]
    public void Hint_ignores_extra_walking() {
        var game = new GameState(TestLevels.Microban5);
        game.Replay("L");   // first push of the solution
        game.Move(Dir.Right);
        var hint = Hints.NextPush(game, TestLevels.Microban5Solution);
        // The solution continues "uR": push the box at (2,4) right.
        Assert.Equal(new PushHint(new Pos(2, 4), Dir.Right), hint);
    }

    [Fact]
    public void Hint_is_null_off_the_solution_or_without_one() {
        var game = new GameState(TestLevels.Microban5);
        Assert.Null(Hints.NextPush(game, null));
        game.Move(Dir.Right);   // a push the solution never makes
        Assert.Null(Hints.NextPush(game, TestLevels.Microban5Solution));
    }

    [Fact]
    public void Hints_walk_the_whole_solution() {
        var game = new GameState(TestLevels.Microban5);
        int guard = 0;
        while (!game.IsSolved && guard++ < 20) {
            var hint = Hints.NextPush(game, TestLevels.Microban5Solution);
            Assert.NotNull(hint);
            var walk = game.PathTo(hint!.Stand);
            Assert.NotNull(walk);
            Play(game, walk!);
            Assert.Equal(MoveKind.Push, game.Move(hint.Dir).Kind);
        }
        Assert.True(game.IsSolved);
        Assert.Equal(8, game.Pushes);
    }

    [Fact]
    public void Board_description_names_the_neighbours() {
        var game = new GameState(TestLevels.Microban5);
        var text = BoardDescriber.Describe(game);
        Assert.StartsWith("Player, row 4, column 5.", text);
        Assert.Contains("Up: box, then floor.", text);
        Assert.Contains("0 of 4 boxes on goals.", text);
    }
}
