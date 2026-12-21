namespace Hakobu.Services;

// "1 move" / "12 moves" and the like, in the app language (Bulgarian has the same one / many split).
public static class Counts {
    public static string Moves(int n) => n == 1 ? AppLanguages.Count_MoveOne : string.Format(AppLanguages.Count_MovesFormat, n);

    public static string Pushes(int n) => n == 1 ? AppLanguages.Count_PushOne : string.Format(AppLanguages.Count_PushesFormat, n);
}
