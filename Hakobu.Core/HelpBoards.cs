namespace Hakobu.Core;

// What an example board's script shows.
public enum HelpBoardEnd {
    Solved,       // the script solves the level
    Stuck,        // the script pushes a box into a corner away from a goal (Deadlocks)
}

// A tiny level for a How to play page, with a scripted line of play in LURD notation (lower case a step, upper case a
// push). The app's Help pages draw it with BoardView and play the script on a loop; HelpTests checks that each script
// does what its page says.
public sealed record HelpBoard(string Id, string Map, string Script, HelpBoardEnd End) {
    public Level Level => LevelParser.ParseXsb(Map)[0];
}

public static class HelpBoards {
    // The goal: a box two steps left of a goal, pushed right onto it.
    public static readonly HelpBoard Goal = new("goal", """
        ######
        #    #
        #@$ .#
        #    #
        ######
        """, "RR", HelpBoardEnd.Solved);

    // Moving: walk two steps right, then push the box down onto the goal.
    public static readonly HelpBoard Moving = new("moving", """
        #####
        #@  #
        #  $#
        #  .#
        #####
        """, "rrD", HelpBoardEnd.Solved);

    // Stuck boxes: the box is pushed up to the wall, then left into a corner that is not a goal.
    public static readonly HelpBoard Stuck = new("stuck", """
        ######
        #    #
        #@$  #
        #   .#
        ######
        """, "drUruL", HelpBoardEnd.Stuck);

    // Stars: the box reaches the goal in the fewest pushes the level allows.
    public static readonly HelpBoard Stars = new("stars", """
        ######
        #@   #
        # $ .#
        #    #
        ######
        """, "dRR", HelpBoardEnd.Solved);

    public static IReadOnlyList<HelpBoard> All { get; } = [Goal, Moving, Stuck, Stars];
}
