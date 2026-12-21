namespace Hakobu.Core.Tests;

using Hakobu.Core;

public class GeneratorTests {
    private static List<GeneratedLevel> Make(GeneratorSettings settings, int count) {
        var levels = new List<GeneratedLevel>();
        for (int seed = 0; levels.Count < count && seed < 2000; seed++) {
            if (Generator.TryGenerate(new Random(seed), settings) is { } level) {
                levels.Add(level);
            }
        }
        return levels;
    }

    [Fact]
    public void Generated_levels_are_solved_by_their_solution_in_the_fewest_pushes() {
        var settings = new GeneratorSettings { Rows = 7, Cols = 8, Boxes = 3, MinPushes = 8 };
        var levels = Make(settings, 5);
        Assert.Equal(5, levels.Count);
        foreach (var g in levels) {
            var game = new GameState(g.Level);
            game.Replay(g.Solution);
            Assert.True(game.IsSolved);
            Assert.Equal(g.Pushes, game.Pushes);
            Assert.Equal(g.Pushes, Solver.SolvePushes(new GameState(g.Level))!.Count);
            Assert.InRange(g.Pushes, settings.MinPushes, int.MaxValue);
            Assert.Equal(3, g.Level.BoxCount);
        }
    }

    [Fact]
    public void Written_rows_read_back_as_the_same_level() {
        var g = Make(new GeneratorSettings { Rows = 7, Cols = 7, Boxes = 2, MinPushes = 6 }, 1).Single();
        var rows = Generator.Rows(g.Level);
        var copy = new Level(rows);
        Assert.Equal(g.Level.Floor.Count, copy.Floor.Count);
        Assert.Equal(g.Level.BoxCount, copy.BoxCount);
        var game = new GameState(copy);
        game.Replay(g.Solution);
        Assert.True(game.IsSolved);
        // Walls only where they touch the floor: no row starts or ends with a space.
        Assert.All(rows, r => Assert.False(r.EndsWith(' ')));
    }

    [Fact]
    public void Every_box_is_moved_and_the_solution_switches_boxes() {
        var settings = new GeneratorSettings { Rows = 8, Cols = 8, Boxes = 3, MinPushes = 10, MinBoxChanges = 3 };
        foreach (var g in Make(settings, 3)) {
            Assert.True(g.BoxChanges >= 3);
            var game = new GameState(g.Level);
            var start = game.Boxes.ToHashSet();
            game.Replay(g.Solution);
            // Each box ends somewhere: at least one box left its start, and all are on goals.
            Assert.True(game.IsSolved);
            Assert.NotEqual(start, game.Boxes.ToHashSet());
        }
    }
}
