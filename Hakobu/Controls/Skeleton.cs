namespace Hakobu.Controls;

// Skeleton loading (after AlphaDraw's Controls/Skeleton): soft blocks in the shape of the content that is
// coming, drawn in one SkiaSharp view so a placeholder costs one view, not dozens.
//
// A Skeleton lies over the content it stands in for (same grid cell or a sibling that covers it). Each
// shape names a target view of the real layout and is drawn at that view's bounds, so the placeholder is
// exactly where the content will be, and large text grows it like the real text. Targets are hidden while
// loading; Begin and End drive the timing:
// - Begin hides the targets. The placeholder shows only if End has not come within 150 ms (ShowAtOnce for
//   content that is always built after the page is in, such as the level grid), so warm visits show the
//   content directly.
// - Once shown it stays at least 300 ms, then cross-fades to the content in 150 ms.
// - Blocks pulse together (SkeletonClock), between full and 55 % opacity over 1.2 s; with the app's reduce
//   motion setting they stay still.
// - The placeholder is hidden from screen readers. "Loading…" is announced once if a skeleton is still up
//   after a second, and nothing when the content arrives.
// Colours are the design tokens: Track on surfaces and the matcha ground, PipEmpty on the panel green, and
// Surface/Hairline for placeholder cards.
public sealed class Skeleton : SKCanvasView {
    public const int ShowDelayMs = 150, MinShownMs = 300, FadeMs = 150;

    private readonly List<(View? Target, Action<SkeletonPainter, SKRect> Draw, bool Hide)> _shapes = [];
    private readonly Action _redraw;
    private int _version;
    private long _shownAt;
    private bool _loading;
    private bool _listening;

    public bool IsShown { get; private set; }

    public Skeleton() {
        IsVisible = false;
        InputTransparent = true;
        AutomationProperties.SetIsInAccessibleTree(this, false);
        AutomationProperties.SetExcludedWithChildren(this, true);
        _redraw = InvalidateSurface;
        Unloaded += (_, _) => Listen(false);
        SizeChanged += (_, _) => {
            if (IsShown) {
                InvalidateSurface();
            }
        };
        if (Application.Current != null) {
            Application.Current.RequestedThemeChanged += (_, _) => InvalidateSurface();
        }
    }

    // Text lines over a label: one block per width (a share of the label's width), the label's height split
    // evenly between them. Give the label placeholder text with the final number of lines while loading.
    public Skeleton Lines(View target, params float[] widths) => Add(target, (p, r) => {
        float line = r.Height / Math.Max(1, widths.Length);
        for (int i = 0; i < widths.Length; i++) {
            p.Line(new SKRect(r.Left, r.Top + i * line, r.Left + r.Width * widths[i], r.Top + (i + 1) * line));
        }
    });

    // One block over a view of fixed size (a picture, a button).
    public Skeleton Block(View target, float radius) => Add(target, (p, r) => p.Block(r, radius));

    // A custom placeholder drawn in the target's bounds (dp).
    public Skeleton Draw(View target, Action<SkeletonPainter, SKRect> draw, bool hide = true) => Add(target, draw, hide);

    private Skeleton Add(View target, Action<SkeletonPainter, SKRect> draw, bool hide = true) {
        _shapes.Add((target, draw, hide));
        target.SizeChanged += (_, _) => {
            if (IsShown) {
                InvalidateSurface();
            }
        };
        return this;
    }

    private IEnumerable<View> Targets => _shapes.Where(s => s.Hide && s.Target != null).Select(s => s.Target!).Distinct();

