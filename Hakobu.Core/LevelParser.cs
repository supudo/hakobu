namespace Hakobu.Core;

using System.Text.RegularExpressions;

// Reads level collections in standard .xsb notation and in the legacy Sokobania .skbn format.
public static partial class LevelParser {
    private const string SkbnSeparator = "~~~~~~~~";

    private static readonly char[] MapChars = ['#', '@', '+', '$', '*', '.', ' ', '-', '_', 'p', 'P', 'b', 'B'];

    // Standard notation: one or more levels separated by blank lines. Lines starting with ; are comments.
    // A comment holding "Solution ...: LURD" (or a bare line of LURD letters) gives the level's solution.
    // A comment or Title: line before the map gives the title.
    public static IReadOnlyList<Level> ParseXsb(string text, ICollection<string>? errors = null) {
        var levels = new List<Level>();
        var lines = SplitLines(text);
        var map = new List<string>();
        string? title = null, solution = null;
        int count = 0;

        void Flush() {
            if (map.Count > 0) {
                count++;
                try {
                    levels.Add(new Level(map) { Number = count, Title = title ?? $"Level {count}", Solution = solution });
                } catch (FormatException e) {
                    var message = $"Level {count}: {e.Message}";
                    if (errors == null) {
                        throw new FormatException(message, e);
                    }

                    errors.Add(message);
                }
            }
            map.Clear();
            title = null;
            solution = null;
        }

        foreach (var raw in lines) {
            var line = raw.TrimEnd();
            var trimmed = line.TrimStart();
            if (trimmed.Length == 0) {
                if (map.Count > 0) {
                    Flush();
                }

                continue;
            }
            if (trimmed.StartsWith(';')) {
                var comment = trimmed[1..].Trim();
                var sol = ExtractSolution(comment);
                if (sol != null) {
                    solution = sol;
                } else if (map.Count == 0 && title == null && comment.Length > 0) {
                    title = comment;
                }

                continue;
            }
            if (trimmed.StartsWith("Title:", StringComparison.OrdinalIgnoreCase)) {
                title = trimmed[6..].Trim();
                continue;
            }
            if (IsLurdLine(trimmed)) {
                solution = trimmed;
                continue;
            }
            if (IsMapLine(line)) {
                map.Add(line);
                continue;
            }
            // Any other text line ends the current map and is ignored (e.g. "Author: ...").
            if (map.Count > 0) {
                Flush();
            }
        }
        Flush();
        return levels;
    }

    // Legacy Sokobania format: levels separated by a ~~~~~~~~ line. In each level, line 0 is the
    // number, line 1 the title, line 2 the solution (may be empty), then the map.
    // Without errors, a bad level throws FormatException. With it, a bad level
    // is skipped and its message ("Level 32: ...") is added to the list.
    public static IReadOnlyList<Level> ParseSkbn(string text, ICollection<string>? errors = null) {
        var levels = new List<Level>();
        var block = new List<string>();

        void Flush() {
            if (block.Count == 0 || block.All(l => l.Trim().Length == 0)) { block.Clear(); return; }
            string? header = block.Count < 4 ? $"Level block after level {levels.Count} is too short."
                : !int.TryParse(block[0].Trim(), out _) ? $"Level number '{block[0]}' after level {levels.Count} is not a number."
                : null;
            if (header != null) {
                if (errors == null) {
                    throw new FormatException(header);
                }
                errors.Add(header);
                block.Clear();
                return;
            }
            int number = int.Parse(block[0].Trim());

            var solution = block[2].Trim();
            try {
                levels.Add(new Level(block.Skip(3).ToList()) {
                    Number = number,
                    Title = block[1].Trim(),
                    Solution = solution.Length > 0 ? solution : null,
                });
            } catch (FormatException e) {
                var message = $"Level {number}: {e.Message}";
                if (errors == null) {
                    throw new FormatException(message, e);
                }

                errors.Add(message);
            }
            block.Clear();
        }

        foreach (var line in SplitLines(text)) {
            if (line.Trim() == SkbnSeparator) {
                Flush();
            } else {
                block.Add(line);
            }
        }
        Flush();
        return levels;
    }

    // Picks the parser by extension: .skbn or standard notation for anything else.
    public static IReadOnlyList<Level> Parse(string text, string fileName, ICollection<string>? errors = null) =>
        fileName.EndsWith(".skbn", StringComparison.OrdinalIgnoreCase) ? ParseSkbn(text, errors) : ParseXsb(text, errors);

    private static IEnumerable<string> SplitLines(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

    private static bool IsMapLine(string line) =>
        line.Contains('#') && line.All(ch => Array.IndexOf(MapChars, ch) >= 0 || ch == '\t');

    private static bool IsLurdLine(string line) => LurdOnly().IsMatch(line);

    private static string? ExtractSolution(string comment) {
        if (!comment.Contains("solution", StringComparison.OrdinalIgnoreCase)) {
            return null;
        }

        string? best = null;
        foreach (Match m in LurdToken().Matches(comment)) {
            if (best == null || m.Value.Length > best.Length) {
                best = m.Value;
            }
        }
        // Accept a word like "LuRl..." but not the English words that happen to use these letters.
        return best != null && best.Length >= 4 && best.Any(char.IsUpper) ? best : null;
    }

    [GeneratedRegex("^[lurdLURD]+$")]
    private static partial Regex LurdOnly();

    [GeneratedRegex(@"(?<![A-Za-z])[lurdLURD]+(?![A-Za-z])")]
    private static partial Regex LurdToken();
}
