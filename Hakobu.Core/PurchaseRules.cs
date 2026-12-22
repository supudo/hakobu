namespace Hakobu.Core;

using System.Globalization;
using System.Text;

// The store rules that need no store (the app's Services/Purchases): what owning a product means, how a store's answer
// changes the owned list, and what the bundle saves.
public static class PurchaseRules {
    // A paid pack is owned with its own product or with the bundle (also packs added after the bundle was bought).
    public static bool Owns(IReadOnlySet<string> owned, string productId, string bundleId) =>
        owned.Contains(productId) || owned.Contains(bundleId);

    // The owned list after the store answered. listed: the products the store says are bought (pending ones left out),
    // or null when the store could not be asked: then nothing changes. complete: the store's list is the whole truth
    // (Google Play's purchase query), so a product missing from it (refunded, revoked) is taken away; otherwise
    // (StoreKit's restore, which only adds) the list is only added to. keepStored: Debug builds, so a simulated
    // purchase is never taken away.
    public static HashSet<string> Sync(IReadOnlySet<string> stored, IEnumerable<string>? listed, bool complete, bool keepStored) {
        if (listed == null) {
            return [.. stored];
        }
        var result = new HashSet<string>(listed);
        if (!complete || keepStored) {
            result.UnionWith(stored);
        }
        return result;
    }

    // How much the bundle saves against its parts bought one by one, in whole percent, or null when it saves nothing.
    public static int? SavingsPercent(decimal bundle, IEnumerable<decimal> parts) {
        decimal sum = parts.Sum();
        if (sum <= 0 || bundle <= 0 || sum <= bundle) {
            return null;
        }
        return (int)Math.Round((1 - bundle / sum) * 100, MidpointRounding.AwayFromZero);
    }
}

// Reads and writes amounts in a store's formatted price ("€1.99", "1,99 €", "BGN 3.89", "¥300", "1 234,50 zł").
// The store formats prices for the player's country; the app only needs the amount out of one, and a new amount in the
// same form (the bundle's "€19.90 separately").
public static class PriceText {
    // The amount in a formatted price. A "." or "," with one or two digits after it is the decimal mark; any other
    // separator groups thousands.
    public static bool TryParse(string text, out decimal amount) {
        amount = 0;
        if (Find(text) is not { } number) {
            return false;
        }
        var (dec, decimals, _) = Shape(number.Text);
        var digits = new StringBuilder();
        for (int i = 0; i < number.Text.Length; i++) {
            char c = number.Text[i];
            if (char.IsDigit(c)) {
                digits.Append(c);
            } else if (dec != null && i == number.Text.Length - decimals - 1) {
                digits.Append('.');
            }
        }
        return decimal.TryParse(digits.ToString(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount);
    }

    // The template price with its amount replaced, written the same way (currency sign, decimal mark, decimals,
    // thousands separator when the template had one). Null when the template has no amount.
    public static string? WithAmount(string template, decimal amount) {
        if (Find(template) is not { } number) {
            return null;
        }
        var (dec, decimals, group) = Shape(number.Text);
        string text = Math.Round(amount, decimals, MidpointRounding.AwayFromZero)
            .ToString((group != null ? "#,0" : "0") + (decimals > 0 ? "." + new string('0', decimals) : ""), CultureInfo.InvariantCulture);
        // Invariant culture writes "," and "."; swap them for the template's marks.
        var result = new StringBuilder();
        foreach (char c in text) {
            result.Append(c switch {
                ',' => group ?? ',',
                '.' => dec ?? '.',
                _ => c,
            });
        }
        return template[..number.Start] + result + template[(number.Start + number.Text.Length)..];
    }

    private sealed record Number(int Start, string Text);

    // The amount's characters: from the first digit to the last digit of that run (digits and separators).
    private static Number? Find(string text) {
        int start = -1;
        for (int i = 0; i < text.Length; i++) {
            if (char.IsDigit(text[i])) {
                start = i;
                break;
            }
        }
        if (start < 0) {
            return null;
        }
        int end = start;
        for (int i = start; i < text.Length; i++) {
            if (char.IsDigit(text[i])) {
                end = i;
            } else if (!IsSeparator(text[i])) {
                break;
            }
        }
        return new Number(start, text[start..(end + 1)]);
    }

    private static bool IsSeparator(char c) => c is '.' or ',' or ' ' or '\u00A0' or '\u202F' or '\'' or '\u2019';

    // The decimal mark and the number of decimals (none when the amount is whole), and the thousands separator.
    private static (char? Dec, int Decimals, char? Group) Shape(string number) {
        char? dec = null;
        int decimals = 0;
        int last = -1;
        for (int i = number.Length - 1; i >= 0; i--) {
            if (!char.IsDigit(number[i])) {
                last = i;
                break;
            }
        }
        if (last >= 0 && number[last] is '.' or ',' && number.Length - last - 1 is 1 or 2) {
            dec = number[last];
            decimals = number.Length - last - 1;
        }
        char? group = null;
        for (int i = 0; i < number.Length; i++) {
            if (!char.IsDigit(number[i]) && !(dec != null && i == last)) {
                group = number[i];
                break;
            }
        }
        return (dec, decimals, group);
    }
}
