namespace Hakobu.Core;

// The rules of stars and unlocking. The app's Services/Progress applies them; How to play (HelpFacts) quotes them, so
// the help text never drifts from the game.
public static class GameRules {
    // The first levels of a pack that are open from the start.
    public const int OpenAtStart = 3;

    // Solving a level opens this many levels after it.
    public const int UnlockAhead = 3;

    // Stars for a solved level, and for one solved in the fewest pushes. Moves don't count.
    public const int StarsForSolve = 1;
    public const int StarsForFewestPushes = 2;
}
