namespace Hakobu.Services;

public static partial class SystemBars {
    // iOS has no coloured system bars; pages draw behind the status bar and home indicator.
    public static partial void Apply() {
    }

    public static partial void Dim(double amount) {
    }
}
