namespace Hakobu.Core.Tests;

using System.Globalization;
using Hakobu.Core;

public class PurchaseRulesTests {
    private const string Bundle = "pack_all";

    [Fact]
    public void A_pack_is_owned_with_its_own_product() =>
        Assert.True(PurchaseRules.Owns(new HashSet<string> { "pack_niwa" }, "pack_niwa", Bundle));

    [Fact]
    public void The_bundle_owns_every_pack_also_later_ones() =>
        Assert.True(PurchaseRules.Owns(new HashSet<string> { Bundle }, "pack_added_next_year", Bundle));

    [Fact]
    public void Another_pack_does_not_own_this_one() =>
        Assert.False(PurchaseRules.Owns(new HashSet<string> { "pack_niwa" }, "pack_oni", Bundle));

    [Fact]
    public void A_failed_query_changes_nothing() {
        var stored = new HashSet<string> { "pack_niwa", "pack_oni" };
        Assert.Equal(stored, PurchaseRules.Sync(stored, null, complete: true, keepStored: false));
    }

    [Fact]
    public void A_complete_answer_takes_away_a_refunded_pack() {
        var stored = new HashSet<string> { "pack_niwa", "pack_oni" };
        Assert.Equal(new HashSet<string> { "pack_niwa" }, PurchaseRules.Sync(stored, ["pack_niwa"], complete: true, keepStored: false));
    }

    [Fact]
    public void A_complete_empty_answer_takes_away_everything() =>
        Assert.Empty(PurchaseRules.Sync(new HashSet<string> { "pack_niwa" }, [], complete: true, keepStored: false));

    [Fact]
    public void A_complete_answer_adds_a_pack_bought_elsewhere() =>
        Assert.Equal(new HashSet<string> { "pack_niwa", Bundle },
            PurchaseRules.Sync(new HashSet<string> { "pack_niwa" }, ["pack_niwa", Bundle], complete: true, keepStored: false));

    [Fact]
    public void A_restore_only_adds() =>
        Assert.Equal(new HashSet<string> { "pack_niwa", "pack_oni" },
            PurchaseRules.Sync(new HashSet<string> { "pack_niwa" }, ["pack_oni"], complete: false, keepStored: false));

    [Fact]
    public void Debug_builds_keep_simulated_purchases() =>
        Assert.Equal(new HashSet<string> { "pack_niwa", Bundle },
            PurchaseRules.Sync(new HashSet<string> { Bundle }, ["pack_niwa"], complete: true, keepStored: true));

    [Fact]
    public void Savings_of_the_bundle_against_ten_packs() =>
        Assert.Equal(50, PurchaseRules.SavingsPercent(9.99m, Enumerable.Repeat(1.99m, 10)));

    [Fact]
    public void Savings_round_to_whole_percent() =>
        Assert.Equal(33, PurchaseRules.SavingsPercent(2m, [1m, 1m, 1m]));

    [Fact]
    public void No_savings_when_the_bundle_costs_as_much() {
        Assert.Null(PurchaseRules.SavingsPercent(3.98m, [1.99m, 1.99m]));
        Assert.Null(PurchaseRules.SavingsPercent(9.99m, []));
    }

    [Theory]
    [InlineData("€1.99", "1.99")]
    [InlineData("1,99 €", "1.99")]
    [InlineData("BGN 3.89", "3.89")]
    [InlineData("US$1.99", "1.99")]
    [InlineData("¥300", "300")]
    [InlineData("₹1,700", "1700")]
    [InlineData("1 234,50 zł", "1234.50")]
    [InlineData("1\u00A0234,5 kr", "1234.5")]
    [InlineData("CHF 1'990.00", "1990")]
    [InlineData("Rp 29.000", "29000")]
    public void Reads_the_amount_of_a_store_price(string text, string amount) {
        Assert.True(PriceText.TryParse(text, out decimal read));
        Assert.Equal(decimal.Parse(amount, CultureInfo.InvariantCulture), read);
    }

    [Fact]
    public void A_price_without_digits_has_no_amount() => Assert.False(PriceText.TryParse("Free", out _));

    [Theory]
    [InlineData("€9.99", "19.9", "€19.90")]
    [InlineData("9,99 €", "19.9", "19,90 €")]
    [InlineData("¥1,500", "3000", "¥3,000")]
    [InlineData("¥300", "3000", "¥3000")]
    [InlineData("1 234,50 zł", "2469", "2 469,00 zł")]
    [InlineData("CHF 1'990.00", "2000.5", "CHF 2'000.50")]
    public void Writes_an_amount_in_the_store_form(string template, string amount, string expected) =>
        Assert.Equal(expected, PriceText.WithAmount(template, decimal.Parse(amount, CultureInfo.InvariantCulture)));
}
