namespace Hakobu.Services;

public static partial class TextScale {
    // How much Dynamic Type scales a 17 pt body font (the default size is 1).
    public static partial double Factor() => UIKit.UIFontMetrics.DefaultMetrics.GetScaledValue(17) / 17;
}
