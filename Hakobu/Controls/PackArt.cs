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
}
