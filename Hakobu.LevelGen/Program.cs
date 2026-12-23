// Hakobu level pack generator (a developer tool, not shipped).
//
//   dotnet run -c Release --project Hakobu.LevelGen -- try <rows> <cols> <boxes> <density> <minPushes> <count>
//       prints sample levels for one setting
//   dotnet run -c Release --project Hakobu.LevelGen -- import <generatorOutputFolder> <outputFolder> [name …]
//       writes the shipped packs (Packs.Imported, or only the named ones) from level generator output
//   dotnet run -c Release --project Hakobu.LevelGen -- append <generatorOutputFolder> <packFile> <difficulty> <count> [seedFrom]
//       adds count checked levels of one difficulty to the end of a pack, leaving its levels as they are
//   dotnet run -c Release --project Hakobu.LevelGen -- packs <outputFolder> [name …]
//       writes every pack in Packs.All (or only the named ones) as <File>.skbn
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using Hakobu.Core;
using Hakobu.LevelGen;

if (args.Length >= 7 && args[0] == "try") {
    var s = new GeneratorSettings {
        Rows = int.Parse(args[1]),
        Cols = int.Parse(args[2]),
        Boxes = int.Parse(args[3]),
        WallDensity = double.Parse(args[4], System.Globalization.CultureInfo.InvariantCulture),
        MinPushes = int.Parse(args[5]),
    };
    var sw = Stopwatch.StartNew();
    var found = Generate(s, int.Parse(args[6]), seed: 1);
    foreach (var g in found) {
        Console.WriteLine($"pushes {g.Pushes}, moves {g.Moves}, box changes {g.BoxChanges}");
        foreach (var row in Generator.Rows(g.Level)) {
            Console.WriteLine(row);
        }
        Console.WriteLine();
    }
    Console.WriteLine($"{found.Count} levels in {sw.Elapsed.TotalSeconds:F1} s");
    return;
}

if (args.Length >= 3 && args[0] == "import") {
    Import.Run(args[1], args[2], args[3..]);
    return;
}

if (args.Length >= 5 && args[0] == "append") {
    Import.Append(args[1], args[2], int.Parse(args[3]), int.Parse(args[4]), args.Length >= 6 ? int.Parse(args[5]) : 0);
    return;
}

if (args.Length >= 2 && args[0] == "packs") {
    Directory.CreateDirectory(args[1]);
    var only = args.Skip(2).ToHashSet(StringComparer.OrdinalIgnoreCase);
    foreach (var pack in Packs.All.Where(p => only.Count == 0 || only.Contains(p.Name))) {
        var sw = Stopwatch.StartNew();
        var levels = new List<GeneratedLevel>();
        foreach (var tier in pack.Tiers) {
            levels.AddRange(Generate(tier.Settings, tier.Count, pack.Seed * 10 + levels.Count, levels));
        }
        levels = [.. levels.OrderBy(l => l.Score)];
        var text = new StringBuilder();
        for (int i = 0; i < levels.Count; i++) {
            text.Append(i + 1).Append('\n')
                .Append(pack.Name).Append(' ').Append(i + 1).Append('\n')
                .Append(levels[i].Solution).Append('\n');
            foreach (var row in Generator.Rows(levels[i].Level)) {
                text.Append(row).Append('\n');
            }
            text.Append("~~~~~~~~\n");
        }
        File.WriteAllText(Path.Combine(args[1], pack.File), text.ToString());
        Console.WriteLine($"{pack.Name}: {levels.Count} levels, pushes {levels.Min(l => l.Pushes)}–{levels.Max(l => l.Pushes)} (avg {levels.Average(l => l.Pushes):F1}), {sw.Elapsed.TotalSeconds:F0} s");
    }
    return;
}

Console.WriteLine("usage: try <rows> <cols> <boxes> <density> <minPushes> <count> | import <generatorOutput> <outputFolder> | append <generatorOutput> <packFile> <difficulty> <count> [seedFrom] | packs <outputFolder> [name …]");

// Generates count different levels on all cores; skips maps already in avoid.
static List<GeneratedLevel> Generate(GeneratorSettings s, int count, int seed, IReadOnlyList<GeneratedLevel>? avoid = null) {
    var found = new ConcurrentDictionary<string, GeneratedLevel>();
    var known = (avoid ?? []).Select(l => string.Join('\n', Generator.Rows(l.Level))).ToHashSet();
    int attempt = 0;
    Parallel.For(0, Environment.ProcessorCount, worker => {
        while (found.Count < count) {
            int n = Interlocked.Increment(ref attempt);
            var level = Generator.TryGenerate(new Random(seed * 1_000_003 + n), s);
            if (level == null) {
                continue;
            }
            var key = string.Join('\n', Generator.Rows(level.Level));
            if (!known.Contains(key)) {
                found.TryAdd(key, level);
            }
        }
    });
    // Workers can overshoot count: keep a stable choice of the levels found.
    return [.. found.OrderBy(kv => kv.Key, StringComparer.Ordinal).Take(count).Select(kv => kv.Value)];
}
