namespace Hakobu.Core.Tests;

using Hakobu.Core;

public class SurprisePickTests {
    // Open levels of 40-level packs, following GameRules as the app's Progress.IsUnlocked does.
    private static List<LevelRef> Open(HashSet<LevelRef> solved, params string[] packs) {
        var open = new List<LevelRef>();
        foreach (var pack in packs) {
            for (int i = 0; i < 40; i++) {
                bool unlocked = i < GameRules.OpenAtStart
                    || Enumerable.Range(i - GameRules.UnlockAhead, GameRules.UnlockAhead).Any(j => solved.Contains(new LevelRef(pack, j)));
                if (unlocked) {
                    open.Add(new LevelRef(pack, i));
                }
            }
        }
        return open;
    }

    private static HashSet<LevelRef> SolvedUpTo(string pack, int count) =>
        Enumerable.Range(0, count).Select(i => new LevelRef(pack, i)).ToHashSet();

    // Many picks with different seeds.
    private static List<LevelRef?> Picks(SurpriseInput input, int count = 500) =>
        Enumerable.Range(0, count).Select(seed => SurprisePick.Make(input, new Random(seed))).ToList();

    [Fact]
    public void A_new_player_gets_one_of_the_first_levels() {
        var picks = Picks(new SurpriseInput(Open([], "hajime"), new HashSet<LevelRef>()));
        Assert.All(picks, p => Assert.InRange(p!.Value.Index, 0, SurprisePick.Window - 1));
        Assert.Equal(SurprisePick.Window, picks.Distinct().Count());
    }

    [Fact]
    public void Picks_only_open_unsolved_levels_and_follows_progress() {
        var solved = SolvedUpTo("hajime", 10);
        solved.Add(new LevelRef("hajime", 12));
        var input = new SurpriseInput(Open(solved, "hajime"), solved);
        var picks = Picks(input);
        Assert.All(picks, p => {
            Assert.DoesNotContain(p!.Value, solved);
            Assert.Contains(p.Value, input.Open);
        });
        // The first three unsolved: 10, 11, 13.
        Assert.Equal([10, 11, 13], picks.Select(p => p!.Value.Index).Distinct().Order());
    }

    [Fact]
    public void Spreads_across_packs() {
        var picks = Picks(new SurpriseInput(Open([], "hajime", "ocha", "niwa"), new HashSet<LevelRef>()));
        Assert.Equal(["hajime", "niwa", "ocha"], picks.Select(p => p!.Value.Pack).Distinct().Order());
    }

    [Fact]
    public void Never_the_daily_puzzle_or_the_level_played_last_while_others_are_left() {
        var daily = new LevelRef("hajime", 1);
        var last = new LevelRef("hajime", 0);
        var picks = Picks(new SurpriseInput(Open([], "hajime"), new HashSet<LevelRef>(), daily, last));
        Assert.DoesNotContain(daily, picks);
        Assert.DoesNotContain(last, picks);
        // A new player has levels 0 to 2 open: only 2 is left.
        Assert.All(picks, p => Assert.Equal(2, p!.Value.Index));
    }

    [Fact]
    public void The_window_refills_when_levels_are_left_out() {
        var solved = SolvedUpTo("hajime", 3);   // opens 3 to 5
        var daily = new LevelRef("hajime", 3);
        var last = new LevelRef("hajime", 4);
        var picks = Picks(new SurpriseInput(Open(solved, "hajime"), solved, daily, last));
        Assert.All(picks, p => Assert.Equal(5, p!.Value.Index));
    }

    [Fact]
    public void The_daily_puzzle_when_it_is_the_only_one_left() {
        var solved = SolvedUpTo("hajime", 39);
        var daily = new LevelRef("hajime", 39);
        var pick = SurprisePick.Make(new SurpriseInput(Open(solved, "hajime"), solved, daily, new LevelRef("hajime", 38)));
        Assert.Equal(daily, pick);
    }

    [Fact]
    public void The_daily_puzzle_comes_back_before_the_level_played_last() {
        var solved = SolvedUpTo("hajime", 38);
        var daily = new LevelRef("hajime", 38);
        var last = new LevelRef("hajime", 39);
        var picks = Picks(new SurpriseInput(Open(solved, "hajime"), solved, daily, last), 100);
        Assert.All(picks, p => Assert.Equal(daily, p));
    }

    [Fact]
    public void The_level_played_last_when_it_is_the_only_one_left() {
        var solved = SolvedUpTo("hajime", 39);
        var last = new LevelRef("hajime", 39);
        Assert.Equal(last, SurprisePick.Make(new SurpriseInput(Open(solved, "hajime"), solved, null, last)));
    }

    [Fact]
    public void Nothing_left_gives_none() {
        var solved = SolvedUpTo("hajime", 40);
        Assert.Null(SurprisePick.Make(new SurpriseInput(Open(solved, "hajime"), solved, null, new LevelRef("hajime", 39))));
        Assert.Null(SurprisePick.Make(new SurpriseInput([], new HashSet<LevelRef>())));
    }

    [Fact]
    public void Different_levels_most_times() {
        var picks = Picks(new SurpriseInput(Open([], "hajime", "ocha"), new HashSet<LevelRef>()), 100);
        Assert.True(picks.Distinct().Count() >= 5);
        int repeats = picks.Zip(picks.Skip(1)).Count(pair => pair.First == pair.Second);
        Assert.True(repeats < 40, $"{repeats} repeats in a row");
    }
}
