namespace Hakobu.Services;

// Windows: the app icon can't be changed, so Settings does not offer it.
public static partial class AppIcons {
    private static partial bool PlatformOffered => false;

    private static partial Task PlatformSelectAsync(string id) => Task.CompletedTask;

    private static partial Task PlatformApplyAsync(string id) => Task.CompletedTask;
}
