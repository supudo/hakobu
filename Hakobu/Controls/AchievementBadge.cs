namespace Hakobu.Controls;

using Microsoft.Maui.Controls.Shapes;

// The round achievement badge (design/achievements, boards 02 and 07): earned, a disc with a darker edge below
// and a light inner ring around a cream icon; locked, a dashed circle around a muted icon. General badges are
// shu red (the Goal tokens); a pack's badges take its theme's accent, with the accent at 68 % over black as
// the edge. The cream icon keeps at least 3 : 1 on every accent, light and dark.
// The large badges (the packs' badge_<pack>_<type>.svg from design/packs/assets/packs and the general ach_<id>.svg
// from design/achievements1, through tools/make_pack_art.py) show in the large places only, which pass artSize: the
// detail sheet, the unlock pop-up and (drawn by ShareCard) the share cards. An earned achievement with its art there
// shows the art in place of the drawn badge, artSize pt square
// (sized so the art's widest frame, radius 452 of its 1024, is as wide as the drawn disc; the first-level token is
// smaller by design: every later frame adds rings around the same token). The list keeps the small
// drawn badge, and a locked achievement the dashed circle.
public sealed class AchievementBadge : Grid {
    // The share of the art's square its widest frame takes (radius 452 of 512).
    public const double ArtDisc = 452.0 / 512.0;

    // The gold of the sparks around the large art (design round 2, decision 3).
    public static readonly Color ArtGold = Color.FromArgb("#D4AA5C");

    private readonly double _size;
    private readonly Ellipse _edge = new() { InputTransparent = true };
    private readonly Ellipse _disc = new() { InputTransparent = true };
    private readonly Ellipse _ring = new() { InputTransparent = true };
    private readonly SvgIcon _icon = new() { HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
    private readonly PackPicture? _picture;
    private string? _pictureFile;
    private int _shown;   // counts Show calls, so a late list read does not show an old achievement's art

    // artSize: 0 for the small badge (the list), or the size of the large art.
    public AchievementBadge(double size = 48, double artSize = 0) {
        _size = size;
        WidthRequest = size;
        HeightRequest = size;
        _icon.WidthRequest = _icon.HeightRequest = Math.Round(size * 22 / 48);
        _edge.TranslationY = Math.Max(2, Math.Round(size / 24));
        Children.Add(_edge);
        Children.Add(_disc);
        Children.Add(_ring);
        Children.Add(_icon);
        if (artSize > 0) {
            _picture = new PackPicture(_ => _pictureFile) {
                IsVisible = false,
                WidthRequest = artSize,
                HeightRequest = artSize,
                Margin = (size - artSize) / 2,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center,
            };
            Children.Add(_picture);
        }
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
        int shown = ++_shown;
        _pictureFile = null;
        SetDrawn(true);
        if (_picture == null || !earned) {
            return;
        }
        if (PackPictures.IsLoaded) {
            ShowPicture(PackPictures.BadgeFile(achievement.Id));
        } else {
            _ = ShowPictureLaterAsync(achievement.Id, shown);
        }
    }

    private async Task ShowPictureLaterAsync(string id, int shown) {
        await PackPictures.LoadAsync();
        if (shown == _shown) {
            ShowPicture(PackPictures.BadgeFile(id));
        }
    }

    private void ShowPicture(string? file) {
        if (file == null || _picture == null) {
            return;
        }
        _pictureFile = file;
        _picture.InvalidateSurface();
        SetDrawn(false);
    }

    // The drawn badge, or the picture over its place.
    private void SetDrawn(bool drawn) {
        _disc.IsVisible = _ring.IsVisible = _icon.IsVisible = drawn;
        _edge.IsVisible = drawn && _edge.IsVisible;
        if (_picture != null) {
            _picture.IsVisible = !drawn;
        }
    }

    // Whether an earned achievement shows its large art (known once PackPictures has loaded its list).
    public static bool HasArt(Achievement achievement) => PackPictures.IsLoaded && PackPictures.BadgeFile(achievement.Id) != null;

    // The frame colour of the large art: the light accent of the pack's theme, or shu red for a general achievement.
    // It stays the same in dark mode and with the Kami board style, as the art does.
    public static Color FrameOf(Achievement achievement) => achievement.Pack?.Theme.Light.Accent ?? Sheet.Res("GoalLight");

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
