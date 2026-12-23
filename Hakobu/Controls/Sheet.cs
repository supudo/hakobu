namespace Hakobu.Controls;

using Hakobu.Animation;
using Microsoft.Maui.Controls.Shapes;

// The in-app dialog: a scrim and a card that pops in (Pause.dc.html in the handoff). Every popup in the
// app uses it instead of the system alert and action sheet, so dialogs follow the design in light and dark.
// Pages are plain views built with the helpers below; Show opens the card, Swap changes its page.
public sealed class Sheet : Grid {
    private readonly BoxView _scrim;
    private readonly Grid _cardHost;
    private readonly Grid _safe;
    private readonly BoxView _area;
    private readonly Border _card;
    private readonly ScrollView _scroll;
    private bool _closing;

    public bool IsOpen => IsVisible && !_closing;

    // The page the open card shows, or null when it is closed or closing.
    public View? Shown => IsOpen ? _scroll.Content : null;
    // Fades instead of the pop (the player's switch or the system setting), read at each show, swap and close.
    public bool ReduceMotion => AppSettings.MotionReduced;

    // While set, the scrim, Back and CloseAsync leave the card open (a purchase in progress).
    public bool Locked { get; set; }

    // Raised after the card has gone (closed by a button, the scrim or Back).
    public event EventHandler? Closed;

