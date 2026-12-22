namespace Hakobu.Widgets;

using System.Text.RegularExpressions;
using Android.App;
using Android.Appwidget;
using Android.Content;
using Android.Content.Res;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Text;
using Android.Widget;
using AndroidX.Core.Content;
using Hakobu.Services;
using Color = Android.Graphics.Color;
using Paint = Android.Graphics.Paint;
using Rect = Android.Graphics.Rect;
using RectF = Android.Graphics.RectF;
using SizeF = Android.Util.SizeF;

// The daily puzzle widget (feature-ideas.md idea 3; design/daily-widgets/widgets: README.md, widget_spec.md,
// mockups/android). One unsolved level a day (Hakobu.Core/DailyPick, Services/DailyPuzzle), its board, and one tap
// target that opens it. In the picker twice, as 2 x 2 (DailyWidget) and 4 x 2 (DailyWideWidget); both are the same
// widget and resize between the sizes (the 4 x 2 layout from MediumWidth).
//
// Built from RemoteViews basics (README decision 9): the surface background (Android 12+: the system's radius; 11 and
// earlier: our own, with a hairline), and bitmaps drawn for the widget's exact size in dp: the small header, the board
// frame (the pack theme's tbg, the board picture from Rendering/BoardPicture at a whole-pixel tile size, the solved
// mark, the chip, the mascot) and the medium text column, in the app's fonts (RemoteViews can't use them). The Play
// and Store pills are rounded rectangles with a glyph and a label. Light and dark: Android 12+ gets both bitmaps and
// switches with the system; earlier versions get the mode of the moment (redrawn at the next update).
// Sizes: Android 12+ gets one layout per size the launcher reports (OPTION_APPWIDGET_SIZES, portrait and landscape),
// drawn for that size; earlier versions get the portrait size (min width × max height).
//
// Redrawn when the app saves a snapshot (Services/WidgetBridge.Save), when a widget is placed or resized, and just
// after midnight (an inexact alarm, WidgetClockReceiver) and when the date, time or time zone changes, from the
// snapshot's day for that date (WidgetModel.For): no app code needs to run for the day change.
// Fixed Java names: placed widgets are stored by class name.

[BroadcastReceiver(Name = "com.supudo.net.apps.Hakobu.widgets.DailyWidget", Label = "@string/widget_picker_name", Exported = true)]
[IntentFilter([AppWidgetManager.ActionAppwidgetUpdate])]
[MetaData(AppWidgetManager.MetaDataAppwidgetProvider, Resource = "@xml/widget_daily_info")]
public class DailyWidget : AppWidgetProvider {
    public override void OnUpdate(Context? context, AppWidgetManager? manager, int[]? ids) =>
        DailyWidgets.UpdateLater(GoAsync(), context, manager, ids);

    public override void OnAppWidgetOptionsChanged(Context? context, AppWidgetManager? manager, int id, Bundle? options) =>
        DailyWidgets.UpdateLater(GoAsync(), context, manager, [id]);
}

[BroadcastReceiver(Name = "com.supudo.net.apps.Hakobu.widgets.DailyWideWidget", Label = "@string/widget_picker_name", Exported = true)]
[IntentFilter([AppWidgetManager.ActionAppwidgetUpdate])]
[MetaData(AppWidgetManager.MetaDataAppwidgetProvider, Resource = "@xml/widget_daily_wide_info")]
public class DailyWideWidget : AppWidgetProvider {
    public override void OnUpdate(Context? context, AppWidgetManager? manager, int[]? ids) =>
        DailyWidgets.UpdateLater(GoAsync(), context, manager, ids);

    public override void OnAppWidgetOptionsChanged(Context? context, AppWidgetManager? manager, int id, Bundle? options) =>
        DailyWidgets.UpdateLater(GoAsync(), context, manager, [id]);
}

// Just after midnight (the alarm DailyWidgets.ScheduleMidnight sets) and when the phone's date, time or time zone
// changes: redraw from the snapshot's new day and set the next alarm.
[BroadcastReceiver(Name = "com.supudo.net.apps.Hakobu.widgets.WidgetClockReceiver", Exported = true)]
[IntentFilter([Intent.ActionTimeChanged, Intent.ActionTimezoneChanged, Intent.ActionDateChanged])]
public class WidgetClockReceiver : BroadcastReceiver {
    public override void OnReceive(Context? context, Intent? intent) {
        if (context is null) {
            return;
        }
        var pending = GoAsync();
        Task.Run(() => {
            try {
                DailyWidgets.UpdateAll(context);
            } finally {
                pending?.Finish();
            }
        });
    }
}

