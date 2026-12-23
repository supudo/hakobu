namespace Hakobu.Core;

// Where a link into the app goes (the app's Navigation/DeepLinks opens it).
public enum LinkTarget {
    Home,
    Continue,
    Packs,
    Store,
    Achievements,
    Pack,    // a pack's level select (Pack)
    Level,   // a level in Play (Pack, Number)
    Daily,   // today's daily puzzle in Play (Hakobu.Core/DailyPick)
    Surprise,   // a random open, unsolved level in Play (Hakobu.Core/SurprisePick)
    Stats,      // the Statistics screen
}

// A link into the app, parsed from a URL or an action. An action is the part after "hakobu://":
//   home, continue, packs, store, achievements, stats, daily, surprise, pack/<id>, level/<pack>/<number> (numbered from 1, as shown)
// App shortcut ids are actions too. The same actions come from the website's links (not claimed by the app yet):
//   https://hakobu.supudo.net/app/?open=<action>, or ?pack=<id> with an optional &level=<number>.
// The widget design's form hakobu://play?pack=<id>&level=<number> is the same as level/<pack>/<number>.
// A from=<source> parameter (the widget adds from=widget) is accepted and ignored: nothing is counted.
// A later action is parsed as unknown until it is built: add it to LinkTarget and ParseAction.
// Whether a pack exists, is owned or the level is unlocked is for the app to decide; this only checks the form.
public sealed record AppLink(LinkTarget Target, string? Pack = null, int Number = 0) {
    public const string Scheme = "hakobu";
    public const string WebHost = "hakobu.supudo.net";
    public const string WebPath = "/app";

    // Level numbers in links are at most this (packs have 40 to 100 levels).
    public const int MaxNumber = 9999;

    public static readonly AppLink Home = new(LinkTarget.Home);

    public static AppLink ForPack(string pack) => new(LinkTarget.Pack, pack);

    public static AppLink ForLevel(string pack, int number) => new(LinkTarget.Level, pack, number);

    // "level/niwa/3"
    public string Action => Target switch {
        LinkTarget.Pack => $"pack/{Pack}",
        LinkTarget.Level => $"level/{Pack}/{Number}",
        _ => Target.ToString().ToLowerInvariant(),
    };

    // "hakobu://level/niwa/3"
    public string Url => $"{Scheme}://{Action}";

    // An action ("continue", "pack/niwa", "level/niwa/3"); null when it is not one.
    public static AppLink? ParseAction(string? action) {
        if (string.IsNullOrWhiteSpace(action)) {
            return null;
        }
        var parts = action.Trim().Trim('/').Split('/');
        string head = parts[0].ToLowerInvariant();
        switch (head) {
            case "home" when parts.Length == 1:
                return Home;
            case "continue" when parts.Length == 1:
                return new AppLink(LinkTarget.Continue);
            case "packs" when parts.Length == 1:
                return new AppLink(LinkTarget.Packs);
            case "store" when parts.Length == 1:
                return new AppLink(LinkTarget.Store);
            case "achievements" when parts.Length == 1:
                return new AppLink(LinkTarget.Achievements);
            case "stats" when parts.Length == 1:
                return new AppLink(LinkTarget.Stats);
            case "daily" when parts.Length == 1:
                return new AppLink(LinkTarget.Daily);
            case "surprise" when parts.Length == 1:
                return new AppLink(LinkTarget.Surprise);
            case "pack" when parts.Length == 2 && IsPackId(parts[1]):
                return ForPack(parts[1].ToLowerInvariant());
            case "level" when parts.Length == 3 && IsPackId(parts[1]) && TryNumber(parts[2], out int number):
                return ForLevel(parts[1].ToLowerInvariant(), number);
            default:
                return null;
        }
    }

    // hakobu://<action>, hakobu://app/?open=<action> (the web form), or https://hakobu.supudo.net/app/?…; null otherwise.
    public static AppLink? ParseUrl(string? url) {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)) {
            return null;
        }
        if (string.Equals(uri.Scheme, Scheme, StringComparison.OrdinalIgnoreCase)) {
            if (string.Equals(uri.Host, "app", StringComparison.OrdinalIgnoreCase) && uri.Query.Length > 1) {
                return ParseQuery(uri.Query);
            }
            // hakobu://play?pack=<id>&level=<number> (the widget design's form): only with a pack.
            if (string.Equals(uri.Host, "play", StringComparison.OrdinalIgnoreCase) && uri.AbsolutePath is "" or "/") {
                return ParseQuery(uri.Query) is { Target: LinkTarget.Pack or LinkTarget.Level } play ? play : null;
            }
            return ParseAction(uri.Host + uri.AbsolutePath);
        }
        if (IsWebLink(uri)) {
            return ParseQuery(uri.Query);
        }
        return null;
    }

    // https://hakobu.supudo.net/app or /app/…: the only web links the app will claim.
    public static bool IsWebLink(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttps
        && string.Equals(uri.Host, WebHost, StringComparison.OrdinalIgnoreCase)
        && (uri.AbsolutePath == WebPath || uri.AbsolutePath.StartsWith(WebPath + "/", StringComparison.Ordinal));

    // ?pack=<id>[&level=<number>] wins over ?open=<action>. No query at all opens Home.
    private static AppLink? ParseQuery(string query) {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)) {
            int eq = part.IndexOf('=');
            string key = Uri.UnescapeDataString(eq < 0 ? part : part[..eq]);
            string value = eq < 0 ? "" : Uri.UnescapeDataString(part[(eq + 1)..].Replace('+', ' '));
            values.TryAdd(key, value);
        }
        // Where the link came from (from=widget): not used.
        values.Remove("from");
        if (values.TryGetValue("pack", out var pack)) {
            if (!IsPackId(pack)) {
                return null;
            }
            if (values.TryGetValue("level", out var level)) {
                return TryNumber(level, out int number) ? ForLevel(pack.ToLowerInvariant(), number) : null;
            }
            return ForPack(pack.ToLowerInvariant());
        }
        if (values.TryGetValue("open", out var action)) {
            return ParseAction(action);
        }
        return values.Count == 0 ? Home : null;
    }

    private static bool IsPackId(string id) =>
        id.Length is > 0 and <= 32 && id.All(c => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '_' or '-');

    private static bool TryNumber(string text, out int number) =>
        int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out number)
        && number is >= 1 and <= MaxNumber;
}
