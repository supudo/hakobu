namespace Hakobu.Controls;

using Hakobu.Theming;
using Microsoft.Maui.Controls.Shapes;

// The small picture of a pack in the Packs and Store screens (Packs.dc.html, Store.dc.html): the design's
// mini board drawn in the pack's theme, on the theme's background, with an optional icon badge.
// Pack banners from the design will replace the board later.
public static class PackArt {
    private static readonly Lazy<Level> Mini = new(() => new Level(new[] { "######", "#. $ #", "# @  #", "#  * #", "######" }));

    public static View Thumbnail(PackInfo pack, double size, double tile, double radius, bool badge) {
        var theme = pack.Theme;
        var board = MiniBoard(theme, tile);
        var grid = new Grid { WidthRequest = size, HeightRequest = size, InputTransparent = true };
        grid.Children.Add(board);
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