public static class DailyWidgets {
    // The 4 x 2 layout from this width (dp); the design tests the small one up to 178 and the medium from 296.
    private const float MediumWidth = 230;
    // The medium text column's least width (dp): "Next puzzle tomorrow" at 13 fits.
    private const float MinColumn = 140;
    private const string MidnightAction = "com.supudo.net.apps.Hakobu.widgets.MIDNIGHT";
    private const string PictureFolder = "widget";

    private static readonly Lock Gate = new();

    // Every placed widget, both sizes. Off the main thread (drawing the boards takes a moment).
    public static void UpdateAll(Context context) {
        if (AppWidgetManager.GetInstance(context) is not { } manager) {
            return;
        }
        int[] ids = [.. IdsOf<DailyWidget>(context, manager), .. IdsOf<DailyWideWidget>(context, manager)];
        Update(context, manager, ids);
    }

    // From a receiver: the work goes off the main thread, and the receiver stays alive until it is done.
    public static void UpdateLater(BroadcastReceiver.PendingResult? pending, Context? context, AppWidgetManager? manager, int[]? ids) {
        if (context is null || manager is null) {
            pending?.Finish();
            return;
        }
        Task.Run(() => {
            try {
                Update(context, manager, ids);
            } finally {
                pending?.Finish();
            }
        });
    }

    private static void Update(Context context, AppWidgetManager manager, int[]? ids) {
        try {
            lock (Gate) {
                var snapshot = WidgetBridge.Load();
                var model = WidgetModel.For(snapshot, DateTime.Now);
                var painter = new Painter(context);
                foreach (int id in ids ?? []) {
                    manager.UpdateAppWidget(id, Views(context, manager, id, model, painter));
                }
                painter.RemoveUnusedPictures(snapshot);
            }
            ScheduleMidnight(context);
        } catch (Exception e) {
            // A widget is an extra: never crash the receiver or the app.
            Android.Util.Log.Warn("Hakobu", $"Widget not drawn: {e}");
        }
    }

    private static RemoteViews Views(Context context, AppWidgetManager manager, int id, WidgetModel model, Painter painter) {
        var options = manager.GetAppWidgetOptions(id);
        if (OperatingSystem.IsAndroidVersionAtLeast(31)) {
            var sizes = Sizes(options);
            if (sizes.Count > 0) {
                var map = new Dictionary<SizeF, RemoteViews>();
                foreach (var size in sizes) {
                    map[size] = Make(context, model, painter, size.Width, size.Height);
                }
                return new RemoteViews(map);
            }
        }
        // Before Android 12 (or no sizes reported): the portrait size.
        float width = options?.GetInt(AppWidgetManager.OptionAppwidgetMinWidth) ?? 0;
        float height = options?.GetInt(AppWidgetManager.OptionAppwidgetMaxHeight) ?? 0;
        if (width < 40 || height < 40) {
            (width, height) = (155, 155);
        }
        return Make(context, model, painter, width, height);
    }

    // The sizes the launcher can show the widget at (dp), without repeats.
    private static List<SizeF> Sizes(Bundle? options) {
        var found = new List<SizeF>();
        if (options == null || !OperatingSystem.IsAndroidVersionAtLeast(31)) {
            return found;
        }
        System.Collections.IList? list = OperatingSystem.IsAndroidVersionAtLeast(33)
            ? options.GetParcelableArrayList(AppWidgetManager.OptionAppwidgetSizes, Java.Lang.Class.FromType(typeof(SizeF)))
            : OldSizes(options);
        foreach (var item in list ?? Array.Empty<object>()) {
            if (item is SizeF size && size.Width >= 40 && size.Height >= 40
                && !found.Any(s => Math.Abs(s.Width - size.Width) < .5f && Math.Abs(s.Height - size.Height) < .5f)) {
                found.Add(size);
            }
        }
        return found;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("android31.0")]
    [System.Runtime.Versioning.ObsoletedOSPlatform("android33.0")]
    private static System.Collections.IList? OldSizes(Bundle options) => options.GetParcelableArrayList(AppWidgetManager.OptionAppwidgetSizes);

