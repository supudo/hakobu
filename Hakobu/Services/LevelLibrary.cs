namespace Hakobu.Services;

// A level pack shipped as a raw asset. Errors lists the levels that failed to parse (skipped).
public sealed record LevelPack(string Id, string Name, string Credit, IReadOnlyList<Level> Levels, IReadOnlyList<string> Errors);

// Loads the bundled level packs. Only Microban ships in this phase.
public static class LevelLibrary {
    private static LevelPack? _microban;

    public static async Task<LevelPack> GetMicrobanAsync() {
        if (_microban != null) {
            return _microban;
        }
        await using var stream = await FileSystem.OpenAppPackageFileAsync("Levels/Microban.skbn");
        using var reader = new StreamReader(stream);
        var text = await reader.ReadToEndAsync();
        var errors = new List<string>();
        var levels = LevelParser.ParseSkbn(text, errors);
        _microban = new LevelPack("microban", "Microban", AppLanguages.Pack_MicrobanCredit, levels, errors);
        return _microban;
    }
}
