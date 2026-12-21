namespace Hakobu.Services;

// Windows has no game service: achievements stay in the app.
public static partial class GameServices {
    private static partial bool PlatformAvailable() => false;

    private static partial Task<bool> PlatformSignInAsync(bool interactive) => Task.FromResult(false);

    private static partial Task<bool> PlatformReportAsync(string id, int value, int target, bool earned) => Task.FromResult(false);

    private static partial Task<bool> PlatformSubmitAsync(string board, long score) => Task.FromResult(false);

    private static partial Task PlatformShowAsync(bool leaderboards) => Task.CompletedTask;
}