    private static RemoteViews Make(Context context, WidgetModel model, Painter painter, float width, float height) {
        var views = width >= MediumWidth ? Medium(context, model, painter, width, height) : Small(context, model, painter, width, height);
        views.SetContentDescription(Android.Resource.Id.Background, Label(context, model));
        views.SetOnClickPendingIntent(Android.Resource.Id.Background, Link(context, model.Link));
        return views;
    }

    // ---- 2 x 2 ----

    private static RemoteViews Small(Context context, WidgetModel model, Painter painter, float width, float height) {
        var views = new RemoteViews(context.PackageName, Resource.Layout.widget_daily_small);
        float inner = width - 24;
        float frameHeight = height - 24 - 18 - 8;
        painter.Set(views, Resource.Id.widget_header, night => painter.SmallHeader(model, inner, night));
        painter.Set(views, Resource.Id.widget_frame, night => painter.Frame(model, inner, frameHeight, small: true, night));
        return views;
    }

    // ---- 4 x 2 ----

    private static RemoteViews Medium(Context context, WidgetModel model, Painter painter, float width, float height) {
        var views = new RemoteViews(context.PackageName, Resource.Layout.widget_daily_medium);
        // The frame is square at full height (widget_spec.md), but never so wide that the text column gets narrower
        // than MinColumn: launchers with tall cells (Samsung: 373 × 260 dp) get a frame taller than wide instead.
        float side = height - 24;
        float frameWidth = Math.Max(Math.Min(side, width - 24 - 14 - MinColumn), side * .6f);
        float column = width - 24 - frameWidth - 14;
        bool play = model.State == WidgetState.Today;
        bool store = model.State == WidgetState.AllSolved;
        float columnHeight = side - (play || store ? 34 + 10 : 0);
        painter.Set(views, Resource.Id.widget_frame, night => painter.Frame(model, frameWidth, side, small: false, night));
        painter.Set(views, Resource.Id.widget_column, night => painter.Column(model, column, columnHeight, night));
        views.SetViewVisibility(Resource.Id.widget_play, play ? Android.Views.ViewStates.Visible : Android.Views.ViewStates.Gone);
        views.SetViewVisibility(Resource.Id.widget_store, store ? Android.Views.ViewStates.Visible : Android.Views.ViewStates.Gone);
        if (play) {
            views.SetImageViewBitmap(Resource.Id.widget_play_label, painter.PillLabel(context.GetString(Resource.String.widget_play), null, false));
        }
        if (store) {
            painter.Set(views, Resource.Id.widget_store_label,
                night => painter.PillLabel(context.GetString(Resource.String.widget_store), Resource.Color.widget_btn_icon, night));
        }
        return views;
    }

#if DEBUG
    // Settings › About "Widget: add to home screen" (Debug only): the launcher's own add-widget card.
    public static Task RequestPinAsync(bool wide) {
        var context = Android.App.Application.Context;
        if (OperatingSystem.IsAndroidVersionAtLeast(26) && AppWidgetManager.GetInstance(context) is { IsRequestPinAppWidgetSupported: true } manager) {
            var provider = new ComponentName(context, Java.Lang.Class.FromType(wide ? typeof(DailyWideWidget) : typeof(DailyWidget)));
            manager.RequestPinAppWidget(provider, null, null);
        }
        return Task.CompletedTask;
    }
#endif

    // ---- Label, link, alarm ----

    // One screen reader label per widget (the design's widget_a11y_* strings).
    private static string Label(Context context, WidgetModel model) {
        var day = model.Level;
        return model.State switch {
            WidgetState.Today when day is { Title.Length: > 0 } => Format(context, Resource.String.widget_a11y_today, day.PackName, day.Number, day.Title),
            WidgetState.Today => Format(context, Resource.String.widget_a11y_today_untitled, day!.PackName, day.Number),
            WidgetState.Solved => Format(context, Resource.String.widget_a11y_solved, day!.PackName, day.Number, day.Stars),
            WidgetState.AllSolved => context.GetString(Resource.String.widget_a11y_all_solved),
            WidgetState.AllOwned => context.GetString(Resource.String.widget_a11y_all_owned),
            _ => context.GetString(Resource.String.widget_a11y_first_run),
        };
    }

