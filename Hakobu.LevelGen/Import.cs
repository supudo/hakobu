namespace Hakobu.LevelGen;

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Hakobu.Core;

// Builds the shipped packs from the text a level generator prints (`--solution`): blocks of
// "; difficulty N  pushes P … score S", the map rows, then "; solution: LURD". Every level is checked
// again here: it must parse, its solution must solve it, and the app's Solver must find the same fewest
// pushes within its normal budget. "(best effort)" levels (outside their difficulty band) are skipped.
public static partial class Import {
    public sealed record Candidate(int Difficulty, double Score, Level Level, string Solution, string Source);

    // names: only these packs are written (all of Packs.Imported when empty). Levels already in another
    // pack file in outputFolder are never used again, so a shipped pack keeps its levels to itself.
    public static void Run(string inputFolder, string outputFolder, IReadOnlyCollection<string> names) {
        Directory.CreateDirectory(outputFolder);
        var packs = Packs.Imported.Where(p => names.Count == 0 || names.Contains(p.Name, StringComparer.OrdinalIgnoreCase)).ToList();
        var pools = new Dictionary<int, Queue<Candidate>>();
        var seen = new HashSet<string>();
        int skipped = 0;
        var written = packs.Select(p => p.File).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.GetFiles(outputFolder, "*.skbn").Where(f => !written.Contains(Path.GetFileName(f)))) {
            foreach (var level in LevelParser.ParseSkbn(File.ReadAllText(file), new List<string>())) {
                seen.Add(string.Join('\n', level.Map));
            }
        }
        foreach (var file in Directory.GetFiles(inputFolder, "d*_s*.txt").Order(StringComparer.Ordinal)) {
            foreach (var c in Read(file)) {
                string key = string.Join('\n', c.Level.Map);
                if (!seen.Add(key) || !Check(c)) {
                    skipped++;
                    continue;
                }
                if (!pools.TryGetValue(c.Difficulty, out var pool)) {
                    pools[c.Difficulty] = pool = new Queue<Candidate>();
                }
                pool.Enqueue(c);
            }
        }
        Console.WriteLine($"usable: {string.Join(", ", pools.OrderBy(p => p.Key).Select(p => $"d{p.Key} {p.Value.Count}"))}; skipped {skipped}");

        foreach (var pack in packs) {
            var levels = new List<Candidate>();
            foreach (var (difficulty, count) in pack.Bands) {
                for (int i = 0; i < count && pools.TryGetValue(difficulty, out var pool) && pool.Count > 0; i++) {
                    levels.Add(pool.Dequeue());
                }
            }
            int wanted = pack.Bands.Sum(b => b.Count);
            if (levels.Count < wanted) {
                Console.WriteLine($"{pack.Name}: only {levels.Count} of {wanted} levels: generate more of its difficulties");
                continue;
            }
            levels = [.. levels.OrderBy(l => l.Difficulty).ThenBy(l => l.Score)];
            var text = new StringBuilder();
            for (int i = 0; i < levels.Count; i++) {
                text.Append(i + 1).Append('\n')
                    .Append(pack.Name).Append(' ').Append(i + 1).Append('\n')
                    .Append(levels[i].Solution).Append('\n');
                foreach (var row in levels[i].Level.Map) {
                    text.Append(row).Append('\n');
                }
                text.Append("~~~~~~~~\n");
            }
            File.WriteAllText(Path.Combine(outputFolder, pack.File), text.ToString());
            var pushes = levels.Select(l => Solver.SolvePushes(new GameState(l.Level))!.Count).ToList();
            Console.WriteLine($"{pack.Name}: {levels.Count} levels, pushes {pushes.Min()}–{pushes.Max()} (avg {pushes.Average():F1})");
        }
    }

    private static IEnumerable<Candidate> Read(string file) {
        var lines = File.ReadAllLines(file);
        for (int i = 0; i < lines.Length; i++) {
            var head = Header().Match(lines[i]);
            if (!head.Success) {
                continue;
            }
            var rows = new List<string>();
            int j = i + 1;
            for (; j < lines.Length && !lines[j].StartsWith(';') && lines[j].Trim().Length > 0; j++) {
                rows.Add(lines[j]);
            }
            string? solution = j < lines.Length && lines[j].StartsWith("; solution:") ? lines[j]["; solution:".Length..].Trim() : null;
            i = j;
            if (solution == null || lines[i - rows.Count - 1].Contains("best effort")) {
                continue;
            }
            Level level;
            try {
                level = new Level(rows);
            } catch (FormatException) {
                continue;
            }
            yield return new Candidate(int.Parse(head.Groups[1].Value), double.Parse(head.Groups[2].Value, CultureInfo.InvariantCulture),
                level, solution, Path.GetFileName(file));
        }
    }

    private static bool Check(Candidate c) {
        var game = new GameState(c.Level);
        game.Replay(c.Solution);
        if (!game.IsSolved) {
            return false;
        }
        var pushes = Solver.SolvePushes(new GameState(c.Level), 200_000);
        return pushes != null && pushes.Count == game.Pushes;
    }

    [GeneratedRegex(@"^; difficulty (\d+)\b.*\bscore ([\d.]+)")]
    private static partial Regex Header();
}
