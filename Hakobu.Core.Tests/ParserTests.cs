namespace Hakobu.Core.Tests;

using Hakobu.Core;

public class ParserTests {
    [Theory]
    [InlineData("Microban.skbn", 36)]
    [InlineData("MiniCosmos.skbn", 38)]
    public void Legacy_packs_parse_every_level(string file, int expected) {
        var levels = TestLevels.Pack(file);
        Assert.Equal(expected, levels.Count);
        Assert.All(levels, l => Assert.False(string.IsNullOrWhiteSpace(l.Title)));
    }

    [Theory]
    [InlineData("MiniCosmos.skbn")]
    [InlineData("Chuchubi.skbn")]
    public void Legacy_level_numbers_run_in_order(string file) {
        var numbers = TestLevels.Pack(file, new List<string>()).Select(l => l.Number).ToList();
        Assert.Equal(numbers.Order(), numbers);
        Assert.Equal(numbers.Distinct(), numbers);
    }

    [Fact]
    public void Microban_has_two_different_levels_numbered_27() {
        // Known quirk of the legacy data: the 25th block is a second "Microban 27" with a different map.
        var levels = TestLevels.Pack("Microban.skbn");
        var twentySevens = levels.Where(l => l.Number == 27).ToList();
        Assert.Equal(2, twentySevens.Count);
        Assert.NotEqual(twentySevens[0].Map, twentySevens[1].Map);
        Assert.Equal(27, levels[24].Number);
        Assert.Equal(Enumerable.Range(1, 35), levels.Select(l => l.Number).Distinct().Order());
    }

    [Fact]
    public void Chuchubi_32_has_more_boxes_than_goals_and_is_reported() {
        // Known bad level in the legacy data: 25 boxes and 24 goals. Strict parsing throws; lenient parsing skips it.
        var ex = Assert.Throws<FormatException>(() => TestLevels.Pack("Chuchubi.skbn"));
        Assert.Contains("Level 32", ex.Message);

        var errors = new List<string>();
        var levels = LevelParser.ParseSkbn(TestLevels.Read("Chuchubi.skbn"), errors);
        Assert.Equal(34, levels.Count);
        Assert.DoesNotContain(levels, l => l.Number == 32);
        var error = Assert.Single(errors);
        Assert.Contains("25 boxes but 24 goals", error);
    }

    // Every pack the app ships: 40 to 100 levels (documentation/generate-paid-packs.md), none skipped, and each
    // level's stored solution solves it.
    public static TheoryData<string> ShippedPacks => [.. Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Levels", "Shipped"), "*.skbn")
        .Select(f => "Shipped/" + Path.GetFileName(f))];

    [Theory]
    [MemberData(nameof(ShippedPacks))]
    public void Shipped_packs_parse_and_their_solutions_solve(string file) {
        var errors = new List<string>();
        var levels = TestLevels.Pack(file, errors);
        Assert.Empty(errors);
        Assert.InRange(levels.Count, 40, 100);
        Assert.All(levels, level => {
            Assert.NotNull(level.Solution);
            var game = new GameState(level);
            game.Replay(level.Solution!);
            Assert.True(game.IsSolved, $"{file} {level.Title}");
        });
    }

    [Fact]
    public void Skbn_without_an_errors_list_throws_on_a_bad_level_number() {
        Assert.Throws<FormatException>(() => LevelParser.ParseSkbn("x\nA\n\n#####\n#@$.#\n#####\n~~~~~~~~\n"));
    }

    [Fact]
    public void Skbn_with_an_errors_list_skips_a_bad_level_number() {
        var errors = new List<string>();
        var levels = LevelParser.ParseSkbn("x\nA\n\n#####\n#@$.#\n#####\n~~~~~~~~\n2\nB\n\n#####\n#@$.#\n#####\n~~~~~~~~\n", errors);
        Assert.Equal(2, Assert.Single(levels).Number);
        Assert.Contains("not a number", Assert.Single(errors));
    }