    // A string resource with %1$s / %2$d arguments.
    private static string Format(Context context, int id, params object[] args) =>
        context.GetString(id, [.. args.Select(a => a is int n ? (Java.Lang.Object)Java.Lang.Integer.ValueOf(n) : new Java.Lang.String(a.ToString() ?? ""))]);

    // hakobu://… into MainActivity (MainActivity.OpenLink, Navigation/DeepLinks). Intents with different links are
    // different PendingIntents, so one request code is enough.
    private static PendingIntent Link(Context context, string link) {
        var intent = new Intent(Intent.ActionView, Android.Net.Uri.Parse(link)!, context, typeof(MainActivity));
        intent.SetFlags(ActivityFlags.NewTask | ActivityFlags.SingleTop);
        return PendingIntent.GetActivity(context, 7100, intent, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable)!;
    }

    private static int[] IdsOf<T>(Context context, AppWidgetManager manager) =>
        manager.GetAppWidgetIds(new ComponentName(context, Java.Lang.Class.FromType(typeof(T)))) ?? [];

    // One inexact (10-minute window), non-waking alarm a minute after midnight: a sleeping phone gets it when it wakes,
    // which is when the home screen can be seen anyway. No exact-alarm permission. Only while a widget is placed.
    private static void ScheduleMidnight(Context context) {
        if (context.GetSystemService(Context.AlarmService) is not AlarmManager alarms || AppWidgetManager.GetInstance(context) is not { } manager) {
            return;
        }
        var intent = new Intent(context, typeof(WidgetClockReceiver)).SetAction(MidnightAction);
        var pending = PendingIntent.GetBroadcast(context, 7101, intent, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable)!;
        if (IdsOf<DailyWidget>(context, manager).Length + IdsOf<DailyWideWidget>(context, manager).Length == 0) {
            alarms.Cancel(pending);
            return;
        }
        long at = new DateTimeOffset(DateTime.Today.AddDays(1).AddMinutes(1)).ToUnixTimeMilliseconds();
        alarms.SetWindow(AlarmType.Rtc, at, (long)TimeSpan.FromMinutes(10).TotalMilliseconds, pending);
    }

    // ---- Drawing ----

    // Draws the widget's bitmaps at the screen's density, for light (night false) and dark (night true).
    private sealed class Painter(Context context) {
        private static Typeface? _rounded, _regular, _bold;
        private static readonly Regex PictureFile = new(@"^(?<base>.+)_\d+x\d+c?_(light|dark)\.png$");

        private readonly float _density = context.Resources?.DisplayMetrics?.Density ?? 2;
        private readonly int _dpi = (int)(context.Resources?.DisplayMetrics?.DensityDpi ?? Android.Util.DisplayMetricsDensity.Xhigh);
        private Context? _light, _night;

        private Typeface Rounded => _rounded ??= Font("MPLUSRounded1c-ExtraBold.ttf", TypefaceStyle.Bold);
        private Typeface Regular => _regular ??= Font("AtkinsonHyperlegible-Regular.ttf", TypefaceStyle.Normal);
        private Typeface Bold => _bold ??= Font("AtkinsonHyperlegible-Bold.ttf", TypefaceStyle.Bold);

        private Typeface Font(string asset, TypefaceStyle fallback) {
            try {
                return Typeface.CreateFromAsset(context.Assets, asset)!;
            } catch (Java.Lang.RuntimeException) {
                return Typeface.Create(Typeface.Default, fallback)!;
            }
        }

        private int Px(float dp) => (int)Math.Round(dp * _density);

        // Both bitmaps on Android 12+ (the system switches with its dark theme); the one of the moment before.
        public void Set(RemoteViews views, int id, Func<bool, Bitmap> draw) {
            if (OperatingSystem.IsAndroidVersionAtLeast(31)) {
                views.SetIcon(id, "setImageIcon", Icon.CreateWithBitmap(draw(false)), Icon.CreateWithBitmap(draw(true)));
            } else {
                views.SetImageViewBitmap(id, draw(IsNight));
            }
        }

