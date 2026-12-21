namespace Hakobu.Services;

// System bar colours. On Android below 15 both bars take the page colour; from 15 the app draws edge to edge
// and the system ignores bar colours. iOS has no coloured system bars.
public static partial class SystemBars {
    public static partial void Apply();

    // The dialog scrim over the bars, 0 (none) to 1 (fully shown). Android below 15 colours the bars
    // itself, so the scrim drawn by the app cannot reach them; elsewhere the app draws behind the bars.
    public static partial void Dim(double amount);
}