    [Fact]
    public void Skbn_reads_number_title_solution_and_map() {
        const string text = "7\nTiny\nrR\n#####\n#@$.#\n#####\n~~~~~~~~\n8\nTiny two\n\n#####\n#.$@#\n#####\n~~~~~~~~";
        var levels = LevelParser.ParseSkbn(text);
        Assert.Equal(2, levels.Count);
        Assert.Equal(7, levels[0].Number);
        Assert.Equal("Tiny", levels[0].Title);
        Assert.Equal("rR", levels[0].Solution);
        Assert.Null(levels[1].Solution);
        Assert.Equal(new Pos(1, 3), levels[1].Start);
    }

    [Fact]
    public void Skbn_handles_windows_line_endings() {
        var levels = LevelParser.ParseSkbn("1\r\nA\r\n\r\n#####\r\n#@$.#\r\n#####\r\n~~~~~~~~\r\n");
        Assert.Single(levels);
        Assert.Equal(5, levels[0].Cols);
    }

    [Fact]
    public void Xsb_splits_levels_on_blank_lines_and_skips_comments() {
        // Tutorial step 2 has a box and no goal (it ends on the first push), so strict rules reject it.
        var errors = new List<string>();
        var levels = TestLevels.Pack("tutorial.xsb", errors);
        Assert.Equal(2, levels.Count);
        Assert.StartsWith("Tutorial step 1", levels[0].Title);
        Assert.Equal(new Pos(1, 1), levels[0].Start);
        Assert.Empty(levels[0].StartBoxes);
        Assert.StartsWith("Tutorial step 3", levels[1].Title);
        Assert.Equal(3, levels[1].Number);
        Assert.Equal(new Pos(2, 1), levels[1].Start);
        Assert.Equal("Level 2: Level has 1 boxes but 0 goals.", Assert.Single(errors));
    }

    [Fact]
    public void Xsb_reads_the_solution_comment() {
        var level = TestLevels.Microban5;
        Assert.Equal(TestLevels.Microban5Solution, level.Solution);
        Assert.Equal(7, level.Rows);
        Assert.Equal(8, level.Cols);
        Assert.Equal(4, level.BoxCount);
        Assert.Equal(new Pos(3, 4), level.Start);
    }

    [Fact]
    public void Xsb_reads_a_bare_solution_line_and_title_line() {
        var levels = LevelParser.ParseXsb("Title: One\n#####\n#@$.#\n#####\nrR\n\n#####\n#.$@#\n#####\n");
        Assert.Equal(2, levels.Count);
        Assert.Equal("One", levels[0].Title);
        Assert.Equal("rR", levels[0].Solution);
        Assert.Equal("Level 2", levels[1].Title);
    }

    [Fact]
    public void Map_accepts_alternative_floor_and_piece_letters() {
        var level = TestLevels.Map("######|#-pb.#|######");
        Assert.Equal(new Pos(1, 2), level.Start);
        Assert.Equal([new Pos(1, 3)], level.StartBoxes);
    }

    [Theory]
    [InlineData("#####|#  .#|#####")]           // no player
    [InlineData("#####|#@$ #|#####")]           // box without goal
    [InlineData("#####|#@ .#|#####")]           // goal without box
    [InlineData("#####|#@@.#|#$  #|#####")]     // two players
    [InlineData("#####|#@$.x|#####")]           // unknown character
    [InlineData("#####|#@$. |#####")]           // not enclosed
    public void Bad_maps_are_rejected(string rows) {
        Assert.Throws<FormatException>(() => TestLevels.Map(rows));
    }

    [Fact]
    public void Floor_is_only_the_area_inside_the_walls() {
        var level = TestLevels.Microban5;
        Assert.DoesNotContain(new Pos(0, 0), level.Floor);   // outside, left of the top wall
        Assert.True(level.IsWall(new Pos(0, 0)));
        Assert.Contains(new Pos(4, 1), level.Floor);
        Assert.Equal(27, level.Floor.Count);
    }

    [Fact]
    public void Microban_5_in_the_legacy_pack_matches_the_handoff() {
        var legacy = TestLevels.Pack("Microban.skbn").Single(l => l.Number == 5);
        var handoff = TestLevels.Microban5;
        Assert.Equal(handoff.Map, legacy.Map);
    }
}
