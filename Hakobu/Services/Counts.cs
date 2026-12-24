namespace Hakobu.Services;

// "1 move" / "12 moves" and the like, in the app language (English for now).
public static class Counts {
    public static string Moves(int n) => n == 1 ? AppLanguages.Count_MoveOne : string.Format(AppLanguages.Count_MovesFormat, n);

    public static string Boxes(int n) => n == 1 ? AppLanguages.Count_BoxOne : string.Format(AppLanguages.Count_BoxesFormat, n);

    public static string Pushes(int n) => n == 1 ? AppLanguages.Count_PushOne : string.Format(AppLanguages.Count_PushesFormat, n);

    // Reverse mode.
    public static string Pulls(int n) => n == 1 ? AppLanguages.Count_PullOne : string.Format(AppLanguages.Count_PullsFormat, n);

    public static string Squares(int n) => n == 1 ? AppLanguages.Count_SquareOne : string.Format(AppLanguages.Count_SquaresFormat, n);
}