        private bool IsNight =>
            ((context.Resources?.Configuration?.UiMode ?? UiMode.NightNo) & UiMode.NightMask) == UiMode.NightYes;

        private Context Themed(bool night) {
            if ((night ? _night : _light) is { } done) {
                return done;
            }
            var config = new Configuration(context.Resources!.Configuration);
            config.UiMode = (config.UiMode & ~UiMode.NightMask) | (night ? UiMode.NightYes : UiMode.NightNo);
            var themed = context.CreateConfigurationContext(config)!;
            if (night) {
                _night = themed;
            } else {
                _light = themed;
            }
            return themed;
        }

        private Color Colour(int id, bool night) => new(ContextCompat.GetColor(Themed(night), id));

        private Bitmap NewBitmap(float widthDp, float heightDp, out Canvas canvas) {
            var bitmap = Bitmap.CreateBitmap(Math.Max(1, Px(widthDp)), Math.Max(1, Px(heightDp)), Bitmap.Config.Argb8888!)!;
            bitmap.Density = _dpi;
            canvas = new Canvas(bitmap);
            return bitmap;
        }

        private TextPaint Brush(Typeface face, float sizeDp, Color colour) =>
            new(PaintFlags.AntiAlias) { TextSize = sizeDp * _density, Color = colour, };

        // One line of text in a line box (top and height in dp), cut with "…" to maxWidth dp; returns its width in dp.
        private float Text(Canvas canvas, string text, Typeface face, float sizeDp, float lineDp, Color colour, float x, float top,
            float maxWidth, Paint.Align? align = null) {
            using var paint = Brush(face, sizeDp, colour);
            paint.SetTypeface(face);
            paint.TextAlign = align ?? Paint.Align.Left;
            string line = TextUtils.Ellipsize(text, paint, Math.Max(0, maxWidth) * _density, TextUtils.TruncateAt.End!)?.ToString() ?? "";
            var metrics = paint.GetFontMetrics()!;
            float baseline = (top + lineDp / 2) * _density - (metrics.Ascent + metrics.Descent) / 2;
            canvas.DrawText(line, x * _density, baseline, paint);
            return paint.MeasureText(line) / _density;
        }

        private float Measure(string text, Typeface face, float sizeDp) {
            using var paint = Brush(face, sizeDp, Color.White);
            paint.SetTypeface(face);
            return paint.MeasureText(text) / _density;
        }

        // Greedy word wrap into at most maxLines lines of maxWidth dp; the last one ends with "…" when text is left.
        private List<string> Wrap(string text, Typeface face, float sizeDp, float maxWidth, int maxLines) {
            var lines = new List<string>();
            var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            string line = "";
            int i = 0;
            for (; i < words.Length; i++) {
                string next = line.Length == 0 ? words[i] : line + " " + words[i];
                if (line.Length > 0 && Measure(next, face, sizeDp) > maxWidth) {
                    lines.Add(line);
                    line = words[i];
                    if (lines.Count == maxLines - 1) {
                        // The rest goes on the last line, cut by Text's ellipsis.
                        line = string.Join(' ', words[i..]);
                        i = words.Length;
                        break;
                    }
                } else {
                    line = next;
                }
            }
            if (line.Length > 0) {
                lines.Add(line);
            }
            return lines.Take(maxLines).ToList();
        }

        // A picture resource (drawable-[night-]xxxhdpi/widget_*.png), drawn into rect (dp), optionally tinted.
        private void Picture(Canvas canvas, int id, bool night, RectF rect, Color? tint = null) {
            var options = new BitmapFactory.Options { InScaled = false };
            using var bitmap = BitmapFactory.DecodeResource(Themed(night).Resources, id, options);
            if (bitmap == null) {
                return;
            }
            using var paint = new Paint(PaintFlags.AntiAlias | PaintFlags.FilterBitmap);
            if (tint is { } colour) {
                paint.SetColorFilter(new PorterDuffColorFilter(colour, PorterDuff.Mode.SrcIn!));
            }
            canvas.DrawBitmap(bitmap, null, new RectF(rect.Left * _density, rect.Top * _density, rect.Right * _density, rect.Bottom * _density), paint);
        }

        // ---- The small header: "Daily", and the pack and level number or the two stars ----

