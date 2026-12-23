namespace Hakobu.Core.Tests;

using Hakobu.Core;

public class GameStateTests {
    [Fact]
    public void Walk_moves_the_player_and_counts_a_move() {
        var game = new GameState(TestLevels.Map("######|#@  .#|#  $ #|######"));
        var r = game.Move(Dir.Right);
        Assert.Equal(MoveKind.Walk, r.Kind);
        Assert.Equal(new Pos(1, 1), r.From);
        Assert.Equal(new Pos(1, 2), r.To);
        Assert.Equal(new Pos(1, 2), game.Player);
        Assert.Equal(1, game.Moves);
        Assert.Equal(0, game.Pushes);
        Assert.Equal(Dir.Right, game.Facing);
    }

    [Fact]
    public void Wall_blocks_a_move_and_turns_the_player() {
        var game = new GameState(TestLevels.Map("#####|#@$.#|#####"));
        var r = game.Move(Dir.Up);
        Assert.Equal(MoveKind.Blocked, r.Kind);
        Assert.Equal(new Pos(1, 1), game.Player);
        Assert.Equal(0, game.Moves);
        Assert.Equal(Dir.Up, game.Facing);
        Assert.False(game.CanUndo);
    }

    [Fact]
    public void Push_moves_the_box_and_reports_landing_on_a_goal() {
        var game = new GameState(TestLevels.Map("######|#@$ .#|#   $#|#   .#|######"));
        var r1 = game.Move(Dir.Right);
        Assert.Equal(MoveKind.Push, r1.Kind);
        Assert.Equal(0, r1.BoxIndex);
        Assert.Equal(new Pos(1, 2), r1.BoxFrom);
        Assert.Equal(new Pos(1, 3), r1.BoxTo);
        Assert.False(r1.BoxLandedOnGoal);
        Assert.Equal(1, game.Pushes);

        var r2 = game.Move(Dir.Right);
        Assert.True(r2.BoxLandedOnGoal);
        Assert.False(r2.Solved);
        Assert.Equal(1, game.BoxesOnGoals);
        Assert.Equal("RR", game.Lurd());
    }

    [Fact]
    public void Two_boxes_in_a_row_cannot_be_pushed() {
        var game = new GameState(TestLevels.Map("#######|#@$$ ..#|#######"));
        var r = game.Move(Dir.Right);
        Assert.Equal(MoveKind.Blocked, r.Kind);
        Assert.Equal(new Pos(1, 1), game.Player);
        Assert.Equal([new Pos(1, 2), new Pos(1, 3)], game.Boxes);
    }

    [Fact]
    public void A_box_cannot_be_pushed_into_a_wall() {
        var game = new GameState(TestLevels.Map("#####|# @$#|#.  #|#####"));
        Assert.Equal(MoveKind.Blocked, game.Move(Dir.Right).Kind);
        Assert.Equal(new Pos(1, 3), game.Boxes[0]);
    }

    [Fact]
    public void Solving_reports_solved_and_blocks_further_moves() {
        var game = new GameState(TestLevels.Map("#####|#@$.#|#####"));
        var r = game.Move(Dir.Right);
        Assert.True(r.Solved);
        Assert.True(game.IsSolved);
        Assert.Equal(MoveKind.Blocked, game.Move(Dir.Left).Kind);
    }

    [Fact]
    public void Undo_reverses_a_push_and_redo_plays_it_again() {
        var game = new GameState(TestLevels.Map("######|#@$ .#|######"));
        game.Move(Dir.Right);
        game.Move(Dir.Right);
        Assert.Equal(1, game.BoxesOnGoals);

        var u = game.Undo()!;
        Assert.True(u.IsUndo);
        Assert.Equal(MoveKind.Push, u.Kind);
        Assert.Equal(Dir.Right, u.Dir);
        Assert.Equal(new Pos(1, 3), u.From);
        Assert.Equal(new Pos(1, 2), u.To);
        Assert.Equal(new Pos(1, 4), u.BoxFrom);
        Assert.Equal(new Pos(1, 3), u.BoxTo);
        Assert.True(u.BoxLeftGoal);
        Assert.Equal(new Pos(1, 2), game.Player);
        Assert.Equal(new Pos(1, 3), game.Boxes[0]);
        Assert.Equal(1, game.Moves);
        Assert.Equal(1, game.Pushes);
        Assert.Equal(0, game.BoxesOnGoals);
        Assert.Equal(Dir.Right, game.Facing);
        Assert.True(game.CanRedo);

        var r = game.Redo()!;
        Assert.Equal(MoveKind.Push, r.Kind);
        Assert.True(r.Solved);
        Assert.Equal("RR", game.Lurd());
        Assert.False(game.CanRedo);
    }

    [Fact]
    public void Undo_and_redo_return_null_when_empty() {
        var game = new GameState(TestLevels.Microban5);
        Assert.Null(game.Undo());
        Assert.Null(game.Redo());
    }

    [Fact]
    public void Undo_all_returns_to_the_start_and_redo_all_replays() {
        var game = new GameState(TestLevels.Microban5);
        game.Replay(TestLevels.Microban5Solution);
        while (game.Undo() != null) { }
        Assert.Equal(game.Level.Start, game.Player);
        Assert.Equal(game.Level.StartBoxes, game.Boxes);
        Assert.Equal(0, game.Moves);
        Assert.Equal(0, game.Pushes);

        while (game.Redo() != null) { }
        Assert.True(game.IsSolved);
        Assert.Equal(TestLevels.Microban5Solution, game.Lurd());
    }

    [Fact]
    public void A_new_move_clears_redo() {
        var game = new GameState(TestLevels.Map("######|#@  .#|#  $ #|######"));
        game.Move(Dir.Right);
        game.Undo();
        Assert.True(game.CanRedo);
        game.Move(Dir.Down);
        Assert.False(game.CanRedo);
    }

    [Fact]
    public void Restart_resets_the_position_and_clears_redo() {
        var game = new GameState(TestLevels.Microban5);
        game.Replay("LuR");
        game.Undo();
        game.Restart();
        Assert.Equal(game.Level.Start, game.Player);
        Assert.Equal(game.Level.StartBoxes, game.Boxes);
        Assert.Equal(Dir.Down, game.Facing);
        Assert.Equal(0, game.Moves);
        Assert.Equal(0, game.Pushes);
        Assert.Equal("", game.Lurd());
        Assert.True(game.CanUndo);
        Assert.True(game.UndoRestoresAttempt);
        Assert.False(game.CanRedo);
    }

    [Fact]
    public void Boxes_that_start_on_goals_are_counted() {
        var game = new GameState(TestLevels.Map("######|#@*$.#|######"));
        Assert.Equal(1, game.BoxesOnGoals);
        Assert.False(game.IsSolved);
    }
}
