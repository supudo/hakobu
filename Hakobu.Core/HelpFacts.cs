namespace Hakobu.Core;

using System.Text.RegularExpressions;

// The numbers and names that How to play's text quotes (the app's Help pages). The text has named placeholders such as
// {unlock}; numbers are never typed into it (HelpTests checks the resx files for digits and unknown names). Rule facts
// come from GameRules; the app adds the facts it knows only at run time (RuntimeNames).
public static partial class HelpFacts {
    // Facts the app fills in when it shows a page: the free pack's name and size, the controls that are on, the game
    // service's name.
    public static readonly IReadOnlyList<string> RuntimeNames = ["freepack", "freelevels", "controls", "service"];

    public static IReadOnlyDictionary<string, string> Rules { get; } = new Dictionary<string, string> {
        ["open"] = GameRules.OpenAtStart.ToString(System.Globalization.CultureInfo.InvariantCulture),
        ["unlock"] = GameRules.UnlockAhead.ToString(System.Globalization.CultureInfo.InvariantCulture),
        ["solved"] = GameRules.StarsForSolve.ToString(System.Globalization.CultureInfo.InvariantCulture),
        ["stars"] = GameRules.StarsForFewestPushes.ToString(System.Globalization.CultureInfo.InvariantCulture),
    };

    public static IEnumerable<string> AllNames => Rules.Keys.Concat(RuntimeNames);

    // The {name} placeholders in a text.
    public static IEnumerable<string> Placeholders(string text) => Placeholder().Matches(text).Select(m => m.Groups[1].Value);

    // The text with every known placeholder filled in; unknown ones stay as they are.
    public static string Fill(string text, IReadOnlyDictionary<string, string>? runtime = null) =>
        Placeholder().Replace(text, m => {
            string name = m.Groups[1].Value;
            return Rules.TryGetValue(name, out var rule) ? rule
                : runtime != null && runtime.TryGetValue(name, out var value) ? value
                : m.Value;
        });

    [GeneratedRegex(@"\{([a-z]+)\}")]
    private static partial Regex Placeholder();
}