        public Bitmap SmallHeader(WidgetModel model, float width, bool night) {
            var bitmap = NewBitmap(width, 18, out var canvas);
            using (canvas) {
                var text = Colour(Resource.Color.widget_text, night);
                float daily = Text(canvas, context.GetString(Resource.String.widget_daily), Rounded, 15, 18, text, 0, 0, width * .6f);
                var day = model.Level;
                if (model.State == WidgetState.Today && day != null) {
                    string number = day.Number.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    float numberWidth = Text(canvas, number, Rounded, 13, 18, text, width, 0, width, Paint.Align.Right);
                    float room = width - daily - 8 - numberWidth - 4;
                    Text(canvas, day.PackName, Bold, 12, 18, Colour(Resource.Color.widget_muted, night), width - numberWidth - 4, 0, room, Paint.Align.Right);
                } else if (model.State == WidgetState.Solved && day != null) {
                    Stars(canvas, day.Stars, night, width - 15 - 3 - 15, 1.5f, 15, 3);
                }
            }
            return bitmap;
        }

        private void Stars(Canvas canvas, int stars, bool night, float x, float y, float size, float gap) {
            for (int i = 0; i < 2; i++) {
                Picture(canvas, i < stars ? Resource.Drawable.widget_star_on : Resource.Drawable.widget_star_off, night,
                    new RectF(x + i * (size + gap), y, x + i * (size + gap) + size, y + size));
            }
        }

        // ---- The board frame ----

        public Bitmap Frame(WidgetModel model, float width, float height, bool small, bool night) {
            var bitmap = NewBitmap(width, height, out var canvas);
            using (canvas) {
                var day = model.Level;
                Color fill = model.State switch {
                    WidgetState.Today or WidgetState.Solved when day != null => ParseColour(night ? day.FrameDark : day.FrameLight, night),
                    WidgetState.FirstRun => Colour(Resource.Color.widget_first_frame, night),
                    _ => Colour(Resource.Color.widget_surface2, night),
                };
                float radius = InnerRadius;
                using (var paint = new Paint(PaintFlags.AntiAlias) { Color = fill }) {
                    canvas.DrawRoundRect(new RectF(0, 0, bitmap.Width, bitmap.Height), radius * _density, radius * _density, paint);
                }
                switch (model.State) {
                    case WidgetState.Today:
                    case WidgetState.Solved:
                        bool solved = model.State == WidgetState.Solved;
                        Board(canvas, day!, bitmap.Width, bitmap.Height, solved && small, night);
                        if (solved) {
                            float mark = small ? 26 : 30;
                            Picture(canvas, Resource.Drawable.widget_solved_mark, night, new RectF(width - 6 - mark, 6, width - 6, 6 + mark));
                            if (small) {
                                string next = context.GetString(width < 125 ? Resource.String.widget_next_tomorrow_short : Resource.String.widget_next_tomorrow);
                                Chip(canvas, next, width, height, radius, night, play: false);
                            }
                        }
                        break;
                    case WidgetState.AllSolved:
                    case WidgetState.AllOwned:
                        Resting(canvas, model.State, width, height, small, night);
                        break;
                    default:
                        FirstRun(canvas, width, height, small, radius, night);
                        break;
                }
            }
            return bitmap;
        }

        private static Color ParseColour(string hex, bool night) {
            try {
                return Color.ParseColor(hex);
            } catch (Java.Lang.IllegalArgumentException) {
                return night ? Color.ParseColor("#121713") : Color.ParseColor("#CCD5BA");
            }
        }

        // The frame's corner: the system's inner widget radius on Android 12+, 12 dp before (values-v31/widget_dimens).
        private float InnerRadius => (context.Resources?.GetDimension(Resource.Dimension.widget_inner_radius) ?? 12 * _density) / _density;

