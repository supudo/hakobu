namespace Hakobu.Core.Tests;

using Hakobu.Core;

internal static class TestLevels {
    public static string Read(string file) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Levels", file));

    public static IReadOnlyList<Level> Pack(string file, ICollection<string>? errors = null) => LevelParser.Parse(Read(file), file, errors);

    public static Level Microban5 => LevelParser.ParseXsb(Read("microban-005.xsb")).Single();

    public const string Microban5Solution = "LuRllDrdRdrruuLLdlUddlluR";

    // Builds a level from rows written with '|' as the line break.
    public static Level Map(string rows) => new(rows.Split('|'));
}
