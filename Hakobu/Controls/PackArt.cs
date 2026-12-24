namespace Hakobu.Controls;

using Hakobu.Rendering;
using Hakobu.Theming;
using Microsoft.Maui.Controls.Shapes;

// The pictures of a pack. The pack art from the design (design/packs/assets/packs, written into the app by
// tools/make_pack_art.py) is looked up here by pack, in one place: the thumbnail (Packs, Store, purchase sheet) and
// the banner (Store, Levels), light or dark with the app, and for the free packs under the Kami board style the
// _kami files when they exist. A pack without its art keeps the drawn look: the design's mini board in the pack's
// theme on the theme's background. Screens await PackPictures.LoadAsync before they build, so the lookup knows
// which files there are.
public static class PackArt {
    private static readonly Lazy<Level> Mini = new(() => new Level(new[] { "######", "#. $ #", "# @  #", "#  * #", "######" }));

    // The art file of a pack for the appearance, or null when it has none. artId: the id the art is filed under
    // (the pack's own, or "all" for the bundle).
    public static string? File(PackInfo pack, string kind, bool dark, string? artId = null) =>
        PackPictures.PackFile(artId ?? pack.Id, kind, dark, kami: artId == null && pack.IsFree && AppSettings.BoardStyle == PackThemes.Kami.Id);

    // Before a screen builds: the list of art files. The pictures it will show (kinds: "thumb", "banner") start being
    // read and parsed off the UI thread, for the current appearance, while the screen builds: waiting for them made
    // the first visit to Packs and Store about 200 ms slower on the Galaxy A51.
    public static async Task PrepareAsync(IEnumerable<PackInfo> packs, params string[] kinds) {
        await PackPictures.LoadAsync();
        bool dark = Application.Current?.RequestedTheme == AppTheme.Dark;
        foreach (var file in packs.SelectMany(p => kinds.Select(k => File(p, k, dark))).OfType<string>().Distinct()) {
            _ = PackPictures.PictureAsync(file);
        }
    }

    // The square picture: the pack's thumbnail art, or the mini board. badge adds the pack's icon in a well, only on
    // the mini board: the art is the pack's own picture, and a well would cover it (design round 2, decision 1).
    public static View Thumbnail(PackInfo pack, double size, double tile, double radius, bool badge, string? artId = null) {
        var theme = pack.Theme;
        var grid = new Grid { WidthRequest = size, HeightRequest = size, InputTransparent = true };
        if (PackPictures.PackFile(artId ?? pack.Id, "thumb", false, false) != null) {
            grid.Children.Add(new PackPicture(dark => File(pack, "thumb", dark, artId)));
            badge = false;
        } else {
            grid.Children.Add(MiniBoard(theme, tile));
        }
        if (badge) {
            var icon = new SvgIcon { Source = pack.Icon, Color = Colors.White, WidthRequest = 18, HeightRequest = 18, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
            var well = new Border {
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 10 },
                WidthRequest = 30,
                HeightRequest = 30,
                Margin = 6,
                HorizontalOptions = LayoutOptions.Start,
                VerticalOptions = LayoutOptions.Start,
                Content = icon,
            };
            well.SetAppThemeColor(VisualElement.BackgroundColorProperty, theme.Light.Accent, theme.Dark.Accent);
            grid.Children.Add(well);
        }
        var frame = new Border {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = radius },
            WidthRequest = size,
            HeightRequest = size,
            Content = grid,
            InputTransparent = true,
            VerticalOptions = LayoutOptions.Center,
        };
        frame.SetAppThemeColor(VisualElement.BackgroundColorProperty, theme.Light.Background, theme.Dark.Background);
        AutomationProperties.SetIsInAccessibleTree(frame, false);
        return frame;
    }

    // The pack's banner on a rounded frame, as wide as its place and 1 / aspect of that tall (aspect from 4:3 to
    // PackPictures.BannerWidest; the picture is cropped to fit, never squeezed). Where that would be taller than
    // maxHeight, the banner keeps its aspect and gets narrower, centred. Null when the pack has no banner, so the
    // screen keeps its old look. artId: as in File (the bundle's banner is "all", on the theme of pack).
    public static View? Banner(PackInfo pack, CornerRadius corners, double aspect, double maxHeight, string? artId = null) {
        if (PackPictures.PackFile(artId ?? pack.Id, "banner", false, false) == null) {
            return null;
        }
        aspect = Math.Clamp(aspect, 4.0 / 3.0, PackPictures.BannerWidest);
        var frame = new Border {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = corners },
            Content = new PackPicture(dark => File(pack, "banner", dark, artId)),
            InputTransparent = true,
            HorizontalOptions = LayoutOptions.Center,
        };
        frame.SetAppThemeColor(VisualElement.BackgroundColorProperty, pack.Theme.Light.Background, pack.Theme.Dark.Background);
        var host = new Grid { InputTransparent = true, HeightRequest = Math.Min(maxHeight, 120), Children = { frame } };
        host.SizeChanged += (_, _) => {
            if (host.Width <= 0) {
                return;
            }
            double height = Math.Round(Math.Min(host.Width / aspect, maxHeight));
            double width = Math.Min(host.Width, Math.Round(height * aspect));
            if (Math.Abs(host.HeightRequest - height) > .5) {
                host.HeightRequest = height;
            }
            frame.WidthRequest = width;
            frame.HeightRequest = height;
        };
        AutomationProperties.SetIsInAccessibleTree(host, false);
        return host;
    }

    // The mini board drawn in a theme (pack pictures and the board style preview in Settings).
    public static BoardView MiniBoard(PackTheme theme, double tile) {
        var board = new BoardView {
            Theme = theme,
            ReduceMotion = true,
            SwipeEnabled = false,
            Inset = new Thickness(0),
            MaxTile = tile,
            WidthRequest = Mini.Value.Cols * tile,
            HeightRequest = Mini.Value.Rows * tile,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            InputTransparent = true,
        };
        board.Load(new GameState(Mini.Value));
        return board;
    }

    // A small crate in a theme's colours (the Achievements section headers, the pack chip): the box with its
    // darker edge below and the cord across it.
    public static View Crate(PackTheme theme, double size) {
        double radius = Math.Round(size * .22);
        double cord = Math.Max(1.5, Math.Round(size / 10 * 2) / 2);
        var edge = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = radius }, TranslationY = Math.Max(1.5, size / 12) };
        edge.SetAppThemeColor(VisualElement.BackgroundColorProperty, theme.Light.BoxEdge, theme.Dark.BoxEdge);
        var face = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = radius } };
        face.SetAppThemeColor(VisualElement.BackgroundColorProperty, theme.Light.Box, theme.Dark.Box);
        var across = new BoxView { HeightRequest = cord, VerticalOptions = LayoutOptions.Center };
        var down = new BoxView { WidthRequest = cord, HorizontalOptions = LayoutOptions.Center };
        foreach (var line in new[] { across, down }) {
            line.SetAppThemeColor(BoxView.ColorProperty, theme.Light.Cord, theme.Dark.Cord);
        }
        face.Content = new Grid { Children = { across, down } };
        var crate = new Grid {
            WidthRequest = size,
            HeightRequest = size,
            InputTransparent = true,
            VerticalOptions = LayoutOptions.Center,
            Children = { edge, face },
        };
        AutomationProperties.SetIsInAccessibleTree(crate, false);
        return crate;
    }
}
