namespace Hakobu.Core.Tests;

using System.Text.RegularExpressions;
using System.Xml.Linq;
using Hakobu.Core;

// How to play quotes the game's rules (HelpFacts) and shows example boards (HelpBoards). These tests keep the text and
// the boards true to the game.
public class HelpTests {
    // The rules the help text explains. When one of these changes, read the Help_* strings in both resx files again:
    // the numbers fill in by themselves, but the sentences around them may no longer be true.
    [Fact]
    public void The_rules_the_help_text_explains_have_not_changed() {
        Assert.Equal(3, GameRules.OpenAtStart);
        Assert.Equal(3, GameRules.UnlockAhead);
        Assert.Equal(1, GameRules.StarsForSolve);
        Assert.Equal(2, GameRules.StarsForFewestPushes);
        Assert.Equal(["open", "unlock", "solved", "stars"], HelpFacts.Rules.Keys);
    }

    // One file per app language (English only for now; add a translation's resx here when it comes).
    public static TheoryData<string> Languages => new() { "AppLanguages.resx" };

    [Theory]
    [MemberData(nameof(Languages))]
    public void Help_text_has_no_typed_numbers_and_only_known_facts(string file) {
        var texts = HelpTexts(file);
        Assert.NotEmpty(texts);
        foreach (var (key, text) in texts) {
            // Numbers come from the facts, never typed into the text.
            Assert.False(Regex.IsMatch(text, @"\d"), $"{file} {key} has a typed number: {text}");
            foreach (var name in HelpFacts.Placeholders(text)) {
                Assert.Contains(name, HelpFacts.AllNames);
            }
            // "Sokoban" is a trademark; the help never names it. Calm tone: no exclamation marks.
            Assert.DoesNotContain("sokoban", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("!", text);
        }
    }

    [Fact]
    public void Fill_puts_in_the_rules_and_the_runtime_facts() {
        var text = HelpFacts.Fill("{open} {unlock} {solved} {stars} {freepack} {other}", new Dictionary<string, string> { ["freepack"] = "Hajime" });
        Assert.Equal("3 3 1 2 Hajime {other}", text);
    }

    public static TheoryData<string> Boards => new(HelpBoards.All.Select(b => b.Id));

    [Theory]
    [MemberData(nameof(Boards))]
    public void Each_example_board_does_what_its_page_says(string id) {
        var board = HelpBoards.All.Single(b => b.Id == id);
        var level = board.Level;
        Assert.True(level.Cols <= 6 && level.Rows <= 6, "example boards stay tiny");
        // Every example starts from a level that can be solved.
        Assert.NotNull(Solver.SolvePushes(new GameState(level)));
        var game = new GameState(level);
        foreach (char c in board.Script) {
            var result = level.IsReverse ? game.MoveAs(Lurd(c), char.IsUpper(c)) : game.Move(Lurd(c));
            Assert.NotEqual(MoveKind.Blocked, result.Kind);
            // Lower case is a step, upper case a push (a pull on a reverse mode board).
            Assert.Equal(char.IsUpper(c), result.Kind == (level.IsReverse ? MoveKind.Pull : MoveKind.Push));
        }
        switch (board.End) {
            case HelpBoardEnd.Solved:
                Assert.True(game.IsSolved);
                break;
            case HelpBoardEnd.Stuck:
                Assert.False(game.IsSolved);
                Assert.NotEmpty(game.CornerDeadlocks());
                break;
        }
    }

    [Fact]
    public void The_stars_example_uses_the_fewest_pushes() {
        var level = HelpBoards.Stars.Level;
        int pushes = HelpBoards.Stars.Script.Count(char.IsUpper);
        Assert.Equal(Solver.SolvePushes(new GameState(level))!.Count, pushes);
    }

    private static Dir Lurd(char c) => char.ToLowerInvariant(c) switch {
        'l' => Dir.Left,
        'u' => Dir.Up,
        'r' => Dir.Right,
        _ => Dir.Down,
    };

    private static List<(string Key, string Text)> HelpTexts(string file) {
        var doc = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Languages", file));
        return doc.Root!.Elements("data")
            .Select(d => (Key: (string)d.Attribute("name")!, Text: (string?)d.Element("value") ?? ""))
            .Where(d => d.Key.StartsWith("Help_", StringComparison.Ordinal))
            .ToList();
    }
}
