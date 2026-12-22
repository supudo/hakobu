namespace Hakobu.Controls;

using Microsoft.Maui.Controls.Shapes;

// The round achievement badge (design/achievements, boards 02 and 07): earned, a disc with a darker edge below
// and a light inner ring around a cream icon; locked, a dashed circle around a muted icon. General badges are
// shu red (the Goal tokens); a pack's badges take its theme's accent, with the accent at 68 % over black as
// the edge. The cream icon keeps at least 3 : 1 on every accent, light and dark.
// The large pack badges (badge_<pack>_<type>, from documentation/prompt-design-pack-art.md) drop in without code
// changes: when Resources/Raw/Art/badges/badge_<pack>_<type>.png exists, an earned badge shows that picture.
public sealed class AchievementBadge : Grid {
    private static readonly Dictionary<string, bool> PictureExists = [];

    private readonly double _size;
    private readonly Ellipse _edge = new() { InputTransparent = true };
    private readonly Ellipse _disc = new() { InputTransparent = true };
    private readonly Ellipse _ring = new() { InputTransparent = true };
    private readonly SvgIcon _icon = new() { HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
    private readonly Image _picture = new() { IsVisible = false, Aspect = Aspect.AspectFit, InputTransparent = true };
    private string? _pictureFile;

    public AchievementBadge(double size = 48) {
        _size = size;
        WidthRequest = size;
        HeightRequest = size;
        _icon.WidthRequest = _icon.HeightRequest = Math.Round(size * 22 / 48);
        _edge.TranslationY = Math.Max(2, Math.Round(size / 24));
        Children.Add(_edge);
        Children.Add(_disc);
        Children.Add(_ring);
        Children.Add(_icon);
        Children.Add(_picture);
        AutomationProperties.SetIsInAccessibleTree(this, false);
    }

    public void Show(Achievement achievement, bool earned) {
        _icon.Source = achievement.Icon;
        _edge.IsVisible = earned;
        if (earned) {
            if (achievement.Pack is { } pack) {
                var theme = pack.Theme;
                _disc.SetAppTheme<Brush>(Shape.FillProperty, new SolidColorBrush(theme.Light.Accent), new SolidColorBrush(theme.Dark.Accent));
                _edge.SetAppTheme<Brush>(Shape.FillProperty, new SolidColorBrush(EdgeOf(theme.Light.Accent)), new SolidColorBrush(EdgeOf(theme.Dark.Accent)));
            } else {
                ThemedBrush(_edge, Shape.FillProperty, "GoalEdge");
                ThemedBrush(_disc, Shape.FillProperty, "Goal");
            }
            _ring.RemoveBinding(Shape.StrokeProperty);
            _ring.Stroke = new SolidColorBrush(Color.FromArgb("#40FFFFFF"));
            _ring.StrokeDashArray = new DoubleCollection();
            _ring.StrokeThickness = Math.Round(_size * 2.5 / 48 * 2) / 2;
            _ring.Margin = _ring.StrokeThickness / 2;
            _icon.RemoveBinding(SvgIcon.ColorProperty);
            _icon.Color = Color.FromArgb("#FFF3E6");
        } else {
            _disc.RemoveBinding(Shape.FillProperty);
            _disc.Fill = Microsoft.Maui.Controls.Brush.Transparent;
            ThemedBrush(_ring, Shape.StrokeProperty, "ButtonEdge");
            _ring.StrokeThickness = _size > 60 ? 2.5 : 2;
            _ring.Margin = _ring.StrokeThickness / 2;
            double dash = _size > 60 ? 4 : 3;
            _ring.StrokeDashArray = new DoubleCollection { dash, dash };
            _icon.SetAppThemeColor(SvgIcon.ColorProperty, Sheet.Res("TextMutedLight"), Sheet.Res("TextMutedDark"));
        }
        ShowPicture(earned && achievement.Pack != null ? PictureFile(achievement) : null);
    }

    // The badge's own art for a pack achievement, by its type: badge_hoshi_summit for "hoshi_summit".
    private static string PictureFile(Achievement a) => $"Art/badges/badge_{a.Id}.png";

    private void ShowPicture(string? file) {
        _pictureFile = file;
        SetDrawn(true);
        if (file == null) {
            return;
        }
        if (PictureExists.TryGetValue(file, out bool exists)) {
            if (exists) {
                Use(file);
            }
            return;
        }
        _ = CheckAsync(file);
    }

    private async Task CheckAsync(string file) {
        bool exists;
        try {
            exists = await FileSystem.AppPackageFileExistsAsync(file);
        } catch (Exception) {
            exists = false;
        }
        PictureExists[file] = exists;
        if (exists && _pictureFile == file) {
            Use(file);
        }
    }

    private void Use(string file) {
        _picture.Source = ImageSource.FromStream(async _ => await FileSystem.OpenAppPackageFileAsync(file));
        SetDrawn(false);
    }

    // The drawn badge, or the picture over its place.
    private void SetDrawn(bool drawn) {
        _disc.IsVisible = _ring.IsVisible = _icon.IsVisible = drawn;
        _edge.IsVisible = drawn && _edge.IsVisible;
        _picture.IsVisible = !drawn;
    }

    // The badge's edge: the accent at 68 % over black.
    public static Color EdgeOf(Color accent) => new(accent.Red * .68f, accent.Green * .68f, accent.Blue * .68f);

    // A Brush property in the light or dark colour of an app resource (SetAppThemeColor only sets Color properties).
    private static void ThemedBrush(BindableObject view, BindableProperty property, string key) =>
        view.SetAppTheme<Brush>(property, new SolidColorBrush(Sheet.Res(key + "Light")), new SolidColorBrush(Sheet.Res(key + "Dark")));

    // A four-point star (the sparks around an earned badge), size pt wide.
    public static Microsoft.Maui.Controls.Shapes.Path Spark(double size, Color color) => new() {
        Data = (Geometry)new PathGeometryConverter().ConvertFromInvariantString(
            "M12 0C12.9 7.6 16.4 11.1 24 12C16.4 12.9 12.9 16.4 12 24C11.1 16.4 7.6 12.9 0 12C7.6 11.1 11.1 7.6 12 0Z")!,
        Fill = new SolidColorBrush(color),
        StrokeThickness = 0,
        Aspect = Stretch.Uniform,
        WidthRequest = size,
        HeightRequest = size,
        HorizontalOptions = LayoutOptions.Center,
        VerticalOptions = LayoutOptions.Center,
        InputTransparent = true,
    };
}
