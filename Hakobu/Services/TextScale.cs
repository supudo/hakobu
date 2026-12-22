namespace Hakobu.Services;

// The system text size as a factor (1 = default): Android font scale, iOS Dynamic Type, Windows text size.
// MAUI scales text by it already; Controls/TextCap caps it for text whose layout can't grow.
// Platform halves: Platforms/*/Services/TextScale.*.cs.
public static partial class TextScale {
    public static partial double Factor();

    // From here text that sits side by side is stacked instead: Home's tiles go to one column, a card's
    // corner label goes under its title.
    public const double LargeFrom = 1.3;

    // Android stores the font scale as a float (1.3 reads as 1.2999999): compare with some room.
    public static bool Large => Factor() >= LargeFrom - .01;
}