    public Sheet() {
        IsVisible = false;
        _scrim = new BoxView { Opacity = 0 };
        _scrim.SetAppThemeColor(BoxView.ColorProperty, Res("ScrimLight"), Res("ScrimDark"));
        var tap = new TapGestureRecognizer();
        tap.Tapped += async (_, _) => await CloseAsync();
        _scrim.GestureRecognizers.Add(tap);
        AutomationProperties.SetIsInAccessibleTree(_scrim, false);

        _scroll = new ScrollView { Orientation = ScrollOrientation.Vertical };
        _card = new Border {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 30 },
            Padding = new Thickness(18, 22, 18, 18),
            Content = _scroll,
        };
        _card.SetAppThemeColor(Border.BackgroundColorProperty, Res("SurfaceLight"), Res("SurfaceDark"));
        // The card's 4 px edge (box-shadow: 0 4px 0 var(--line))
        var edge = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 30 }, TranslationY = 4, InputTransparent = true };
        edge.SetAppThemeColor(Border.BackgroundColorProperty, Res("HairlineLight"), Res("HairlineDark"));
        AutomationProperties.SetIsInAccessibleTree(edge, false);

        // The soft shadow (0 24px 60px) is on its own shape behind the card: on Android a Shadow on the
        // card itself can hide the canvases (icons, mascot) inside it.
        var shadow = new Border {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 30 },
            InputTransparent = true,
            Shadow = new Shadow { Brush = Colors.Black, Opacity = .3f, Radius = 30, Offset = new Point(0, 24) },
        };
        shadow.SetAppThemeColor(Border.BackgroundColorProperty, Res("SurfaceLight"), Res("SurfaceDark"));
        AutomationProperties.SetIsInAccessibleTree(shadow, false);
        _cardHost = new Grid {
            Margin = new Thickness(24, 24),
            MaximumWidthRequest = 420,
            VerticalOptions = LayoutOptions.Center,
            Children = { shadow, edge, _card },
        };
        // The scrim covers the whole screen, the status bar included; the card stays inside the safe area.
        SafeAreaEdges = SafeAreaEdges.None;
        // _area fills the space inside the system bars: its size, not the screen's, limits the card.
        _area = new BoxView { Color = Colors.Transparent, InputTransparent = true };
        AutomationProperties.SetIsInAccessibleTree(_area, false);
        _safe = new Grid { SafeAreaEdges = new SafeAreaEdges(SafeAreaRegions.Container), Children = { _area, _cardHost } };
        _area.SizeChanged += (_, _) => FitHeight();
        Children.Add(_scrim);
        Children.Add(_safe);
    }

    // Opens the card with this page.
    public async Task ShowAsync(View page) {
        if (!IsVisible) {
            Sfx.Play(Sound.SheetOpen);
        }
        _closing = false;
        SetPage(page);
        IsVisible = true;
        _cardHost.AbortAnimation("pop");
        if (ReduceMotion) {
            _cardHost.Scale = 1;
            _cardHost.Opacity = 0;
            await Task.WhenAll(
                FadeScrimAsync(1, HakobuDurations.ReducedMotionFade),
                _cardHost.FadeToAsync(1, HakobuDurations.ReducedMotionFade));
            return;
        }
        // hkPop: 0% opacity 0 scale .6, 60% opacity 1 scale 1.04, 100% scale 1
        _cardHost.Scale = .6;
        _cardHost.Opacity = 0;
        var pop = new Microsoft.Maui.Controls.Animation {
            { 0, .6, new Microsoft.Maui.Controls.Animation(v => _cardHost.Scale = v, .6, 1.04) },
            { .6, 1, new Microsoft.Maui.Controls.Animation(v => _cardHost.Scale = v, 1.04, 1) },
            { 0, .6, new Microsoft.Maui.Controls.Animation(v => _cardHost.Opacity = v, 0, 1) },
        };
        var done = new TaskCompletionSource();
        pop.Commit(_cardHost, "pop", 16, HakobuDurations.Dialog, HakobuEasing.Step, (_, _) => done.TrySetResult());
        await Task.WhenAll(FadeScrimAsync(1, 200), done.Task);
    }

    // Changes the page of an open card.
    public async Task SwapAsync(View page) {
        if (!IsVisible) {
            await ShowAsync(page);
            return;
        }
        uint half = ReduceMotion ? HakobuDurations.ReducedMotionFade / 2 : 90;
        await _scroll.FadeToAsync(0, half);
        SetPage(page);
        await _scroll.FadeToAsync(1, half);
    }

    public async Task CloseAsync() {
        if (!IsVisible || _closing || Locked) {
            return;
        }
        _closing = true;
        _cardHost.AbortAnimation("pop");
        uint ms = ReduceMotion ? HakobuDurations.ReducedMotionFade : 160;
        await Task.WhenAll(
            FadeScrimAsync(0, ms),
            _cardHost.FadeToAsync(0, ms),
            ReduceMotion ? Task.CompletedTask : _cardHost.ScaleToAsync(.96, ms, HakobuEasing.EaseOut));
        IsVisible = false;
        _closing = false;
        _scroll.Content = null;
        Closed?.Invoke(this, EventArgs.Empty);
    }

    // Fades the scrim, and the system bars with it where the app can't draw behind them (SystemBars.Dim).
    private Task FadeScrimAsync(double to, uint ms) {
        _scrim.AbortAnimation("scrim");
        double from = _scrim.Opacity;
        var done = new TaskCompletionSource();
        new Microsoft.Maui.Controls.Animation(v => {
            _scrim.Opacity = v;
            SystemBars.Dim(v);
        }, from, to).Commit(_scrim, "scrim", 16, ms, Easing.Linear, (_, _) => done.TrySetResult());
        return done.Task;
    }

    private void SetPage(View page) {
        _scroll.Content = page;
        _scroll.Opacity = 1;
        _scroll.ScrollToAsync(0, 0, false);
        // The card is as tall as its page, but stays inside the screen; a taller page scrolls.
        // (A ScrollView with only a maximum height takes all of it on Android.)
        FitHeight();
    }

    private void FitHeight() {
        if (_scroll.Content is not View page || _area.Width <= 0) {
            return;
        }
        double width = Math.Min(_area.Width - 48, 420) - 36;
        double wanted = page.Measure(width, double.PositiveInfinity).Height;
        // Card margins (48), card padding (40) and its 4 px edge.
        double max = _area.Height - 48 - 40 - 4;
        _scroll.HeightRequest = Math.Min(wanted, max);
    }

    // The page changed its height (How to play's arrow pad came in or went): the card follows it.
    public void Refit() => FitHeight();

    // ---------------------------------------------------------------------
    // Page parts (the handoff's Pause and Settings components)
    // ---------------------------------------------------------------------

    // Colours are read from the app resources each time (HakobuColors.xaml), never cached.
    public static Color Res(string key) =>
        Application.Current!.Resources.TryGetValue(key, out var value) && value is Color color ? color : Colors.Magenta;

    public static void Themed(BindableObject view, BindableProperty property, string key) =>
        view.SetAppThemeColor(property, Res(key + "Light"), Res(key + "Dark"));

    // A page: its parts stacked 10 pt apart.
    public static VerticalStackLayout Page(params View[] parts) {
        var page = new VerticalStackLayout { Spacing = 10 };
        foreach (var part in parts) {
            page.Children.Add(part);
        }
        return page;
    }

    // Mascot (optional), title, and a muted line under it.
    public static View Header(string title, string? subtitle = null, bool mascot = false) {
        var stack = new VerticalStackLayout { Spacing = 4, Padding = new Thickness(0, 0, 0, 8) };
        if (mascot) {
            bool dark = Application.Current?.RequestedTheme == AppTheme.Dark;
            stack.Children.Add(new SvgIcon {
                Folder = "mascot",
                Source = dark ? "mascot_idle_down_dark" : "mascot_idle_down_light",
                Tinted = false,
                WidthRequest = 64,
                HeightRequest = 64,
                HorizontalOptions = LayoutOptions.Center,
            });
        }
        var heading = new Label {
            Text = title,
            FontFamily = "RoundedExtraBold",
            FontSize = 26,
            HorizontalTextAlignment = TextAlignment.Center,
        }.Capped(1.3);   // large titles grow less than body text
        Themed(heading, Label.TextColorProperty, "Text");
        SemanticProperties.SetHeadingLevel(heading, SemanticHeadingLevel.Level1);
        stack.Children.Add(heading);
        if (!string.IsNullOrEmpty(subtitle)) {
            var line = new Label { Text = subtitle, FontFamily = "Atkinson", FontSize = 14, HorizontalTextAlignment = TextAlignment.Center };
            Themed(line, Label.TextColorProperty, "TextMuted");
            stack.Children.Add(line);
        }
        return stack;
    }

    // A title row with a Back button (sub-pages such as Settings and Level select).
    public static View BackHeader(string title, string backLabel, Func<Task> back, string icon = "ic_back") {
        var glyph = new SvgIcon { Source = icon, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        Themed(glyph, SvgIcon.ColorProperty, "SecondaryButtonIcon");
        var button = new PieceButton(glyph, 16, 2) { WidthRequest = 48, HeightRequest = 48, Description = backLabel };
        StyleSecondary(button);
        button.Activated += async (_, _) => await back();
        var heading = new Label { Text = title, FontFamily = "RoundedExtraBold", FontSize = 24, VerticalOptions = LayoutOptions.Center }.Capped(1.3);
        Themed(heading, Label.TextColorProperty, "Text");
        SemanticProperties.SetHeadingLevel(heading, SemanticHeadingLevel.Level1);
        var row = new Grid { ColumnDefinitions = new ColumnDefinitionCollection(new(48), new(GridLength.Star)), ColumnSpacing = 12, Padding = new Thickness(0, 0, 0, 6) };
        row.Add(button, 0);
        row.Add(heading, 1);
        return row;
    }

    // A 48 pt square secondary button with an icon (back, store, settings in screen headers).
    public static PieceButton IconButton(string icon, string description, Func<Task> action) {
        var glyph = new SvgIcon { Source = icon, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        Themed(glyph, SvgIcon.ColorProperty, "SecondaryButtonIcon");
        var button = new PieceButton(glyph, 16, 2) { WidthRequest = 48, HeightRequest = 48, Description = description };
        StyleSecondary(button);
        button.Activated += async (_, _) => await action();
        return button;
    }

    // The red call to action (Resume, OK): 56 pt, radius 20.
    public static PieceButton PrimaryButton(string text, string? icon, Func<Task> action) {
        var content = new HorizontalStackLayout { Spacing = 10, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        if (icon != null) {
            content.Children.Add(new SvgIcon { Source = icon, Color = Colors.White, VerticalOptions = LayoutOptions.Center });
        }
        // A 56 pt button: one line of text, growing only so far.
        content.Children.Add(new Label {
            Text = text,
            FontFamily = "RoundedExtraBold",
            FontSize = 18,
            TextColor = Colors.White,
            VerticalOptions = LayoutOptions.Center,
            LineBreakMode = LineBreakMode.TailTruncation,
        }.Capped(1.3));
        var button = new PieceButton(content, 20, 4) { HeightRequest = 56, Description = text };
        button.Face.StrokeThickness = 0;
        Themed(button.Face, Border.BackgroundColorProperty, "PrimaryAction");
        button.Edge.BackgroundColor = Color.FromArgb("#38000000");
        button.Activated += async (_, _) => await action();
        return button;
    }

    // A menu row: icon, label, chevron (54 pt, radius 18).
    public static PieceButton RowButton(string icon, string text, Func<Task> action) {
        var glyph = new SvgIcon { Source = icon, VerticalOptions = LayoutOptions.Center };
        Themed(glyph, SvgIcon.ColorProperty, "SecondaryButtonIcon");
        var label = new Label {
            Text = text,
            FontFamily = "AtkinsonBold",
            FontSize = 16,
            VerticalOptions = LayoutOptions.Center,
            LineBreakMode = LineBreakMode.TailTruncation
        }.Capped(1.4);   // a 54 pt row
        Themed(label, Label.TextColorProperty, "Text");
        var chevron = new SvgIcon { Source = "ic_chev", WidthRequest = 20, HeightRequest = 20, VerticalOptions = LayoutOptions.Center };
        Themed(chevron, SvgIcon.ColorProperty, "TextMuted");
        var content = new Grid {
            Padding = new Thickness(16, 0),
            ColumnSpacing = 12,
            ColumnDefinitions = new ColumnDefinitionCollection(new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)),
        };
        content.Add(glyph, 0);
        content.Add(label, 1);
        content.Add(chevron, 2);
        var button = new PieceButton(content, 18, 3) { HeightRequest = 54, Description = text };
        StyleSecondary(button);
        button.Activated += async (_, _) => await action();
        return button;
    }

    // A group of rows with hairlines between them (Settings.dc.html).
    public static View Group(params View[] rows) {
        var stack = new VerticalStackLayout();
        for (int i = 0; i < rows.Length; i++) {
            if (i > 0) {
                var line = new BoxView { HeightRequest = 1 };
                Themed(line, BoxView.ColorProperty, "Hairline");
                stack.Children.Add(line);
            }
            stack.Children.Add(rows[i]);
        }
        var group = new Border {
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 20 },
            Content = stack,
        };
        Themed(group, Border.BackgroundColorProperty, "SecondaryButton");
        Themed(group, Border.StrokeProperty, "Hairline");
        return group;
    }

    // A section caption over a group, e.g. CONTROLS.
    public static View Caption(string text) {
        var label = new Label {
            Text = text.ToUpperInvariant(),
            FontFamily = "AtkinsonBold",
            FontSize = 13,
            CharacterSpacing = 1.8,
            Margin = new Thickness(6, 8, 6, 0),
        };
        Themed(label, Label.TextColorProperty, "TextMuted");
        SemanticProperties.SetHeadingLevel(label, SemanticHeadingLevel.Level2);
        return label;
    }

    // A muted note under a group.
    public static Label Note(string text, bool warning = false) {
        var label = new Label { Text = text, FontFamily = warning ? "AtkinsonBold" : "Atkinson", FontSize = 13, Margin = new Thickness(6, 0) };
        Themed(label, Label.TextColorProperty, warning ? "Warning" : "TextMuted");
        return label;
    }

    // Icon tile, title and description, then a switch. Changed returns the value that was kept
    // (a setting can refuse to turn off). While forcedOn says so (the system already reduces motion), the switch
    // shows on, dimmed and can't be changed, with forcedNote under the description; it follows forcedOn when
    // the settings change (AppSettings.Changed) while the row is on screen.
    public static View SwitchRow(string icon, string title, string? description, bool value, Func<bool, bool> changed,
        Func<bool>? forcedOn = null, string? forcedNote = null) {
        var row = RowFrame(icon, title, description, out var grid);
        var toggle = new Toggle(value);
        grid.Add(toggle, 2);
        var hit = HitButton(title);
        SemanticProperties.SetHint(hit, value ? "On" : "Off");
        hit.Clicked += (_, _) => {
            if (forcedOn?.Invoke() == true) {
                return;
            }
            bool kept = changed(!toggle.Value);
            value = kept;
            toggle.Set(kept);
            SemanticProperties.SetHint(hit, kept ? "On" : "Off");
        };
        grid.Add(hit);
        Grid.SetColumnSpan(hit, 3);
        if (forcedOn != null) {
            var note = new Label { Text = forcedNote, FontFamily = "AtkinsonBold", FontSize = 13, IsVisible = false };
            Themed(note, Label.TextColorProperty, "TextMuted");
            AutomationProperties.SetIsInAccessibleTree(note, false);   // the button's hint says it
            ((Layout)grid.Children[1]).Children.Add(note);
            bool? shown = null;
            void Apply() {
                bool forced = forcedOn();
                if (shown == forced) {
                    return;
                }
                bool first = shown == null;
                shown = forced;
                toggle.Set(forced || value, animate: !first);
                toggle.Opacity = forced ? .5 : 1;
                note.IsVisible = forced;
                // TalkBack and VoiceOver read the button: it says why the switch is on, and that it can't be changed.
                hit.IsEnabled = !forced;
                SemanticProperties.SetDescription(hit, forced ? $"{title}. {forcedNote}" : title);
                SemanticProperties.SetHint(hit, forced || value ? "On" : "Off");
            }
            void OnChanged() => MainThread.BeginInvokeOnMainThread(Apply);
            Apply();
            row.Loaded += (_, _) => {
                AppSettings.Changed -= OnChanged;
                AppSettings.Changed += OnChanged;
                Apply();
            };
            row.Unloaded += (_, _) => AppSettings.Changed -= OnChanged;
        }
        return row;
    }

    // Icon tile and title, then the current value and a chevron: opens a page to choose (App icon).
    public static View ValueRow(string icon, string title, string value, Func<Task> open) {
        var row = RowFrame(icon, title, null, out var grid);
        var valueLabel = new Label { Text = value, FontFamily = "Atkinson", FontSize = 15, VerticalOptions = LayoutOptions.Center };
        Themed(valueLabel, Label.TextColorProperty, "TextMuted");
        var chevron = new SvgIcon { Source = "ic_chev", WidthRequest = 20, HeightRequest = 20, VerticalOptions = LayoutOptions.Center };
        Themed(chevron, SvgIcon.ColorProperty, "TextMuted");
        grid.Add(new HorizontalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center, Children = { valueLabel, chevron } }, 2);
        var hit = HitButton($"{title}, {value}");
        hit.Clicked += async (_, _) => await open();
        grid.Add(hit);
        Grid.SetColumnSpan(hit, 3);
        return row;
    }

    // Icon tile, title and description, then a chevron: opens a page (How to play topics, Send feedback).
    public static View LinkRow(string icon, string title, string? description, Func<Task> open) {
        var row = RowFrame(icon, title, description, out var grid);
        var chevron = new SvgIcon { Source = "ic_chev", WidthRequest = 20, HeightRequest = 20, VerticalOptions = LayoutOptions.Center };
        Themed(chevron, SvgIcon.ColorProperty, "TextMuted");
        grid.Add(chevron, 2);
        var hit = HitButton(string.IsNullOrEmpty(description) ? title : $"{title}, {description}");
        hit.Clicked += async (_, _) => await open();
        grid.Add(hit);
        Grid.SetColumnSpan(hit, 3);
        return row;
    }

    // Icon tile and title, then a segmented control (Light / Dark / System).
    public static View SegmentRow(string icon, string title, string[] options, int selected, Action<int> changed) {
        var row = RowFrame(icon, title, null, out var grid);
        var track = new HorizontalStackLayout { Spacing = 2 };
        var segments = new List<Border>();
        void Paint() {
            for (int i = 0; i < segments.Count; i++) {
                var seg = segments[i];
                var label = (Label)seg.Content!;
                if (i == selected) {
                    Themed(seg, Border.BackgroundColorProperty, "Surface");
                    Themed(label, Label.TextColorProperty, "Text");
                    seg.Shadow = new Shadow { Brush = Colors.Black, Opacity = .15f, Radius = 3, Offset = new Point(0, 1) };
                } else {
                    seg.BackgroundColor = Colors.Transparent;
                    Themed(label, Label.TextColorProperty, "TextMuted");
                    seg.Shadow = null!;
                }
                SemanticProperties.SetDescription(seg, options[i] + (i == selected ? ", selected" : ""));
            }
        }
        for (int i = 0; i < options.Length; i++) {
            int index = i;
            var seg = new Border {
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 9 },
                HeightRequest = 34,
                MinimumWidthRequest = 48,
                Padding = new Thickness(10, 0),
                Content = new Label { Text = options[i], FontFamily = "AtkinsonBold", FontSize = 13, VerticalOptions = LayoutOptions.Center }.Capped(1.4),   // 34 pt
            };
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => {
                selected = index;
                Paint();
                changed(index);
            };
            seg.GestureRecognizers.Add(tap);
            segments.Add(seg);
            track.Children.Add(seg);
        }
        Paint();
        var holder = new Border {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            Padding = 3,
            Content = track,
            VerticalOptions = LayoutOptions.Center,
        };
        Themed(holder, Border.BackgroundColorProperty, "SurfaceInset");
        if (TextScale.Large) {
            // Large text: the choices go under the title, which would otherwise have no room.
            holder.HorizontalOptions = LayoutOptions.Start;
            holder.Margin = new Thickness(62, 0, 14, 14);
            return new VerticalStackLayout { Children = { row, holder } };
        }
        grid.Add(holder, 2);
        return row;
    }

    // Icon tile, title and description, then picture cards to choose from (the board style preview).
    public static View PictureChoiceRow(string icon, string title, string? description, IReadOnlyList<(string Label, View Picture)> options, int selected, Action<int> changed) {
        var row = RowFrame(icon, title, description, out _);
        var cards = new Grid { ColumnSpacing = 10, Padding = new Thickness(14, 0, 14, 14) };
        var frames = new List<Border>();
        void Paint() {
            for (int i = 0; i < frames.Count; i++) {
                bool on = i == selected;
                frames[i].StrokeThickness = on ? 2.5 : 1;
                Themed(frames[i], Border.StrokeProperty, on ? "PrimaryAction" : "Hairline");
                var label = (Label)((VerticalStackLayout)frames[i].Content!).Children[1];
                label.FontFamily = on ? "AtkinsonBold" : "Atkinson";
                Themed(label, Label.TextColorProperty, on ? "Text" : "TextMuted");
                SemanticProperties.SetDescription(frames[i], options[i].Label + (on ? ", " + AppLanguages.Common_Selected : ""));
            }
        }
        for (int i = 0; i < options.Count; i++) {
            int index = i;
            cards.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            var label = new Label { Text = options[i].Label, FontSize = 14, HorizontalOptions = LayoutOptions.Center };
            var frame = new Border {
                StrokeShape = new RoundRectangle { CornerRadius = 14 },
                Padding = 6,
                Content = new VerticalStackLayout { Spacing = 6, Children = { options[i].Picture, label } },
            };
            Themed(frame, Border.BackgroundColorProperty, "Surface");
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => {
                if (selected == index) {
                    return;
                }
                selected = index;
                Paint();
                changed(index);
            };
            frame.GestureRecognizers.Add(tap);
            frames.Add(frame);
            cards.Add(frame, i);
        }
        Paint();
        return new VerticalStackLayout { Children = { row, cards } };
    }

    // A row frame: 36 pt icon tile, title (and description) in the middle, a slot on the right.
    private static View RowFrame(string icon, string title, string? description, out Grid grid) {
        var glyph = new SvgIcon { Source = icon, WidthRequest = 20, HeightRequest = 20, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        Themed(glyph, SvgIcon.ColorProperty, "SecondaryButtonIcon");
        var tile = new Border {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 11 },
            WidthRequest = 36,
            HeightRequest = 36,
            VerticalOptions = LayoutOptions.Center,
            Content = glyph,
        };
        Themed(tile, Border.BackgroundColorProperty, "SurfaceInset");
        var text = new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center };
        var name = new Label { Text = title, FontFamily = "AtkinsonBold", FontSize = 16 };
        Themed(name, Label.TextColorProperty, "Text");
        text.Children.Add(name);
        if (!string.IsNullOrEmpty(description)) {
            var desc = new Label { Text = description, FontFamily = "Atkinson", FontSize = 13 };
            Themed(desc, Label.TextColorProperty, "TextMuted");
            text.Children.Add(desc);
        }
        grid = new Grid {
            MinimumHeightRequest = 60,
            Padding = new Thickness(14, 10),
            ColumnSpacing = 12,
            ColumnDefinitions = new ColumnDefinitionCollection(new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)),
        };
        grid.Add(tile, 0);
        grid.Add(text, 1);
        return grid;
    }

    // An invisible button over a row: the tap target and what the screen reader announces.
    private static Button HitButton(string description) {
        var hit = new Button { BackgroundColor = Colors.Transparent, BorderWidth = 0, Opacity = .011, Padding = 0, Text = "" };
        SemanticProperties.SetDescription(hit, description);
        return hit;
    }

    public static void StyleSecondary(PieceButton button) {
        Themed(button.Face, Border.BackgroundColorProperty, "SecondaryButton");
        Themed(button.Face, Border.StrokeProperty, "ButtonEdge");
        Themed(button.Edge, Border.BackgroundColorProperty, "ButtonEdge");
    }

    // The design's switch: 52 × 32 track, 26 pt white knob, slides in 200 ms.
    private sealed class Toggle : Grid {
        private readonly Border _track;
        private readonly Border _knob;

        public bool Value { get; private set; }

        public Toggle(bool value) {
            WidthRequest = 52;
            HeightRequest = 32;
            VerticalOptions = LayoutOptions.Center;
            InputTransparent = true;
            _track = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 16 } };
            _knob = new Border {
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 13 },
                BackgroundColor = Colors.White,
                WidthRequest = 26,
                HeightRequest = 26,
                HorizontalOptions = LayoutOptions.Start,
                VerticalOptions = LayoutOptions.Center,
                Margin = new Thickness(3, 0),
                Shadow = new Shadow { Brush = Colors.Black, Opacity = .18f, Radius = 0, Offset = new Point(0, 2) },
            };
            Children.Add(_track);
            Children.Add(_knob);
            AutomationProperties.SetIsInAccessibleTree(this, false);
            Set(value, animate: false);
        }

        public void Set(bool value, bool animate = true) {
            Value = value;
            Themed(_track, Border.BackgroundColorProperty, value ? "Positive" : "Track");
            double x = value ? 20 : 0;
            if (animate) {
                _knob.TranslateToAsync(x, 0, HakobuDurations.Toggle, HakobuEasing.Step);
            } else {
                _knob.TranslationX = x;
            }
        }
    }
}
