namespace Hakobu.Core.Tests;

using Hakobu.Core;

public class ReviewRuleTests {
    private static readonly DateTime Now = new(2026, 12, 21, 18, 0, 0);

    private static ReviewMoment Happy() => new(
        SolvedLevels: 10, SolveDays: 2, TwoStars: true, LastOfPack: false,
        UsedHint: false, Restarted: false, StuckWarning: false, LastAsked: null, Now: Now);

    [Fact]
    public void Asks_at_a_happy_moment() => Assert.True(ReviewRule.ShouldAsk(Happy()));

    [Fact]
    public void Asks_after_the_last_level_of_a_pack_without_two_stars() =>
        Assert.True(ReviewRule.ShouldAsk(Happy() with { TwoStars = false, LastOfPack = true }));

    [Fact]
    public void Not_for_an_ordinary_solve() =>
        Assert.False(ReviewRule.ShouldAsk(Happy() with { TwoStars = false, LastOfPack = false }));

    [Theory]
    [InlineData(0)]
    [InlineData(9)]
    public void Not_before_ten_solved_levels(int solved) =>
        Assert.False(ReviewRule.ShouldAsk(Happy() with { SolvedLevels = solved }));

    [Fact]
    public void Not_on_the_first_day() =>
        Assert.False(ReviewRule.ShouldAsk(Happy() with { SolvedLevels = 30, SolveDays = 1 }));

    [Theory]
    [InlineData(1, false)]
    [InlineData(59, false)]
    [InlineData(60, true)]
    [InlineData(200, true)]
    public void At_most_once_in_sixty_days(int daysAgo, bool expected) =>
        Assert.Equal(expected, ReviewRule.ShouldAsk(Happy() with { LastAsked = Now.AddDays(-daysAgo) }));

    [Fact]
    public void Never_in_an_attempt_with_a_hint() =>
        Assert.False(ReviewRule.ShouldAsk(Happy() with { UsedHint = true }));

    [Fact]
    public void Never_right_after_a_restart() =>
        Assert.False(ReviewRule.ShouldAsk(Happy() with { Restarted = true }));

    [Fact]
    public void Never_after_a_stuck_box_warning() =>
        Assert.False(ReviewRule.ShouldAsk(Happy() with { StuckWarning = true, LastOfPack = true }));
}
