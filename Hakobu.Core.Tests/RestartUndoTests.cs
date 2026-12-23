namespace Hakobu.Core.Tests;

using Hakobu.Core;

// A restart is a step in the undo history: Undo right after it brings the earlier attempt back.
public class RestartUndoTests {
    // Player, boxes, facing and counters, for comparing two moments of one game.
    private static (Pos Player, Pos[] Boxes, Dir Facing, int Moves, int Pushes, int OnGoals, string Lurd) Snap(GameState g) =>
        (g.Player, [.. g.Boxes], g.Facing, g.Moves, g.Pushes, g.BoxesOnGoals, g.Lurd());

    private static void AssertSame((Pos, Pos[], Dir, int, int, int, string) expected, GameState game) {
        var actual = Snap(game);
        Assert.Equal(expected.Item1, actual.Player);
        Assert.Equal(expected.Item2, actual.Boxes);
        Assert.Equal(expected.Item3, actual.Facing);
        Assert.Equal(expected.Item4, actual.Moves);
        Assert.Equal(expected.Item5, actual.Pushes);
        Assert.Equal(expected.Item6, actual.OnGoals);
        Assert.Equal(expected.Item7, actual.Lurd);
    }

    // Microban 5's solution, cut before the last push so the level is not solved.
    private static string Partial => TestLevels.Microban5Solution[..^1];

    [Fact]
    public void Undo_after_a_restart_brings_back_the_whole_position() {
        var game = new GameState(TestLevels.Microban5);
        game.Replay(Partial);
        game.Move(Dir.Up);   // a blocked or real step: either way, the facing to bring back
        var before = Snap(game);
        Assert.True(before.Pushes > 0 && before.OnGoals > 0);

        game.Restart();
        var r = game.Undo();
        Assert.NotNull(r);
        Assert.Equal(MoveKind.Restore, r.Kind);
        Assert.True(r.IsUndo);
        Assert.Equal(game.Level.Start, r.From);
        Assert.Equal(before.Player, r.To);
        AssertSame(before, game);
        Assert.False(game.UndoRestoresAttempt);
        Assert.Equal(0, game.RestartPoints);
    }

    [Fact]
    public void Moves_after_a_restart_are_undone_before_the_restart() {
        var game = new GameState(TestLevels.Microban5);
        game.Replay("LuR");
        var first = Snap(game);
        game.Restart();
        Assert.Equal(2, game.Replay("Lu"));
        Assert.False(game.UndoRestoresAttempt);

        Assert.Equal(MoveKind.Walk, game.Undo()!.Kind);
        Assert.Equal(MoveKind.Push, game.Undo()!.Kind);
        Assert.Equal(0, game.Moves);
        Assert.True(game.UndoRestoresAttempt);

        Assert.Equal(MoveKind.Restore, game.Undo()!.Kind);
        AssertSame(first, game);
    }

    [Fact]
    public void Several_restarts_stack() {
        var game = new GameState(TestLevels.Microban5);
        game.Replay("LuR");
        var first = Snap(game);
        game.Restart();
        Assert.Equal(1, game.Replay("L"));
        var second = Snap(game);
        game.Restart();
        Assert.Equal(2, game.RestartPoints);

        Assert.Equal(MoveKind.Restore, game.Undo()!.Kind);
        AssertSame(second, game);
        game.Undo();   // the push of the second attempt
        Assert.Equal(MoveKind.Restore, game.Undo()!.Kind);
        AssertSame(first, game);

        while (game.Undo() != null) { }
        Assert.Equal(game.Level.Start, game.Player);
        Assert.False(game.CanUndo);
    }

    [Fact]
    public void Redo_after_undoing_a_restart_restarts_again() {
        var game = new GameState(TestLevels.Microban5);
        game.Replay("LuR");
        var first = Snap(game);
        game.Restart();
        game.Undo();
        Assert.True(game.CanRedo);

        var r = game.Redo();
        Assert.NotNull(r);
        Assert.Equal(MoveKind.Restore, r.Kind);
        Assert.False(r.IsUndo);
        Assert.Equal(first.Player, r.From);
        Assert.Equal(game.Level.Start, r.To);
        Assert.Equal(0, game.Moves);
        Assert.Equal(game.Level.StartBoxes, game.Boxes);
        Assert.False(game.CanRedo);

        game.Undo();   // and back again
        AssertSame(first, game);
    }

    [Fact]
    public void Redo_puts_back_the_old_moves_before_the_restart() {
        var game = new GameState(TestLevels.Microban5);
        game.Replay("LuR");
        game.Restart();
        game.Undo();   // the restart
        game.Undo();   // R of the old attempt
        Assert.Equal("Lu", game.Lurd());

        Assert.Equal(MoveKind.Push, game.Redo()!.Kind);
        Assert.Equal("LuR", game.Lurd());
        Assert.Equal(MoveKind.Restore, game.Redo()!.Kind);
        Assert.Equal(0, game.Moves);
        Assert.Null(game.Redo());
    }

    [Fact]
    public void A_new_move_after_undoing_a_restart_clears_redo() {
        var game = new GameState(TestLevels.Microban5);
        game.Replay("LuR");
        game.Restart();
        game.Undo();
        Assert.True(game.CanRedo);
        game.Move(Dir.Left);
        Assert.False(game.CanRedo);
    }

    [Fact]
    public void Restart_with_no_moves_adds_no_restart_point() {
        var game = new GameState(TestLevels.Microban5);
        game.Restart();
        Assert.Equal(0, game.RestartPoints);
        Assert.False(game.CanUndo);

        game.Replay("L");
        game.Undo();
        game.Restart();
        Assert.Equal(0, game.RestartPoints);
        Assert.False(game.CanUndo);
        Assert.False(game.CanRedo);
    }

    [Fact]
    public void ResetToStart_leaves_no_restart_point() {
        var game = new GameState(TestLevels.Microban5);
        game.Replay("LuR");
        game.Restart();
        game.Replay("Lu");
        game.Undo();
        game.ResetToStart();
        Assert.Equal(game.Level.Start, game.Player);
        Assert.Equal(game.Level.StartBoxes, game.Boxes);
        Assert.Equal(0, game.Moves);
        Assert.Equal(0, game.Pushes);
        Assert.Equal(0, game.RestartPoints);
        Assert.False(game.CanUndo);
        Assert.False(game.CanRedo);
    }

    [Fact]
    public void Lurd_and_Replay_cover_only_the_current_attempt() {
        var game = new GameState(TestLevels.Microban5);
        game.Replay("LuR");
        game.Restart();
        Assert.Equal("", game.Lurd());
        Assert.Equal(2, game.Replay("Lu"));
        Assert.Equal("Lu", game.Lurd());
        Assert.Equal(2, game.Moves);

        // A copy replayed from the current attempt's LURD matches it (Play's saved game, hints).
        var copy = new GameState(game.Level);
        copy.Replay(game.Lurd());
        Assert.Equal(game.Player, copy.Player);
        Assert.Equal(game.Boxes, copy.Boxes);
    }

    [Fact]
    public void Solving_after_undoing_a_restart_works() {
        var game = new GameState(TestLevels.Microban5);
        game.Replay(Partial);
        game.Restart();
        game.Undo();
        var r = game.Move(TestLevels.Microban5Solution[^1] switch {
            'L' => Dir.Left,
            'R' => Dir.Right,
            'U' => Dir.Up,
            _ => Dir.Down,
        });
        Assert.True(r.Solved);
        Assert.Equal(TestLevels.Microban5Solution, game.Lurd());
    }
}
