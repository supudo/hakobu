namespace Hakobu.Services;

using Hakobu.Theming;

// A loaded level pack. Errors lists the levels that failed to parse (skipped).
public sealed record LevelPack(PackInfo Info, IReadOnlyList<Level> Levels, IReadOnlyList<string> Errors) {
    public string Id => Info.Id;
    public string Name => Info.Name;
    public PackTheme Theme => Info.Theme;
}

// Loads the level packs shipped in Resources/Raw/Levels, once each.
// A catalog pack whose file is not in the app yet loads empty, and GetAllAsync leaves it out.
public static class LevelLibrary {
    private static readonly Dictionary<string, Task<LevelPack>> _packs = [];

    public static Task<LevelPack> GetAsync(PackInfo info) {
        if (!_packs.TryGetValue(info.Id, out var task)) {
            task = LoadAsync(info);
            _packs[info.Id] = task;
        }
        return task;
    }

    public static Task<LevelPack> GetAsync(string id) => GetAsync(PackCatalog.Get(id));

    // The packs that have levels, in catalog order.
    public static async Task<IReadOnlyList<LevelPack>> GetAllAsync() {
        var packs = await Task.WhenAll(PackCatalog.All.Select(GetAsync));
        return packs.Where(p => p.Levels.Count > 0).ToList();
    }

    // On the thread pool: a missing file throws, and exceptions are slow on a cold start.
    private static Task<LevelPack> LoadAsync(PackInfo info) => Task.Run(() => ReadAsync(info));

    private static async Task<LevelPack> ReadAsync(PackInfo info) {
        string text;
        try {
            await using var stream = await FileSystem.OpenAppPackageFileAsync($"Levels/{info.File}");
            using var reader = new StreamReader(stream);
            text = await reader.ReadToEndAsync();
        } catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) {
            return new LevelPack(info, Array.Empty<Level>(), new[] { $"{info.File} is not in the app" });
        }
        var errors = new List<string>();
        var levels = LevelParser.ParseSkbn(text, errors);
        return new LevelPack(info, levels, errors);
    }
}