    // Loading starts: hide the content; show the placeholder after ShowDelayMs, or at once.
    public void Begin(bool showAtOnce = false) {
        int version = ++_version;
        _loading = true;
        if (IsShown) {
            return;
        }
        foreach (var view in Targets) {
            view.AbortAnimation("FadeTo");
            view.Opacity = 0;
        }
        if (showAtOnce) {
            Show();
            return;
        }
        // On a cold start the UI thread is busy and the timer runs late, possibly after the content has
        // arrived and its End is queued: one more hop to the end of the queue lets that run first.
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(ShowDelayMs), () => Dispatcher.Dispatch(() => {
            if (version == _version && _loading && !IsShown) {
                Show();
            }
        }));
    }

    // The content is ready: show it, cross-fading from the placeholder if that is up.
    public void End() {
        int version = ++_version;
        _loading = false;
        if (!IsShown) {
            foreach (var view in Targets) {
                view.Opacity = 1;
            }
            return;
        }
        long wait = MinShownMs - (Environment.TickCount64 - _shownAt);
        if (wait <= 0) {
            _ = RevealAsync();
        } else {
            Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(wait), () => {
                if (version == _version) {
                    _ = RevealAsync();
                }
            });
        }
    }

    private void Show() {
        IsShown = true;
        _shownAt = Environment.TickCount64;
        this.AbortAnimation("FadeTo");
        Opacity = 1;
        IsVisible = true;
        Listen(true);
        InvalidateSurface();
        SkeletonAnnouncer.Shown();
    }

    private async Task RevealAsync() {
        IsShown = false;
        SkeletonAnnouncer.Hidden();
        await Task.WhenAll([this.FadeToAsync(0, FadeMs), .. Targets.Select(v => v.FadeToAsync(1, FadeMs))]);
        // Loading again meanwhile (a very fast reload) keeps it.
        if (!IsShown) {
            IsVisible = false;
            Listen(false);
        }
    }

    private void Listen(bool on) {
        if (on == _listening) {
            return;
        }
        _listening = on;
        if (on) {
            SkeletonClock.Listen(_redraw);
        } else {
            SkeletonClock.Unlisten(_redraw);
        }
    }

    protected override void OnPaintSurface(SKPaintSurfaceEventArgs e) {
        base.OnPaintSurface(e);
        var canvas = e.Surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        if (!IsShown || Width <= 0) {
            return;
        }
        canvas.Save();
        canvas.Scale((float)(e.Info.Width / Width));
        var painter = new SkeletonPainter(canvas, SkeletonClock.Opacity);
        var origin = Origin(this);
        foreach (var (target, draw, _) in _shapes) {
            if (target == null || target.Width <= 0 && target.Height <= 0) {
                continue;
            }
            var at = Origin(target);
            float x = (float)(at.X - origin.X), y = (float)(at.Y - origin.Y);
            draw(painter, new SKRect(x, y, x + (float)target.Width, y + (float)target.Height));
        }
        canvas.Restore();
    }

    // A view's position in its page (layout bounds; translations and scrolling are left out).
    private static Point Origin(VisualElement view) {
        double x = 0, y = 0;
        for (Element? e = view; e is VisualElement v && e is not Page; e = e.Parent) {
            x += v.X;
            y += v.Y;
        }
        return new Point(x, y);
    }

    // The system text size, for placeholders that stand in for text not laid out yet.
    public static double FontScale {
        get {
#if ANDROID
            return Android.App.Application.Context.Resources?.Configuration?.FontScale ?? 1;
#elif IOS || MACCATALYST
            return UIKit.UIFontMetrics.DefaultMetrics.GetScaledValue(1);
#else
            return 1;
#endif
        }
    }
}

// Draws the placeholder shapes in the current theme's colours; blocks take the pulse.
public sealed class SkeletonPainter {
    private readonly SKCanvas _canvas;
    private readonly bool _dark;
    private readonly float _pulse;

    public SkeletonPainter(SKCanvas canvas, double pulse) {
        _canvas = canvas;
        _pulse = (float)pulse;
        _dark = Application.Current?.RequestedTheme == AppTheme.Dark;
    }

    private SKColor Color(string key, float alpha = 1) {
        var c = Sheet.Res(key + (_dark ? "Dark" : "Light"));
        return new SKColor((byte)(c.Red * 255), (byte)(c.Green * 255), (byte)(c.Blue * 255), (byte)(c.Alpha * alpha * 255));
    }

