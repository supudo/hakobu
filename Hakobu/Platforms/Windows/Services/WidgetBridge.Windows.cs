namespace Hakobu.Services;

// Windows has no home screen widget: nothing is stored.
public static partial class WidgetBridge {
    public static partial void Save(WidgetSnapshot snapshot) {
    }

    public static partial WidgetSnapshot? Load() => null;
}