        // The board picture (Rendering/BoardPicture), kept in the files folder per size and mode.
        private void Board(Canvas canvas, WidgetDay day, int width, int height, bool chip, bool night) {
            string folder = System.IO.Path.Combine(context.FilesDir!.AbsolutePath, PictureFolder);
            Directory.CreateDirectory(folder);
            string path = System.IO.Path.Combine(folder, $"{day.Picture}_{width}x{height}{(chip ? "c" : "")}_{(night ? "dark" : "light")}.png");
            if (!File.Exists(path)) {
                var png = BoardPicture.Png(PackCatalog.Get(day.Pack).File, day.Number - 1, day.Theme, night, day.Solved, width, height,
                    _density, chip ? 22 : 0);
                if (png == null) {
                    return;
                }
                File.WriteAllBytes(path, png);
            }
            using var board = BitmapFactory.DecodeFile(path);
            if (board != null) {
                using var paint = new Paint(PaintFlags.FilterBitmap);
                canvas.DrawBitmap(board, 0, 0, paint);
            }
        }

        // The chip at the frame's bottom: inset 4, 20 high, surface at 92 %, Atkinson 11 (with a play glyph for "Open Hakobu").
        private void Chip(Canvas canvas, string text, float width, float height, float frameRadius, bool night, bool play) {
            var rect = new RectF(4, height - 24, width - 4, height - 4);
            float radius = Math.Max(frameRadius - 6, 4);
            using (var paint = new Paint(PaintFlags.AntiAlias) { Color = Colour(Resource.Color.widget_chip, night) }) {
                canvas.DrawRoundRect(new RectF(rect.Left * _density, rect.Top * _density, rect.Right * _density, rect.Bottom * _density),
                    radius * _density, radius * _density, paint);
            }
            var colour = Colour(Resource.Color.widget_text, night);
            float glyph = play ? 9 + 4 : 0;
            float textWidth = Math.Min(Measure(text, Regular, 11), rect.Width() - 8 - glyph);
            float left = rect.CenterX() - (glyph + textWidth) / 2;
            if (play) {
                Picture(canvas, Resource.Drawable.widget_play_glyph, night, new RectF(left, rect.CenterY() - 4.5f, left + 9, rect.CenterY() + 4.5f), colour);
            }
            Text(canvas, text, Regular, 11, 20, colour, left + glyph, rect.Top, textWidth + 1);
        }

        // Every level solved: the resting mascot on surface2; the small size adds "Every level solved" and a hint.
        private void Resting(Canvas canvas, WidgetState state, float width, float height, bool small, bool night) {
            if (!small) {
                float w = Math.Min(64 * Math.Min(width, height) / 131 * 1.15f, width - 16), h = w * 72 / 64;
                Picture(canvas, Resource.Drawable.widget_mascot_rest, night, new RectF((width - w) / 2, (height - h) / 2, (width + w) / 2, (height + h) / 2));
                return;
            }
            float block = 56 + 6 + 15 + 2 + 14;
            float top = Math.Max(4, (height - block) / 2);
            Picture(canvas, Resource.Drawable.widget_mascot_rest, night, new RectF(width / 2 - 25, top, width / 2 + 25, top + 56));
            Text(canvas, context.GetString(Resource.String.widget_all_solved), Bold, 12, 15, Colour(Resource.Color.widget_text, night),
                width / 2, top + 62, width - 12, Paint.Align.Center);
            string hint = context.GetString(state == WidgetState.AllOwned ? Resource.String.widget_well_done : Resource.String.widget_more_short);
            Text(canvas, hint, Regular, 11, 14, Colour(Resource.Color.widget_muted, night), width / 2, top + 79, width - 12, Paint.Align.Center);
        }

        // First run: the mascot pushing a crate on matcha; the small size adds the "▶ Open Hakobu" chip.
        private void FirstRun(Canvas canvas, float width, float height, bool small, float radius, bool night) {
            float room = small ? height - 24 : height;
            float w = Math.Min(small ? 96 : 128, width - 16), h = w * 58 / 96;
            if (h > room - 8) {
                h = room - 8;
                w = h * 96 / 58;
            }
            float top = (room - h) / 2;
            Picture(canvas, Resource.Drawable.widget_mascot_push, night, new RectF((width - w) / 2, top, (width + w) / 2, top + h));
            if (small) {
                Chip(canvas, context.GetString(Resource.String.widget_open), width, height, radius, night, play: true);
            }
        }

        // ---- The medium text column ----