    private void Fill(SKRect r, float radius, SKColor color) {
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        _canvas.DrawRoundRect(r, radius, radius, paint);
    }

    // A pulsing block (on a surface or the matcha ground; onPanel on the panel green).
    public void Block(SKRect r, float radius, bool onPanel = false) => Fill(r, radius, Color(onPanel ? "PipEmpty" : "Track", _pulse));

    // A text line: a block about as tall as the letters, centred in the line's height.
    public void Line(SKRect line, bool onPanel = false) {
        float h = MathF.Max(6, MathF.Round(line.Height * 0.55f));
        float top = line.MidY - h / 2;
        Block(new SKRect(line.Left, top, line.Right, top + h), MathF.Min(6, h / 2), onPanel);
    }

    public void Circle(float cx, float cy, float radius) {
        using var paint = new SKPaint { Color = Color("Track", _pulse), IsAntialias = true };
        _canvas.DrawCircle(cx, cy, radius, paint);
    }

    // A card like the real ones: the surface face with a hairline border, on a 3 pt edge.
    public void Card(SKRect r, float radius, float edge = 3) {
        if (edge > 0) {
            var under = r;
            under.Offset(0, edge);
            Fill(under, radius, Color("Hairline"));
        }
        Fill(r, radius, Color("Surface"));
        using var stroke = new SKPaint { Color = Color("Hairline"), IsAntialias = true, IsStroke = true, StrokeWidth = 1 };
        var inner = r;
        inner.Inflate(-0.5f, -0.5f);
        _canvas.DrawRoundRect(inner, radius, radius, stroke);
    }

    // A panel in the counter-panel green (stats, summaries).
    public void Panel(SKRect r, float radius) => Fill(r, radius, Color("CounterPanel"));
}

// Announces "Loading…" once when a skeleton is still up after a second; nothing when the content arrives
// (the content is the announcement).
internal static class SkeletonAnnouncer {
    private const int DelayMs = 1000;
    private static int _visible, _generation;

    public static void Shown() {
        if (_visible++ > 0) {
            return;
        }
        int generation = ++_generation;
        Application.Current?.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(DelayMs), () => {
            if (generation == _generation && _visible > 0) {
                SemanticScreenReader.Default.Announce(AppLanguages.Common_Loading);
            }
        });
    }

    public static void Hidden() {
        if (_visible > 0 && --_visible == 0) {
            _generation++;
        }
    }
}

// One clock for every visible skeleton, so all blocks pulse together: opacity 1 → 0.55 → 1 over 1.2 s.
// Runs only while a skeleton listens; with reduce motion the blocks stay still at full opacity.
public static class SkeletonClock {
    private const double PeriodMs = 1200, Min = 0.55;
    private static readonly HashSet<Action> Listeners = [];
    private static readonly long Start = Environment.TickCount64;
    private static IDispatcherTimer? _timer;

    // The current pulse opacity (1 with reduce motion).
    public static double Opacity { get; private set; } = 1;

    public static void Listen(Action redraw) {
        Listeners.Add(redraw);
        Changed();
    }

    public static void Unlisten(Action redraw) {
        Listeners.Remove(redraw);
        Changed();
    }

    private static void Changed() {
        bool needed = Listeners.Count > 0;
        if (needed && _timer is null) {
            Opacity = 1;
            if (AppSettings.ReduceMotion || Application.Current?.Dispatcher is not { } dispatcher) {
                return;
            }
            _timer = dispatcher.CreateTimer();
            _timer.Interval = TimeSpan.FromMilliseconds(33);
            _timer.Tick += (_, _) => Tick();
            _timer.Start();
        } else if (!needed && _timer is not null) {
            _timer.Stop();
            _timer = null;
            Opacity = 1;
        }
    }

    private static void Tick() {
        double phase = (Environment.TickCount64 - Start) % PeriodMs / PeriodMs;
        Opacity = Min + (1 - Min) * (0.5 + 0.5 * Math.Cos(2 * Math.PI * phase));
        foreach (var redraw in Listeners.ToList()) {
            redraw();
        }
    }
}
