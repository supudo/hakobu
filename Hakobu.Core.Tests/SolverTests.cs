namespace Hakobu.Core.Tests;

using System.Diagnostics;
using Hakobu.Core;
using Xunit.Abstractions;

public class SolverTests(ITestOutputHelper output) {
    [Fact]
    public void Microban_5_is_solved_in_the_fewest_pushes() {
        var game = new GameState(TestLevels.Microban5);
        var pushes = Solver.SolvePushes(game);
        Assert.NotNull(pushes);
        // The stored solution has 8 pushes; the push-optimal one has 6 (it replays to solved below).
        Assert.Equal(6, pushes.Count);
    }

    [Fact]
    public void The_solution_replays_to_solved() {
        var game = new GameState(TestLevels.Microban5);
        var lurd = Solver.Solve(game);
        Assert.NotNull(lurd);
        Assert.Equal(lurd.Length, game.Replay(lurd));
        Assert.True(game.IsSolved);
    }

    [Fact]
    public void It_solves_from_the_middle_of_a_game() {
        var game = new GameState(TestLevels.Microban5);
        game.Replay("LuRll");   // one push and some walking
        var lurd = Solver.Solve(game);
        Assert.NotNull(lurd);
        Assert.Equal(lurd.Length, game.Replay(lurd));
        Assert.True(game.IsSolved);
    }

    [Fact]
    public void A_box_in_a_corner_has_no_solution() {
        var game = new GameState(TestLevels.Map("#####|#$  #|#  .#|#@  #|#####"));
        Assert.Null(Solver.SolvePushes(game));
        Assert.Null(Solver.Solve(game));
    }

    [Fact]
    public void A_solved_level_needs_no_pushes() {
        var game = new GameState(TestLevels.Map("####|#@*#|####"));
        Assert.Empty(Solver.SolvePushes(game)!);
    }

    // Every level of the shipped pack can be hinted: each is solved, and the solution replays.
    [Fact]
    public void Every_shipped_microban_level_is_solved() {
        var levels = TestLevels.Pack("MicrobanSolved.skbn");
        var failed = new List<int>();
        for (int i = 0; i < levels.Count; i++) {
            var clock = Stopwatch.StartNew();
            var game = new GameState(levels[i]);
            var lurd = Solver.Solve(game);
            output.WriteLine($"Level {i + 1}: {(lurd == null ? "not solved" : $"{lurd.Count(char.IsUpper)} pushes")} in {clock.ElapsedMilliseconds} ms");
            if (lurd == null || game.Replay(lurd) != lurd.Length || !game.IsSolved) {
                failed.Add(i + 1);
            }
        }
        Assert.Empty(failed);
    }
}
