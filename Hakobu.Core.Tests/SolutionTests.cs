namespace Hakobu.Core.Tests;

using Hakobu.Core;
using Xunit.Abstractions;

public class SolutionTests(ITestOutputHelper output) {
    [Fact]
    public void Microban_5_solution_solves_the_level() {
        var game = new GameState(TestLevels.Microban5);
        var solution = TestLevels.Microban5Solution;

        Assert.Equal(solution.Length, game.Replay(solution));
        Assert.True(game.IsSolved);
        Assert.Equal(25, game.Moves);
        Assert.Equal(8, game.Pushes);
        Assert.Equal(solution, game.Lurd());
    }

    [Fact]
    public void Microban_5_solution_also_solves_the_legacy_copy() {
        var level = TestLevels.Pack("Microban.skbn").Single(l => l.Number == 5);
        var game = new GameState(level);
        Assert.Equal(TestLevels.Microban5Solution.Length, game.Replay(TestLevels.Microban5Solution));
        Assert.True(game.IsSolved);
    }

    public static TheoryData<string> Packs => new() { "Microban.skbn", "MiniCosmos.skbn", "Chuchubi.skbn", "microban-005.xsb", "Shipped/Microban.skbn" };

    // Every stored solution replays to a solved state. Levels without a solution are counted and reported.
    [Theory]
    [MemberData(nameof(Packs))]
    public void Every_stored_solution_replays_to_solved(string file) {
        var parseErrors = new List<string>();
        var levels = TestLevels.Pack(file, parseErrors);
        foreach (var e in parseErrors) {
            output.WriteLine($"{file}: skipped, {e}");
        }

        var failures = new List<string>();
        int withSolution = 0;
        foreach (var level in levels.Where(l => l.Solution != null)) {
            withSolution++;
            var game = new GameState(level);
            int played = game.Replay(level.Solution!);
            if (played != level.Solution!.Length || !game.IsSolved) {
                failures.Add($"{file} level {level.Number} \"{level.Title}\": stopped after {played} of {level.Solution.Length} steps, solved={game.IsSolved}");
            }
        }
        output.WriteLine($"{file}: {levels.Count} levels, {withSolution} with a stored solution, {failures.Count} failing.");
        foreach (var f in failures) {
            output.WriteLine(f);
        }

        Assert.Empty(failures);
    }

    [Fact]
    public void The_shipped_pack_has_the_microban_5_solution() {
        var level = TestLevels.Pack("Shipped/Microban.skbn")[4];
        Assert.Equal(5, level.Number);
        Assert.Equal(TestLevels.Microban5Solution, level.Solution);
    }

    [Fact]
    public void Replay_stops_when_the_case_does_not_match_the_move() {
        var game = new GameState(TestLevels.Microban5);
        // The first step "L" is a push; written as a walk it must stop.
        Assert.Equal(0, game.Replay("luRll"));
        Assert.Equal(0, game.Moves);
    }
}
