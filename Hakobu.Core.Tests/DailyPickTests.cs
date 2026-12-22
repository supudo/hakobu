namespace Hakobu.Core.Tests;

using Hakobu.Core;

public class DailyPickTests {
    private static readonly DateOnly Day = new(2026, 12, 22);

    // A player with these packs (40 levels each) and these levels solved; open levels follow GameRules, as the app's
    // Progress.IsUnlocked does.
    private sealed class Player {
        public List<string> Packs { get; } = ["hajime"];
        public HashSet<LevelRef> Solved { get; } = [];
        public int Seed { get; init; } = 12345;
        public bool OwnsEveryPack { get; set; }
        public DailyRecord? Stored { get; set; }

        public List<LevelRef> Open() {
            var open = new List<LevelRef>();
            foreach (var pack in Packs) {
                for (int i = 0; i < 40; i++) {
                    bool unlocked = i < GameRules.OpenAtStart
                        || Enumerable.Range(i - GameRules.UnlockAhead, GameRules.UnlockAhead).Any(j => Solved.Contains(new LevelRef(pack, j)));
                    if (unlocked) {
                        open.Add(new LevelRef(pack, i));
                    }
                }
            }
            return open;
        }

        public DailyResult Pick(DateOnly date) => DailyPick.Make(new DailyInput(date, Open(), Solved, Seed, OwnsEveryPack, Stored));

        // Picks and stores the record, as the app does.
        public DailyResult PickAndStore(DateOnly date) {
            var result = Pick(date);
            Stored = result.ToRecord();
            return result;
        }

        public void SolveAll() {
            foreach (var pack in Packs) {
                for (int i = 0; i < 40; i++) {
                    Solved.Add(new LevelRef(pack, i));
                }
            }
        }
    }

    [Fact]
    public void The_same_date_gives_the_same_level() {
        var a = new Player().Pick(Day);
        var b = new Player().Pick(Day);
        Assert.NotNull(a.Pick);
        Assert.Equal(a.Pick, b.Pick);
        Assert.Equal(a.Ahead, b.Ahead);
    }

    [Fact]
    public void A_new_player_gets_an_early_level() {
        for (int seed = 0; seed < 200; seed++) {
            var result = new Player { Seed = seed }.Pick(Day);
            Assert.Equal("hajime", result.Pick!.Value.Pack);
            Assert.InRange(result.Pick.Value.Index, 0, GameRules.OpenAtStart - 1);
        }
    }

    [Fact]
    public void Different_installs_get_different_sequences() {
        var picks = Enumerable.Range(0, 20).Select(seed => new Player { Seed = seed }.Pick(Day).Pick).Distinct().Count();
        Assert.True(picks > 1);
    }

    [Fact]
    public void The_pick_prefers_each_packs_earliest_unsolved_levels() {
        var player = new Player();
        player.Packs.Add("niwa");
        for (int i = 0; i < 10; i++) {
            player.Solved.Add(new LevelRef("hajime", i));
        }
        for (int d = 0; d < 300; d++) {
            var pick = player.Pick(Day.AddDays(d)).Pick!.Value;
            int first = pick.Pack == "hajime" ? 10 : 0;
            Assert.InRange(pick.Index, first, first + DailyPick.Window - 1);
        }
    }

    [Fact]
    public void Picks_spread_across_packs() {
        var player = new Player();
        player.Packs.AddRange(["niwa", "hoshi"]);
        var counts = Enumerable.Range(0, 300)
            .Select(d => player.Pick(Day.AddDays(d)).Pick!.Value.Pack)
            .GroupBy(p => p)
            .ToDictionary(g => g.Key, g => g.Count());
        Assert.Equal(3, counts.Count);
        Assert.All(counts.Values, c => Assert.InRange(c, 60, 140));
    }

    [Fact]
    public void Solving_another_level_that_day_keeps_the_pick() {
        var player = new Player();
        var morning = player.PickAndStore(Day).Pick!.Value;
        foreach (var level in player.Open().Where(l => l != morning).ToList()) {
            player.Solved.Add(level);
        }
        var evening = player.PickAndStore(Day);
        Assert.Equal(morning, evening.Pick);
        Assert.False(evening.PickSolved);
    }

    [Fact]
    public void Solving_the_pick_keeps_it_today_as_solved_and_moves_tomorrows() {
        bool moved = false;
        for (int seed = 0; seed < 50; seed++) {
            var player = new Player { Seed = seed };
            var before = player.PickAndStore(Day);
            var pick = before.Pick!.Value;
            player.Solved.Add(pick);
            var after = player.PickAndStore(Day);

            Assert.Equal(pick, after.Pick);
            Assert.True(after.PickSolved);
            // Tomorrow is worked out from the new progress: never the solved level, always an open unsolved one.
            var tomorrow = after.Ahead[0].Level!.Value;
            Assert.NotEqual(pick, tomorrow);
            Assert.DoesNotContain(tomorrow, player.Solved);
            Assert.Contains(tomorrow, player.Open());
            moved |= tomorrow != before.Ahead[0].Level;
        }
        Assert.True(moved);
    }

    [Fact]
    public void Tomorrow_the_app_keeps_the_level_the_widget_showed() {
        var player = new Player();
        var promised = player.PickAndStore(Day).Ahead[0].Level;
        var tomorrow = player.PickAndStore(Day.AddDays(1));
        Assert.Equal(promised, tomorrow.Pick);
    }

