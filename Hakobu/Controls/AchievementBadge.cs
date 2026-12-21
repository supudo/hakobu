namespace Hakobu.Controls;

using Microsoft.Maui.Controls.Shapes;

// The round achievement badge (Achievements.dc.html): earned, a goal-red disc with a 2 pt darker edge below
// and a light inner ring around a cream icon; locked, a dashed circle around a muted icon.
public sealed class AchievementBadge : Grid {
    private readonly Ellipse _edge = new() { InputTransparent = true, TranslationY = 2 };
    private readonly Ellipse _disc = new() { InputTransparent = true };
    private readonly Ellipse _ring = new() { InputTransparent = true, StrokeThickness = 2.5, Margin = 1.25 };
    private readonly SvgIcon _icon = new() { HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };

    public AchievementBadge(double size = 48) {
        WidthRequest = size;
        HeightRequest = size;
        _icon.WidthRequest = _icon.HeightRequest = Math.Round(size * 22 / 48);
        Children.Add(_edge);
        Children.Add(_disc);
        Children.Add(_ring);
        Children.Add(_icon);
        AutomationProperties.SetIsInAccessibleTree(this, false);
    }

    public void Show(string icon, bool earned) {
        _icon.Source = icon;
        _edge.IsVisible = earned;
        if (earned) {
            ThemedBrush(_edge, Shape.FillProperty, "GoalEdge");
            ThemedBrush(_disc, Shape.FillProperty, "Goal");
            _ring.RemoveBinding(Shape.StrokeProperty);
            _ring.Stroke = new SolidColorBrush(Color.FromArgb("#40FFFFFF"));
            _ring.StrokeDashArray = new DoubleCollection();
            _icon.RemoveBinding(SvgIcon.ColorProperty);
            _icon.Color = Color.FromArgb("#FFF3E6");
        } else {
            _disc.RemoveBinding(Shape.FillProperty);
            _disc.Fill = Microsoft.Maui.Controls.Brush.Transparent;
            ThemedBrush(_ring, Shape.StrokeProperty, "ButtonEdge");
            _ring.StrokeThickness = 2;
            _ring.StrokeDashArray = new DoubleCollection { 3, 3 };
            _icon.SetAppThemeColor(SvgIcon.ColorProperty, Sheet.Res("TextMutedLight"), Sheet.Res("TextMutedDark"));
        }
        if (earned) {
            _ring.StrokeThickness = 2.5;
        }
    }

    // A Brush property in the light or dark colour of an app resource (SetAppThemeColor only sets Color properties).
    private static void ThemedBrush(BindableObject view, BindableProperty property, string key) =>
        view.SetAppTheme<Brush>(property, new SolidColorBrush(Sheet.Res(key + "Light")), new SolidColorBrush(Sheet.Res(key + "Dark")));
}
