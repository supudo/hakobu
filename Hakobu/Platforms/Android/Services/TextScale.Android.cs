namespace Hakobu.Services;

public static partial class TextScale {
    public static partial double Factor() => Android.App.Application.Context.Resources?.Configuration?.FontScale ?? 1;
}