    [Fact]
    public void A_promised_level_solved_before_its_day_is_not_kept() {
        var player = new Player();
        var promised = player.PickAndStore(Day).Ahead[0].Level!.Value;
        player.Solved.Add(promised);
        var tomorrow = player.PickAndStore(Day.AddDays(1));
        Assert.NotEqual(promised, tomorrow.Pick);
        Assert.False(tomorrow.PickSolved);
    }

    [Fact]
    public void The_days_ahead_skip_today_and_each_other() {
        // Three fresh packs: nine open levels for seven days
        var player = new Player();
        player.Packs.AddRange(["niwa", "hoshi"]);
        var result = player.Pick(Day);
        Assert.Equal(DailyPick.AheadDays, result.Ahead.Count);
        var all = result.Ahead.Select(d => d.Level!.Value).Prepend(result.Pick!.Value).ToList();
        Assert.Equal(all.Count, all.Distinct().Count());
        Assert.Equal(Enumerable.Range(1, DailyPick.AheadDays).Select(Day.AddDays), result.Ahead.Select(d => d.Date));
    }

    [Fact]
    public void With_few_levels_left_the_days_ahead_repeat_but_never_two_days_in_a_row() {
        var player = new Player();
        player.SolveAll();
        player.Solved.Remove(new LevelRef("hajime", 38));
        player.Solved.Remove(new LevelRef("hajime", 39));
        var result = player.Pick(Day);
        var days = result.Ahead.Select(d => d.Level).Prepend(result.Pick).ToList();
        Assert.All(days, d => Assert.NotNull(d));
        for (int i = 1; i < days.Count; i++) {
            Assert.NotEqual(days[i - 1], days[i]);
        }
    }

    [Fact]
    public void Locked_and_unowned_levels_are_never_picked() {
        var player = new Player();
        for (int d = 0; d < 365; d++) {
            var result = player.Pick(Day.AddDays(d));
            var open = player.Open();
            foreach (var level in result.Ahead.Select(a => a.Level).Prepend(result.Pick)) {
                Assert.Contains(level!.Value, open);
                Assert.Equal("hajime", level.Value.Pack);
            }
        }
    }

    [Fact]
    public void A_stored_pick_from_a_pack_no_longer_owned_is_dropped() {
        var player = new Player();
        player.Packs.Add("niwa");
        DailyResult result;
        int d = 0;
        do {
            result = player.PickAndStore(Day.AddDays(++d));
        } while (result.Pick!.Value.Pack != "niwa");
        player.Packs.Remove("niwa");
        var later = player.Pick(Day.AddDays(d));
        Assert.Equal("hajime", later.Pick!.Value.Pack);
    }

    [Fact]
    public void Nothing_left_with_packs_to_buy() {
        var player = new Player { OwnsEveryPack = false };
        player.SolveAll();
        var result = player.Pick(Day);
        Assert.Null(result.Pick);
        Assert.True(result.NothingLeft);
        Assert.False(result.OwnsEveryPack);
        Assert.All(result.Ahead, d => Assert.Null(d.Level));
    }

    [Fact]
    public void Nothing_left_with_every_pack_owned() {
        var player = new Player { OwnsEveryPack = true };
        player.Packs.Add("niwa");
        player.SolveAll();
        var result = player.Pick(Day);
        Assert.True(result.NothingLeft);
        Assert.True(result.OwnsEveryPack);
    }

    [Fact]
    public void Solving_the_last_level_as_the_pick_keeps_it_solved_today_and_leaves_nothing_ahead() {
        var player = new Player();
        player.SolveAll();
        player.Solved.Remove(new LevelRef("hajime", 39));
        var pick = player.PickAndStore(Day).Pick!.Value;
        Assert.Equal(new LevelRef("hajime", 39), pick);
        player.Solved.Add(pick);
        var after = player.PickAndStore(Day);
        Assert.Equal(pick, after.Pick);
        Assert.True(after.PickSolved);
        Assert.All(after.Ahead, d => Assert.Null(d.Level));
    }

    [Fact]
    public void A_clock_set_back_or_a_time_zone_change_does_not_break_the_pick() {
        var player = new Player();
        player.PickAndStore(Day.AddDays(3));
        // The clock goes back three days: a new pick for that date, no crash.
        var back = player.PickAndStore(Day);
        Assert.NotNull(back.Pick);
        Assert.Equal(Day, back.Today);
        // A time zone change moves the date by one either way.
        Assert.NotNull(player.PickAndStore(Day.AddDays(-1)).Pick);
        Assert.NotNull(player.PickAndStore(Day.AddDays(1)).Pick);
        Assert.NotNull(player.Pick(DateOnly.MinValue).Pick);
        Assert.NotNull(player.Pick(DateOnly.MaxValue.AddDays(-DailyPick.AheadDays)).Pick);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("garbage")]
    [InlineData("2026-13-45=hajime/1")]
    [InlineData("2026-12-22=hajime")]
    [InlineData("2026-12-22=hajime/x")]
    public void A_record_that_cannot_be_read_is_ignored(string? text) {
        var stored = DailyRecord.Parse(text);
        Assert.Null(stored);
        var player = new Player { Stored = stored };
        Assert.NotNull(player.Pick(Day).Pick);
    }

    [Fact]
    public void The_record_reads_back_what_it_wrote() {
        var player = new Player();
        player.SolveAll();
        player.Solved.Remove(new LevelRef("hajime", 39));
        player.Solved.Add(player.Pick(Day).Pick!.Value);
        var record = player.Pick(Day).ToRecord();
        var text = record.Serialize();
        Assert.Contains("=-", text);
        Assert.Equal(record.Days, DailyRecord.Parse(text)!.Days);
    }
}
