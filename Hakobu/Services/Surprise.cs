namespace Hakobu.Services;

// The app's side of Surprise me (Hakobu.Core/SurprisePick): it reads the open and solved levels (as the daily puzzle
// does), today's daily puzzle and the level played last, and picks a level each time it is asked. Nothing is stored.
// Used by the hakobu://surprise link (Navigation/DeepLinks), so the Packs button and the app shortcut go through the
// link rules too. Read Preferences on the main thread, as everywhere else.
public static class Surprise {
    // A random open, unsolved level; null when none is left.
    public static async Task<LevelRef?> PickAsync() {
        var (_, open, solved) = await DailyPuzzle.LevelsAsync();
        var daily = await DailyPuzzle.GetAsync();
        return SurprisePick.Make(new SurpriseInput(open, solved, daily.Pick, AppSettings.LastPlayed));
    }
}
