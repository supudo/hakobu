namespace Hakobu.LevelGen;

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Hakobu.Core;

// Builds the shipped packs from the text a level generator prints (`--solution`): blocks of
// "; difficulty N  pushes P … score S", the map rows, then "; solution: LURD". Every level is checked
// again here: it must parse, its solution must solve it, and the app's Solver must find the same fewest
// pushes within its normal budget. "(best effort)" levels (outside their difficulty band) are skipped.
public static partial class Import {
    public sealed record Candidate(int Difficulty, double Score, Level Level, string Solution, string Source, bool BestEffort);

    // A candidate that passed Check, with its fewest pushes.
    private sealed record Checked(Candidate Level, int Pushes);

    // names: only these packs are written (all of Packs.Imported when empty). Levels already in another
    // pack file in outputFolder are never used again, so a shipped pack keeps its levels to itself.
    public static void Run(string inputFolder, string outputFolder, IReadOnlyCollection<string> names) {
        Directory.CreateDirectory(outputFolder);
        var packs = Packs.Imported.Where(p => names.Count == 0 || names.Contains(p.Name, StringComparer.OrdinalIgnoreCase)).ToList();
        var pools = new Dictionary<int, Queue<Candidate>>();
        var written = packs.Select(p => p.File).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var seen = KnownMaps(outputFolder, written);
        int skipped = 0;
        int checkedCount = 0;
        var checks = new Stopwatch();
        foreach (var file in OutputFiles(inputFolder)) {
            foreach (var c in Read(file)) {
                if (!seen.Add(Key(c.Level))) {
                    skipped++;
                    continue;
                }
                checkedCount++;
                checks.Start();
                string? reason = Check(c, out _);
                checks.Stop();
                if (reason != null) {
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
        Console.WriteLine($"checks: {checks.Elapsed.TotalSeconds:F1} s for {checkedCount} levels"
            + (checkedCount > 0 ? $" ({checks.Elapsed.TotalSeconds / checkedCount:F2} s a level)" : ""));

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
            AppendLevels(text, pack.Name, 1, levels);
            File.WriteAllText(Path.Combine(outputFolder, pack.File), text.ToString());
            var pushes = levels.Select(l => Solver.SolvePushes(new GameState(l.Level))!.Count).ToList();
            Console.WriteLine($"{pack.Name}: {levels.Count} levels, pushes {pushes.Min()}–{pushes.Max()} (avg {pushes.Average():F1})");
        }
    }

    // Adds count levels of one difficulty to the end of an existing pack file, numbered after its last
    // level; the levels already there stay byte for byte. Only output files with seed seedFrom or higher
    // are read. Levels in any pack file of the pack's folder are skipped. Writes nothing when fewer than
    // count levels pass the checks.
    public static void Append(string inputFolder, string packFile, int difficulty, int count, int seedFrom) {
        string original = File.ReadAllText(packFile);
        if (original.Length > 0 && !original.EndsWith('\n')) {
            Console.WriteLine($"{packFile} does not end with a line break: not changed");
            return;
        }
        var existing = LevelParser.ParseSkbn(original);
        string name = Path.GetFileNameWithoutExtension(packFile);
        var seen = KnownMaps(Path.GetDirectoryName(Path.GetFullPath(packFile))!, new HashSet<string>());
        var usable = new List<Checked>();
        var rejected = new SortedDictionary<string, int>(StringComparer.Ordinal);
        int read = 0;
        var checks = new Stopwatch();
        foreach (var file in OutputFiles(inputFolder).Where(f => FileSeed(f) is var (d, s) && d == difficulty && s >= seedFrom)) {
            foreach (var c in Read(file)) {
                read++;
                string? reason = seen.Add(Key(c.Level)) ? null : "already in a pack";
                if (reason == null) {
                    checks.Start();
                    reason = Check(c, out int pushes);
                    checks.Stop();
                    if (reason == null) {
                        usable.Add(new Checked(c, pushes));
                    }
                }
                if (reason != null) {
                    rejected[reason] = rejected.GetValueOrDefault(reason) + 1;
                }
            }
        }
        int checkedCount = read - rejected.GetValueOrDefault("already in a pack");
        Console.WriteLine($"read {read} levels of difficulty {difficulty} (seed {seedFrom} and up): usable {usable.Count}, rejected {read - usable.Count}"
            + (rejected.Count > 0 ? $" ({string.Join(", ", rejected.Select(r => $"{r.Value} {r.Key}"))})" : ""));
        Console.WriteLine($"checks: {checks.Elapsed.TotalSeconds:F1} s for {checkedCount} levels"
            + (checkedCount > 0 ? $" ({checks.Elapsed.TotalSeconds / checkedCount:F2} s a level)" : ""));
        if (usable.Count < count) {
            Console.WriteLine($"{name}: only {usable.Count} of {count} levels: generate about {(int)Math.Ceiling((count - usable.Count) * 1.25)} more of difficulty {difficulty}");
            return;
        }
        // Like import: the first usable levels in file order (not the easiest), then easiest first.
        var added = usable.Take(count).OrderBy(l => l.Pushes).ThenBy(l => l.Level.Score).ToList();
        int first = existing.Count == 0 ? 1 : existing[^1].Number + 1;
        var text = new StringBuilder(original);
        AppendLevels(text, name, first, added.Select(l => l.Level).ToList());
        File.WriteAllText(packFile, text.ToString());
        Console.WriteLine($"{name}: added levels {first}–{first + count - 1}, pushes {added[0].Pushes}–{added[^1].Pushes}"
            + $" (from {string.Join(", ", added.Select(l => l.Level.Source).Distinct().Order(StringComparer.Ordinal))})");
    }

    private static IEnumerable<string> OutputFiles(string inputFolder) =>
        Directory.GetFiles(inputFolder, "d*_s*.txt").Order(StringComparer.Ordinal);

    // (difficulty, seed) from an output file name "d<difficulty>_s<seed>.txt".
    private static (int, int)? FileSeed(string file) {
        var m = FileName().Match(Path.GetFileName(file));
        return m.Success ? (int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value)) : null;
    }

    private static string Key(Level level) => string.Join('\n', level.Map);

    // The maps of every pack file in folder, except the files named in except.
    private static HashSet<string> KnownMaps(string folder, IReadOnlySet<string> except) {
        var seen = new HashSet<string>();
        foreach (var file in Directory.GetFiles(folder, "*.skbn").Where(f => !except.Contains(Path.GetFileName(f)))) {
            foreach (var level in LevelParser.ParseSkbn(File.ReadAllText(file), new List<string>())) {
                seen.Add(Key(level));
            }
        }
        return seen;
    }

    // Writes levels in .skbn form, numbered from first, titled "<pack> <number>".
    private static void AppendLevels(StringBuilder text, string pack, int first, IReadOnlyList<Candidate> levels) {
        for (int i = 0; i < levels.Count; i++) {
            int number = first + i;
            text.Append(number).Append('\n')
                .Append(pack).Append(' ').Append(number).Append('\n')
                .Append(levels[i].Solution).Append('\n');
            foreach (var row in levels[i].Level.Map) {
                text.Append(row).Append('\n');
            }
            text.Append("~~~~~~~~\n");
        }
    }

    private static IEnumerable<Candidate> Read(string file) {
        var lines = File.ReadAllLines(file);
        for (int i = 0; i < lines.Length; i++) {
            var head = Header().Match(lines[i]);
            if (!head.Success) {
                continue;
            }
            bool bestEffort = lines[i].Contains("best effort");
            var rows = new List<string>();
            int j = i + 1;
            for (; j < lines.Length && !lines[j].StartsWith(';') && lines[j].Trim().Length > 0; j++) {
                rows.Add(lines[j]);
            }
            string? solution = j < lines.Length && lines[j].StartsWith("; solution:") ? lines[j]["; solution:".Length..].Trim() : null;
            i = j;
            if (solution == null) {
                continue;
            }
            Level level;
            try {
                level = new Level(rows);
            } catch (FormatException) {
                continue;
            }
            yield return new Candidate(int.Parse(head.Groups[1].Value), double.Parse(head.Groups[2].Value, CultureInfo.InvariantCulture),
                level, solution, Path.GetFileName(file), bestEffort);
        }
    }

    // Null when the level can ship, else why not. pushes: its fewest pushes, when it can.
    private static string? Check(Candidate c, out int pushes) {
        pushes = 0;
        if (c.BestEffort) {
            return "best effort";
        }
        var game = new GameState(c.Level);
        game.Replay(c.Solution);
        if (!game.IsSolved) {
            return "solution does not solve it";
        }
        var solved = Solver.SolvePushes(new GameState(c.Level), 200_000);
        if (solved == null) {
            return "solver found nothing within 200,000 states";
        }
        if (solved.Count != game.Pushes) {
            return "solution is not fewest pushes";
        }
        pushes = game.Pushes;
        return null;
    }

    [GeneratedRegex(@"^; difficulty (\d+)\b.*\bscore ([\d.]+)")]
    private static partial Regex Header();

    [GeneratedRegex(@"^d(\d+)_s(\d+)\.txt$")]
    private static partial Regex FileName();
}