        public Bitmap Column(WidgetModel model, float width, float height, bool night) {
            var bitmap = NewBitmap(width, height, out var canvas);
            using (canvas) {
                var text = Colour(Resource.Color.widget_text, night);
                var muted = Colour(Resource.Color.widget_muted, night);
                Text(canvas, context.GetString(Resource.String.widget_daily), Rounded, 15, 18, text, 0, 0, width);
                var day = model.Level;
                if ((model.State is WidgetState.Today or WidgetState.Solved) && day != null) {
                    Text(canvas, day.PackName, Bold, 13, 17, muted, 0, 18, width);
                    // From the bottom up: (stars + "Solved", "Next puzzle tomorrow"), the title, "Level 12"
                    float y = height;
                    if (model.State == WidgetState.Solved) {
                        y -= 17;
                        Text(canvas, context.GetString(Resource.String.widget_next_tomorrow), Regular, 13, 17, muted, 0, y, width);
                        y -= 18;
                        Stars(canvas, day.Stars, night, 0, y, 18, 3);
                        Text(canvas, context.GetString(Resource.String.widget_solved), Bold, 13, 18, text, 18 + 3 + 18 + 6, y, width - 45);
                        y -= 8;
                    }
                    if (day.Title.Length > 0) {
                        y -= 18;
                        Text(canvas, day.Title, Regular, 14, 18, text, 0, y, width);
                    }
                    y -= 24;
                    Text(canvas, Format(context, Resource.String.widget_level, day.Number), Rounded, 20, 24, text, 0, Math.Max(35, y), width);
                    return bitmap;
                }
                var (title, titleSize, titleLine, body) = model.State switch {
                    WidgetState.AllSolved => (Resource.String.widget_all_solved, 17f, 21f, Resource.String.widget_more_long),
                    WidgetState.AllOwned => (Resource.String.widget_well_done, 20f, 24f, Resource.String.widget_well_done_body),
                    _ => (Resource.String.widget_open, 20f, 24f, Resource.String.widget_first_body),
                };
                // Title up to 2 lines (17/21) or 1 (20/24), body up to 2; fewer lines when the column is short.
                var titleLines = Wrap(context.GetString(title), Rounded, titleSize, width, titleSize < 20 ? 2 : 1);
                var bodyLines = Wrap(context.GetString(body), Regular, 13, width, 2);
                float room = height - 18 - 4;
                while (titleLines.Count * titleLine + bodyLines.Count * 17 > room && (bodyLines.Count > 1 || titleLines.Count > 1)) {
                    if (bodyLines.Count > 1) {
                        bodyLines = Wrap(context.GetString(body), Regular, 13, width, 1);
                    } else {
                        titleLines = Wrap(context.GetString(title), Rounded, titleSize, width, 1);
                    }
                }
                float top = height - titleLines.Count * titleLine - bodyLines.Count * 17;
                foreach (var line in titleLines) {
                    Text(canvas, line, Rounded, titleSize, titleLine, text, 0, top, width);
                    top += titleLine;
                }
                foreach (var line in bodyLines) {
                    Text(canvas, line, Regular, 13, 17, muted, 0, top, width);
                    top += 17;
                }
            }
            return bitmap;
        }

        // A pill's label, M PLUS Rounded 800 15: white (Play), or a colour resource per mode (Store).
        public Bitmap PillLabel(string text, int? colour, bool night) {
            float width = Math.Min(Measure(text, Rounded, 15) + 1, 160);
            var bitmap = NewBitmap(width, 18, out var canvas);
            using (canvas) {
                Text(canvas, text, Rounded, 15, 18, colour is { } id ? Colour(id, night) : Color.White, 0, 0, width);
            }
            return bitmap;
        }

        // Board pictures that no day of the snapshot uses any more.
        public void RemoveUnusedPictures(WidgetSnapshot? snapshot) {
            string folder = System.IO.Path.Combine(context.FilesDir!.AbsolutePath, PictureFolder);
            if (!Directory.Exists(folder)) {
                return;
            }
            var used = (snapshot?.Days ?? []).Select(d => d.Picture).Where(p => p.Length > 0).ToHashSet(StringComparer.Ordinal);
            foreach (string path in Directory.GetFiles(folder, "*.png")) {
                var match = PictureFile.Match(System.IO.Path.GetFileName(path));
                if (!match.Success || !used.Contains(match.Groups["base"].Value)) {
                    File.Delete(path);
                }
            }
        }
    }
}
