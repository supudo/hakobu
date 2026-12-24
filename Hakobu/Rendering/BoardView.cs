namespace Hakobu.Rendering;

using System.Diagnostics;
using Hakobu.Animation;
using Hakobu.Core;
using Hakobu.Theming;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

// The puzzle board, drawn with SkiaSharp in one canvas. Floor, goals and walls are drawn once into a cached
// picture; boxes and the mascot are drawn on top each frame while an animation runs. Tile art comes from the
// handoff SVGs, rasterised once per tile size. The view only shows the game: the page owns the
// GameState and tells the view what each step did.
public sealed class BoardView : SKCanvasView {
    // ---- Input events (the page decides what they mean) ----
    // A swipe passed the 20 px threshold in this direction.
    public event Action<Dir>? Swiped;
    // The finger is still down after a swipe, past the hold delay: the page may add one more step.
    public event Action<Dir>? SwipeHeld;
    // A tap (no swipe) on a board tile.
    public event Action<Pos>? TileTapped;

    // ---- Settings the page sets ----
    public bool SwipeEnabled { get; set; } = true;
    public bool ReduceMotion { get; set; }
    public PackTheme Theme { get; set; } = PackThemes.Matcha;
    // Maximum tile size in device-independent units (48 on a phone, 84 on a tablet).
    public double MaxTile { get; set; } = 48;
    // Room kept around the board, in device-independent units (none for a thumbnail).
    public Thickness Inset { get; set; } = new(16, 8);

    // ---- Overlays the page sets ----
    public int? SelectedBox { get => _selectedBox; set { _selectedBox = value; Redraw(); } }
    public PushHint? Hint { get; private set; }
    private IReadOnlyList<Pos> _hintDots = [];
    public IReadOnlySet<int> StuckBoxes { get => _stuck; set { _stuck = value; Redraw(); } }
    // Reverse mode, tap to pull: the squares the selected box can be pulled to.
    public IReadOnlyCollection<Pos> PullDots { get => _pullDots; set { _pullDots = value; Redraw(); } }
    private IReadOnlyCollection<Pos> _pullDots = [];

    private GameState? _game;
    private int? _selectedBox;
    private IReadOnlySet<int> _stuck = new HashSet<int>();

    // ---- Layout, in pixels ----
    private float _tile;          // tile size in px
    private float _ox, _oy;       // board origin in px
    private float _density = 1;
    private SKSize _lastSize;
    private bool _lastDark;
    private string _lastThemeId = "";
    private SKPicture? _staticLayer;
    private readonly Dictionary<string, SKImage> _images = [];

    // ---- Clock and frame timer ----
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private double Now => _clock.Elapsed.TotalMilliseconds;
    private IDispatcherTimer? _timer;
    private bool _paused;

    // ---- Player visual state ----
    private enum PlayerMode { None, Walk, Push, Pull, Undo, Blocked, Fade }
    private PlayerMode _pMode;
    private Pos _pFrom, _pTo;
    private double _pStart, _pDur;
    private Dir _facing = Dir.Down;
    private double _solvedAt = -1;
    private double _idleEpoch;
    private Dir _nudge = Dir.Down;   // a blocked step's direction (a blocked pull nudges away from the box it faces)

    // ---- Reverse mode: the grab and the start square ----
    private int _grabbed = -1;
    private double _grabStart = -1;
    private int _grabOutBox = -1;
    private double _grabOutStart = -1;
    private enum StartLook { Quiet, Ready, Blocked }
    private StartLook _startLook, _startPrev;
    private double _startChange = -1;

    // ---- Box visual state ----
    private sealed class BoxVisual {
        public Pos From, To;
        public double MoveStart = -1, MoveDur;
        public Easing MoveEase = HakobuEasing.BoxTravel;
        public bool Fade;
        public double SettleStart = -1, PressStart = -1, RingStart = -1, GoalFadeStart = -1, GlowStart = -1;
        public bool OnGoal;
        public bool GoalFadeIn;
        public double GoalFadeDur = HakobuDurations.BoxOnGoal;
    }
    private BoxVisual[] _boxes = [];

    // ---- Cues ----
    private Pos _cuePos;
    private double _cueStart = -1;
    private double _cueDur;

    // ---- Touch ----
    private long _touchId = -1;
    private SKPoint _touchStart, _anchor;
    private bool _swiped;
    private Dir _swipeDir;
    private double _swipeAt;

    public BoardView() {
        EnableTouchEvents = true;
        IgnorePixelScaling = false;
        AutomationProperties.SetIsInAccessibleTree(this, true);
        _idleEpoch = Now;
    }

    // =====================================================================
    // Public API
    // =====================================================================

    // Shows a new game state, without animation (level loaded or restarted).
    public void Load(GameState game) {
        _game = game;
        _staticLayer?.Dispose();
        _staticLayer = null;
        _tile = 0;   // a new level has its own size: Layout fits it again
        Sync();
    }

    // Snaps every visual to the game state and stops all animations.
    public void Sync() {
        if (_game == null) {
            return;
        }

        _pMode = PlayerMode.None;
        _pFrom = _pTo = _game.Player;
        _facing = _game.Facing;
        _solvedAt = -1;
        _cueStart = -1;
        _selectedBox = null;
        Hint = null;
        _hintDots = [];
        _boxes = _game.Boxes.Select(b => new BoxVisual { From = b, To = b, OnGoal = _game.Level.IsGoal(b) }).ToArray();
        _stuck = new HashSet<int>();
        _pullDots = [];
        _grabbed = _game.Grabbed;
        _grabStart = _grabOutStart = -1;
        _grabOutBox = -1;
        _startLook = _startPrev = LookOfStart();
        _startChange = -1;
        Redraw();
    }

    // Reverse mode: shows the game's grab (the outline fades in, or out when let go).
    public void UpdateGrab() {
        if (_game == null) {
            return;
        }
        int g = _game.Grabbed;
        if (g == _grabbed) {
            return;
        }
        double now = Now;
        if (_grabbed >= 0 && !ReduceMotion) {
            _grabOutBox = _grabbed;
            _grabOutStart = now;
        }
        _grabbed = g;
        _grabStart = now;
        if (g >= 0) {
            _facing = _game.Facing;
            _idleEpoch = now;
        }
        Redraw();
    }

    private StartLook LookOfStart() =>
        _game is not { IsReverse: true } || !_game.AllBoxesHome ? StartLook.Quiet
        : _game.ReturnReachable ? StartLook.Ready : StartLook.Blocked;

    public void SetHint(PushHint? hint, IReadOnlyList<Dir>? walk) {
        Hint = hint;
        var dots = new List<Pos>();
        if (hint != null && walk != null && _game != null) {
            var p = _game.Player;
            foreach (var d in walk) { p = p.Step(d); dots.Add(p); }
        }
        _hintDots = dots;
        Redraw();
    }

    // Starts the animation for one step and returns when the step's main motion is done, so the
    // next queued step can start. Settles, rings and colour changes keep playing on their own.
    public Task AnimateAsync(MoveResult r) {
        if (_game == null) {
            return Task.CompletedTask;
        }

        double now = Now;
        _facing = _game.IsReverse ? _game.Facing : r.Dir;
        _nudge = r.Dir;
        _idleEpoch = now;
        Hint = null;
        _hintDots = [];
        UpdateGrab();

        if (r.Kind == MoveKind.Restore) {
            Sync();   // a whole position (a restart undone or redone): no animation
            return Task.CompletedTask;
        }

        if (r.Kind == MoveKind.Blocked) {
            if (ReduceMotion) { Redraw(); return Task.CompletedTask; }
            StartPlayer(PlayerMode.Blocked, r.From, r.From, now, HakobuDurations.Blocked);
            return Task.Delay((int)HakobuDurations.Blocked);
        }

        if (r.IsUndo) {
            if (ReduceMotion) {
                _pMode = PlayerMode.None;
                _pFrom = _pTo = r.To;
                if (r.BoxIndex is int ui) {
                    SnapBox(ui, r.BoxTo!.Value);
                }

                Redraw();
                return Task.CompletedTask;
            }
            StartPlayer(PlayerMode.Undo, r.From, r.To, now, HakobuDurations.Undo);
            bool pullUndo = r.Kind == MoveKind.Pull;
            if (pullUndo) {
                // The box slides back first, then the player.
                _pStart = now + HakobuDurations.UndoPullLag;
                _pDur = HakobuDurations.Undo - HakobuDurations.UndoPullLag;
            }
            if (r.BoxIndex is int bi) {
                var b = _boxes[bi];
                b.From = r.BoxFrom!.Value; b.To = r.BoxTo!.Value;
                b.MoveStart = now; b.MoveDur = pullUndo ? HakobuDurations.Undo - HakobuDurations.UndoPullLag : HakobuDurations.Undo;
                b.MoveEase = HakobuEasing.EaseOut; b.Fade = false;
                b.SettleStart = b.PressStart = b.RingStart = b.GlowStart = -1;
                SetGoal(b, _game.Level.IsGoal(b.To), now, fadeMs: HakobuDurations.Undo);
            }
            return Task.Delay((int)HakobuDurations.Undo);
        }

        if (r.Kind == MoveKind.Walk) {
            if (ReduceMotion) {
                StartPlayer(PlayerMode.Fade, r.To, r.To, now, HakobuDurations.ReducedWalkFade);
                return Task.Delay((int)HakobuDurations.ReducedWalkFade);
            }
            StartPlayer(PlayerMode.Walk, r.From, r.To, now, HakobuDurations.Walk);
            return Task.Delay((int)HakobuDurations.Walk);
        }

        // Push, or a pull in reverse mode (the player steps back facing the box, which follows)
        bool pull = r.Kind == MoveKind.Pull;
        var box = _boxes[r.BoxIndex!.Value];
        box.From = r.BoxFrom!.Value;
        box.To = r.BoxTo!.Value;
        box.SettleStart = box.PressStart = box.RingStart = box.GlowStart = -1;
        bool onGoal = _game.Level.IsGoal(box.To);
        if (ReduceMotion) {
            StartPlayer(PlayerMode.Fade, r.To, r.To, now, HakobuDurations.ReducedPushFade);
            box.From = box.To;
            box.MoveStart = now; box.MoveDur = HakobuDurations.ReducedPushFade; box.Fade = true;
            box.OnGoal = onGoal; box.GoalFadeStart = -1;   // colour change only
            return Task.Delay((int)HakobuDurations.ReducedPushFade);
        }
        StartPlayer(pull ? PlayerMode.Pull : PlayerMode.Push, r.From, r.To, now, HakobuDurations.Push);
        box.MoveStart = now + HakobuDurations.BoxDelay;
        box.MoveDur = HakobuDurations.Push;
        box.MoveEase = HakobuEasing.BoxTravel;
        box.Fade = false;
        if (r.BoxLandedOnGoal) {
            box.PressStart = now + HakobuDurations.GoalPressDelay;
            box.RingStart = now + HakobuDurations.GoalRingDelay;
            SetGoal(box, true, now + HakobuDurations.GoalPressDelay, HakobuDurations.BoxOnGoal);
        } else {
            box.SettleStart = now + 170;
            SetGoal(box, onGoal, now + HakobuDurations.BoxDelay, fadeMs: 150);
        }
        return Task.Delay((int)(HakobuDurations.BoxDelay + HakobuDurations.Push));
    }

    // Plays the level-solved moment (boxes glow in turn, the mascot hops) and returns when the
    // results would appear (≈1.2 s).
    public Task AnimateSolvedAsync() {
        double now = Now;
        _solvedAt = now;
        // Reverse mode: the grab ends with the solve.
        if (_grabbed >= 0) {
            _grabOutBox = ReduceMotion ? -1 : _grabbed;
            _grabOutStart = now;
            _grabbed = -1;
        }
        for (int i = 0; i < _boxes.Length; i++) {
            _boxes[i].GlowStart = ReduceMotion ? now : now + HakobuDurations.SolvedGlowDelay + HakobuDurations.SolvedGlowStagger * i;
        }

        Redraw();
        return Task.Delay((int)HakobuDurations.ResultsAfter);
    }

    // The small X on a tile the player cannot reach (700 ms; 300 ms with reduce motion).
    public void ShowCantGo(Pos p) {
        _cuePos = p;
        _cueStart = Now;
        _cueDur = ReduceMotion ? HakobuDurations.ReducedCantGoCue : HakobuDurations.CantGoCue;
        Redraw();
    }

    public void Pause() { _paused = true; _timer?.Stop(); }
    public void Resume() { _paused = false; _idleEpoch = Now; Redraw(); }

    // The tile under a point given in device-independent units, or null outside the board.
    public Pos? TileAt(Point p) => TileAtPx(new SKPoint((float)(p.X * _density), (float)(p.Y * _density)));

    // =====================================================================
    // Animation bookkeeping
    // =====================================================================

    private void StartPlayer(PlayerMode mode, Pos from, Pos to, double now, double dur) {
        _pMode = mode;
        _pFrom = from;
        _pTo = to;
        _pStart = now;
        _pDur = dur;
        Redraw();
    }

    private void SnapBox(int i, Pos p) {
        var b = _boxes[i];
        b.From = b.To = p;
        b.MoveStart = -1;
        b.SettleStart = b.PressStart = b.RingStart = b.GoalFadeStart = b.GlowStart = -1;
        b.OnGoal = _game!.Level.IsGoal(p);
    }

    private static void SetGoal(BoxVisual b, bool onGoal, double start, double fadeMs) {
        if (b.OnGoal == onGoal) {
            return;
        }

        b.OnGoal = onGoal;
        b.GoalFadeIn = onGoal;
        b.GoalFadeStart = start;
        b.GoalFadeDur = fadeMs;
    }

    private bool IsAnimating(double now) {
        if (_pMode != PlayerMode.None && now < _pStart + _pDur) {
            return true;
        }

        if (_cueStart >= 0 && now < _cueStart + _cueDur) {
            return true;
        }

        if (_solvedAt >= 0 && now < _solvedAt + HakobuDurations.SolvedHopDelay + HakobuDurations.SolvedHop + 200) {
            return true;
        }

        if ((_grabStart >= 0 && now < _grabStart + HakobuDurations.ReducedGrab) || (_grabOutStart >= 0 && now < _grabOutStart + HakobuDurations.LetGo)) {
            return true;
        }

        if (_startChange >= 0 && now < _startChange + HakobuDurations.StartReady) {
            return true;
        }

        foreach (var b in _boxes) {
            if (b.MoveStart >= 0 && now < b.MoveStart + b.MoveDur) {
                return true;
            }

            if (b.SettleStart >= 0 && now < b.SettleStart + HakobuDurations.BoxSettle) {
                return true;
            }

            if (b.PressStart >= 0 && now < b.PressStart + HakobuDurations.BoxOnGoal) {
                return true;
            }

            if (b.RingStart >= 0 && now < b.RingStart + HakobuDurations.GoalRing) {
                return true;
            }

            if (b.GoalFadeStart >= 0 && now < b.GoalFadeStart + b.GoalFadeDur) {
                return true;
            }

            if (b.GlowStart >= 0 && now < b.GlowStart + HakobuDurations.SolvedGlow) {
                return true;
            }
        }
        return _touchId >= 0 && _swiped;   // the swipe-hold clock needs ticks
    }

    private bool IdleRunning => !ReduceMotion && _game != null && _solvedAt < 0;

    // Asks for a frame, and keeps the frame timer running while anything moves.
    private void Redraw() {
        InvalidateSurface();
        if (_paused) {
            return;
        }

        if (_timer == null) {
            if (Dispatcher == null) {
                return;
            }

            _timer = Dispatcher.CreateTimer();
            _timer.Interval = TimeSpan.FromMilliseconds(16);
            _timer.Tick += OnTick;
        }
        _timer.Interval = TimeSpan.FromMilliseconds(16);
        if (!_timer.IsRunning) {
            _timer.Start();
        }
    }

    private void OnTick(object? sender, EventArgs e) {
        double now = Now;
        if (_touchId >= 0 && _swiped && now - _swipeAt >= HakobuDurations.SwipeRepeatDelay) {
            SwipeHeld?.Invoke(_swipeDir);
        }

        if (IsAnimating(now)) {
            _timer!.Interval = TimeSpan.FromMilliseconds(16);
            InvalidateSurface();
        } else if (IdleRunning) {
            // Idle breathing and blink are slow: 30 frames a second is plenty.
            _timer!.Interval = TimeSpan.FromMilliseconds(33);
            InvalidateSurface();
        } else {
            _timer!.Stop();
        }
    }

    // =====================================================================
    // Drawing
    // =====================================================================

    private bool Dark => (Application.Current?.RequestedTheme ?? AppTheme.Light) == AppTheme.Dark;

    protected override void OnPaintSurface(SKPaintSurfaceEventArgs e) {
        base.OnPaintSurface(e);
        var canvas = e.Surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        if (_game == null) {
            return;
        }

        _density = Width > 0 ? (float)(e.Info.Width / Width) : 1;
        Layout(e.Info.Size);
        if (_tile <= 0) {
            return;
        }

        double now = Now;
        _staticLayer ??= BuildStaticLayer();
        canvas.DrawPicture(_staticLayer);

        DrawStart(canvas, now);
        DrawHintBelow(canvas);
        DrawPullDots(canvas);
        DrawBoxes(canvas, now);
        DrawRope(canvas, now);
        DrawPlayer(canvas, now);
        DrawHintAbove(canvas);
        DrawCue(canvas, now);
    }

    private void Layout(SKSize size) {
        bool dark = Dark;
        if (size == _lastSize && dark == _lastDark && Theme.Id == _lastThemeId && _tile > 0) {
            return;
        }

        _lastSize = size;
        _lastDark = dark;
        _lastThemeId = Theme.Id;

        var level = _game!.Level;
        float padX = (float)Inset.Left * _density, padY = (float)Inset.Top * _density;
        float fit = Math.Min((size.Width - 2 * padX) / level.Cols, (size.Height - 2 * padY) / level.Rows);
        float max = (float)(MaxTile * _density);
        float tile = MathF.Floor(Math.Min(fit, max));
        if (tile < 4) { _tile = 0; return; }
        if (tile != _tile) {
            ClearImages();
        }

        _tile = tile;
        _ox = MathF.Round((size.Width - tile * level.Cols) / 2);
        _oy = MathF.Round((size.Height - tile * level.Rows) / 2);
        _staticLayer?.Dispose();
        _staticLayer = null;
    }

    private void ClearImages() {
        foreach (var img in _images.Values) {
            img.Dispose();
        }

        _images.Clear();
    }

    private SKImage? Img(string path, int px, string variant = "", Func<string, string>? transform = null) {
        var key = $"{path}|{variant}|{px}";
        if (_images.TryGetValue(key, out var img)) {
            return img;
        }

        img = SvgCache.Render(path, px, variant, transform);
        if (img != null) {
            _images[key] = img;
        }

        return img;
    }

    private string TilePath(string name) => TileFile(Theme.Id, Dark, name);
    private string MascotPath(string pose, Dir d) => MascotFile(pose, d, Dark);

    // The art files, also for still pictures of a board (Rendering/BoardPicture).
    public static string TileFile(string theme, bool dark, string name) => $"Art/tiles/{theme}_{(dark ? "dark" : "light")}_{name}.svg";
    public static string MascotFile(string pose, Dir d, bool dark) => $"Art/mascot/mascot_{pose}_{d.ToString().ToLowerInvariant()}_{(dark ? "dark" : "light")}.svg";

    // The tile SVG files of one theme, for SvgCache.PreloadAsync.
    public static IEnumerable<string> TilePaths(string theme) {
        foreach (var mode in new[] { "light", "dark" }) {
            foreach (var name in new[] { "floor_a", "floor_b", "wall", "goal", "box", "box_on_goal" }) {
                yield return $"Art/tiles/{theme}_{mode}_{name}.svg";
            }
        }
    }

    // Reverse mode's tiles of one theme (targets, the start square, the grab), loaded when a reverse game opens.
    public static IEnumerable<string> ReverseTilePaths(string theme) {
        foreach (var mode in new[] { "light", "dark" }) {
            foreach (var name in new[] { "target", "target_on", "box_on_target", "start", "start_ready", "start_blocked", "grab", "grab_rope" }) {
                yield return $"Art/tiles/{theme}_{mode}_rev_{name}.svg";
            }
        }
    }

    // Reverse mode's target colour per theme (design/reverse-mode tokens: revTarget), for the landing ring.
    private static SKColor ReverseTarget(string theme, bool dark) => SKColor.Parse((theme, dark) switch {
        ("kami", false) => "#26262A",
        ("kami", true) => "#D8D3C7",
        ("niwa", false) => "#5A3E2B",
        ("niwa", true) => "#CDB98A",
        ("hoshi", false) => "#2B2F5C",
        ("hoshi", true) => "#AEB8E6",
        ("yoru", false) => "#6A3DF0",
        ("yoru", true) => "#4FF0FF",
        (_, true) => "#9AA6C8",
        _ => "#2B3A55",
    });

    // The other SVG files the board draws (mascot poses, the can't-go cue), for SvgCache.PreloadAsync.
    public static IEnumerable<string> ArtPaths() {
        foreach (var mode in new[] { "light", "dark" }) {
            foreach (var pose in new[] { "idle", "walk", "push" }) {
                foreach (var d in new[] { "up", "down", "left", "right" }) {
                    yield return $"Art/mascot/mascot_{pose}_{d}_{mode}.svg";
                }
            }

            yield return $"Art/mascot/mascot_happy_down_{mode}.svg";
        }
        yield return "Art/icons/ic_x.svg";
    }

    private SKRect TileRect(float col, float row) => TileRect(_tile, _ox, _oy, col, row);

    public static SKRect TileRect(float tile, float ox, float oy, float col, float row) =>
        new(ox + col * tile, oy + row * tile, ox + (col + 1) * tile, oy + (row + 1) * tile);

    // The mascot is 41/45 of a tile, centred; its SVG already shifts the face toward the facing direction.
    public static SKRect MascotRect(SKRect tileRect, float tile) {
        float size = tile * 41f / 45f;
        return SKRect.Create(tileRect.MidX - size / 2, tileRect.MidY - size / 2, size, size);
    }

    private SKPicture BuildStaticLayer() {
        var level = _game!.Level;
        using var rec = new SKPictureRecorder();
        var canvas = rec.BeginRecording(new SKRect(0, 0, _lastSize.Width, _lastSize.Height));
        int px = (int)_tile;
        // Reverse mode: the goals are not drawn; the level's goals are the targets (corner brackets).
        DrawGround(canvas, level, _tile, _ox, _oy, Dark,
            Img(TilePath("floor_a"), px), Img(TilePath("floor_b"), px), Img(TilePath("wall"), px),
            Img(TilePath(level.IsReverse ? "rev_target" : "goal"), px));
        return rec.EndRecording();
    }

    // Floor, walls (with the board's one soft shadow) and goal rings: the part of the board that never moves. Also
    // drawn for still pictures of a board (Rendering/BoardPicture, the widget).
    public static void DrawGround(SKCanvas canvas, Level level, float tile, float ox, float oy, bool dark,
        SKImage? floorA, SKImage? floorB, SKImage? wall, SKImage? goal) {
        // The board casts one soft shadow (drop-shadow 0 .22em .3em).
        using var layerPaint = new SKPaint {
            ImageFilter = SKImageFilter.CreateDropShadow(0, 0.22f * tile, 0.15f * tile, 0.15f * tile,
                new SKColor(30, 40, 20, (byte)(dark ? 90 : 41))),
        };
        var sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None);
        canvas.SaveLayer(layerPaint);
        foreach (var p in level.Floor) {
            var img = (p.R + p.C) % 2 == 0 ? floorA : floorB;
            if (img != null) {
                canvas.DrawImage(img, TileRect(tile, ox, oy, p.C, p.R), sampling);
            }
        }
        foreach (var p in level.Walls) {
            if (wall != null) {
                canvas.DrawImage(wall, TileRect(tile, ox, oy, p.C, p.R), sampling);
            }
        }

        canvas.Restore();

        // Goal rings sit on the floor, under the boxes.
        foreach (var p in level.Goals) {
            if (goal != null) {
                canvas.DrawImage(goal, TileRect(tile, ox, oy, p.C, p.R), sampling);
            }
        }
    }

    private void DrawBoxes(SKCanvas canvas, double now) {
        int px = (int)_tile;
        var boxImg = Img(TilePath("box"), px);
        bool reverse = _game!.IsReverse;
        // Reverse mode: a box keeps its wood; on a target the brackets close in over it.
        var goalImg = Img(TilePath(reverse ? "rev_target_on" : "box_on_goal"), px);
        var grabImg = reverse ? Img(TilePath("rev_grab"), px) : null;
        var pal = Theme.For(Dark ? AppTheme.Dark : AppTheme.Light);
        var goalColor = reverse ? ReverseTarget(Theme.Id, Dark) : pal.Goal.ToSKColor();
        float u = _density;

        for (int i = 0; i < _boxes.Length; i++) {
            var b = _boxes[i];
            float col = b.To.C, row = b.To.R;
            var tf = ActorTransform.Identity;
            if (b.MoveStart >= 0 && !b.Fade) {
                double t = b.MoveEase.Ease(Motion.Progress(now, b.MoveStart, b.MoveDur));
                col = Motion.Lerp(b.From.C, b.To.C, t);
                row = Motion.Lerp(b.From.R, b.To.R, t);
            }
            if (b.Fade && b.MoveStart >= 0) {
                tf = tf with { Alpha = Motion.Lerp(.3f, 1, Motion.Progress(now, b.MoveStart, b.MoveDur)) };
            }

            if (Motion.Running(now, b.SettleStart, HakobuDurations.BoxSettle)) {
                double t = Motion.Progress(now, b.SettleStart, HakobuDurations.BoxSettle);
                float k = Motion.Key(t, HakobuEasing.Settle, (0, 0), (.4, 1), (1, 0));
                tf = tf.Then(new(Ty: 1 * u * k, Sx: 1 + .03f * k, Sy: 1 - .06f * k));
            }
            if (Motion.Running(now, b.PressStart, HakobuDurations.BoxOnGoal)) {
                double t = Motion.Progress(now, b.PressStart, HakobuDurations.BoxOnGoal);
                float ty = Motion.Key(t, HakobuEasing.Settle, (0, 0), (.35, 2), (.75, 0), (1, 0));
                float sx = Motion.Key(t, HakobuEasing.Settle, (0, 1), (.35, 1.05f), (.75, .99f), (1, 1));
                float sy = Motion.Key(t, HakobuEasing.Settle, (0, 1), (.35, .86f), (.75, 1.01f), (1, 1));
                tf = tf.Then(new(Ty: ty * u, Sx: sx, Sy: sy));
            }
            if (b.GlowStart >= 0 && now >= b.GlowStart) {
                double t = Motion.Progress(now, b.GlowStart, HakobuDurations.SolvedGlow);
                float k = Motion.Key(t, HakobuEasing.Settle, (0, 0), (.35, 1), (1, 0));
                tf = ReduceMotion
                    ? tf.Then(new(Brightness: 1 + .25f * k))
                    : tf.Then(new(Ty: -4 * u * k, Sx: 1 + .07f * k, Sy: 1 + .07f * k, Brightness: 1 + .25f * k));
            }

            // Wood → shu red cross-fade when the box lands on (or leaves) a goal.
            float mix = b.OnGoal ? 1 : 0;
            if (b.GoalFadeStart >= 0 && now < b.GoalFadeStart + b.GoalFadeDur) {
                double t = HakobuEasing.Settle.Ease(Motion.Progress(now, b.GoalFadeStart, b.GoalFadeDur));
                mix = b.GoalFadeIn ? (float)t : 1 - (float)t;
            }

            var rect = TileRect(col, row);
            // Box art: transform origin at the bottom centre (50% 100%).
            var origin = new SKPoint(rect.MidX, rect.Top + rect.Height * (59.5f / 64f));
            using (Apply(canvas, tf, origin, out var paint)) {
                if (reverse) {
                    if (boxImg != null) {
                        DrawImage(canvas, boxImg, rect, paint, tf.Alpha);
                    }
                    if (mix > 0 && goalImg != null) {
                        // The brackets close in from 112% (none of that with reduce motion: they only darken).
                        float s = ReduceMotion ? 1 : Motion.Lerp(1.12f, 1, mix);
                        var bracket = SKRect.Create(rect.MidX - rect.Width * s / 2, rect.MidY - rect.Height * s / 2, rect.Width * s, rect.Height * s);
                        DrawImage(canvas, goalImg, bracket, paint, tf.Alpha * mix);
                    }
                } else {
                    if (mix < 1 && boxImg != null) {
                        DrawImage(canvas, boxImg, rect, paint, tf.Alpha * (1 - mix));
                    }

                    if (mix > 0 && goalImg != null) {
                        DrawImage(canvas, goalImg, rect, paint, tf.Alpha * mix);
                    }
                }

                if (grabImg != null && GrabAlpha(i, now) is float ga and > 0) {
                    DrawImage(canvas, grabImg, rect, paint, tf.Alpha * ga);
                }

                if (_stuck.Contains(i)) {
                    DrawHatch(canvas, rect);
                }
            }

            // One ring spreads from a box that lands on a goal (and from each box when the level is solved).
            if (Motion.Running(now, b.RingStart, HakobuDurations.GoalRing)) {
                if (reverse) {
                    DrawRing(canvas, rect, Motion.Progress(now, b.RingStart, HakobuDurations.TargetRing), goalColor, 1.5f, .35f);
                } else {
                    DrawRing(canvas, rect, Motion.Progress(now, b.RingStart, HakobuDurations.GoalRing), goalColor, 1.85f, .85f);
                }
            }

            if (!ReduceMotion && b.GlowStart >= 0 && Motion.Running(now, b.GlowStart, HakobuDurations.SolvedGlow)) {
                DrawRing(canvas, rect, Motion.Progress(now, b.GlowStart, HakobuDurations.SolvedGlow), goalColor, 2.1f, .9f);
            }

            if (_selectedBox == i) {
                DrawSelection(canvas, rect, pal.Accent.ToSKColor(), dashed: false);
            }
        }
    }

    // Reverse mode: how much of the grab outline shows on box i (fading in after a grab, out after letting go).
    private float GrabAlpha(int i, double now) {
        if (i == _grabbed) {
            double dur = ReduceMotion ? HakobuDurations.ReducedGrab : HakobuDurations.Grab;
            return _grabStart < 0 ? 1 : (float)HakobuEasing.Settle.Ease(Motion.Progress(now, _grabStart, dur));
        }
        if (i == _grabOutBox && Motion.Running(now, _grabOutStart, HakobuDurations.LetGo)) {
            return 1 - (float)HakobuEasing.EaseOut.Ease(Motion.Progress(now, _grabOutStart, HakobuDurations.LetGo));
        }
        return 0;
    }

    // Reverse mode: the rope on the edge between the grabbed box and the player, drawn out from the player.
    private void DrawRope(SKCanvas canvas, double now) {
        if (_game is not { IsReverse: true } || _grabbed < 0 || _grabbed >= _boxes.Length) {
            return;
        }
        var img = Img(TilePath("rev_grab_rope"), (int)_tile);
        if (img == null) {
            return;
        }
        var (bc, br) = BoxPos(_boxes[_grabbed], now);
        var (pc, pr) = PlayerPos(now);
        float mc = (bc + pc) / 2, mr = (br + pr) / 2;
        var rect = TileRect(mc, mr);
        bool vertical = Math.Abs(br - pr) > Math.Abs(bc - pc);
        float grow = GrabAlpha(_grabbed, now);
        canvas.Save();
        canvas.Translate(rect.MidX, rect.MidY);
        if (vertical) {
            canvas.RotateDegrees(90);
        }
        // From the player: scaleX 0 → 1 on the player's side.
        float side = vertical ? Math.Sign(pr - br) : Math.Sign(pc - bc);
        if (!ReduceMotion && grow < 1) {
            canvas.Translate(side * _tile * .17f * (1 - grow), 0);
            canvas.Scale(Math.Max(.01f, grow), 1);
        }
        canvas.Translate(-rect.MidX, -rect.MidY);
        using var paint = new SKPaint { IsAntialias = true };
        DrawImage(canvas, img, rect, paint, ReduceMotion ? grow : 1);
        canvas.Restore();
    }

    // Reverse mode: the start square, quiet, ready (the level is solved) or shut off (every box home, no way back).
    private void DrawStart(SKCanvas canvas, double now) {
        if (_game is not { IsReverse: true }) {
            return;
        }
        var look = LookOfStart();
        if (look != _startLook) {
            _startPrev = _startLook;
            _startLook = look;
            _startChange = now;
            Redraw();
        }
        var p = _game.Level.ReturnSquare;
        var rect = TileRect(p.C, p.R);
        int px = (int)_tile;
        string Name(StartLook l) => l switch { StartLook.Ready => "rev_start_ready", StartLook.Blocked => "rev_start_blocked", _ => "rev_start" };
        var sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None);
        double t = _startChange < 0 ? 1 : HakobuEasing.Settle.Ease(Motion.Progress(now, _startChange, HakobuDurations.StartReady));
        using var paint = new SKPaint { IsAntialias = true };
        if (t < 1 && Img(TilePath(Name(_startPrev)), px) is { } prev) {
            paint.Color = SKColors.White.WithAlpha((byte)(255 * (1 - t)));
            canvas.DrawImage(prev, rect, sampling, paint);
        }
        if (Img(TilePath(Name(_startLook)), px) is { } img) {
            // The ready disc scales in from 80% (colour only with reduce motion).
            float s = _startLook == StartLook.Ready && !ReduceMotion ? Motion.Lerp(.8f, 1, (float)t) : 1;
            var r = SKRect.Create(rect.MidX - rect.Width * s / 2, rect.MidY - rect.Height * s / 2, rect.Width * s, rect.Height * s);
            paint.Color = SKColors.White.WithAlpha((byte)(255 * t));
            canvas.DrawImage(img, r, sampling, paint);
        }
    }

    // Reverse mode, tap to pull: a dot on each square the selected box can be pulled to.
    private void DrawPullDots(SKCanvas canvas) {
        if (_pullDots.Count == 0) {
            return;
        }
        var accent = Theme.For(Dark ? AppTheme.Dark : AppTheme.Light).Accent.ToSKColor();
        using var dot = new SKPaint { IsAntialias = true, Color = accent.WithAlpha(200) };
        foreach (var p in _pullDots) {
            var r = TileRect(p.C, p.R);
            canvas.DrawCircle(r.MidX, r.MidY, _tile * .09f, dot);
        }
    }

    // Where a box is drawn now (column, row), while it slides.
    private static (float Col, float Row) BoxPos(BoxVisual b, double now) {
        if (b.MoveStart >= 0 && !b.Fade) {
            double t = b.MoveEase.Ease(Motion.Progress(now, b.MoveStart, b.MoveDur));
            return (Motion.Lerp(b.From.C, b.To.C, t), Motion.Lerp(b.From.R, b.To.R, t));
        }
        return (b.To.C, b.To.R);
    }

    // Where the player is drawn now (column, row), while it moves.
    private (float Col, float Row) PlayerPos(double now) {
        if (_pMode == PlayerMode.None || now >= _pStart + _pDur) {
            return (_pTo.C, _pTo.R);
        }
        double t = Motion.Progress(now, _pStart, _pDur);
        double e = _pMode switch {
            PlayerMode.Walk => HakobuEasing.Step.Ease(t),
            PlayerMode.Push or PlayerMode.Pull => HakobuEasing.Weight.Ease(t),
            PlayerMode.Undo => HakobuEasing.EaseOut.Ease(t),
            _ => 1,
        };
        return (Motion.Lerp(_pFrom.C, _pTo.C, e), Motion.Lerp(_pFrom.R, _pTo.R, e));
    }

    private static void DrawImage(SKCanvas canvas, SKImage img, SKRect rect, SKPaint paint, float alpha) {
        paint.Color = SKColors.White.WithAlpha((byte)Math.Clamp(alpha * 255, 0, 255));
        canvas.DrawImage(img, rect, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None), paint);
    }

    private void DrawRing(SKCanvas canvas, SKRect rect, double t, SKColor color, float to, float fromAlpha) {
        double e = HakobuEasing.Settle.Ease(t);
        float scale = Motion.Lerp(.62f, to, e);
        float alpha = Motion.Lerp(fromAlpha, 0, t);
        float r = .4f * _tile * scale;
        using var paint = new SKPaint {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = .055f * _tile,
            Color = color.WithAlpha((byte)(alpha * 255)),
        };
        canvas.DrawCircle(rect.MidX, rect.MidY, r - paint.StrokeWidth / 2, paint);
    }

    private void DrawHatch(SKCanvas canvas, SKRect rect) {
        var warn = (Dark ? Color.FromArgb("#FFF0B95A") : Color.FromArgb("#FF9A5B0E")).ToSKColor();
        var inner = new SKRect(rect.Left + rect.Width * 4.3f / 64, rect.Top + rect.Height * 4.3f / 64,
            rect.Right - rect.Width * 4.3f / 64, rect.Top + rect.Height * 59.7f / 64);
        canvas.Save();
        canvas.ClipRoundRect(new SKRoundRect(inner, rect.Width * 12.8f / 64), antialias: true);
        using var paint = new SKPaint { IsAntialias = true, StrokeWidth = Math.Max(1.5f, _tile * .06f), Color = warn.WithAlpha(150) };
        float step = _tile * .2f;
        for (float x = inner.Left - inner.Height; x < inner.Right; x += step) {
            canvas.DrawLine(x, inner.Bottom, x + inner.Height, inner.Top, paint);
        }

        paint.Style = SKPaintStyle.Stroke;
        paint.StrokeWidth = Math.Max(2, _tile * .05f);
        paint.Color = warn;
        canvas.DrawRoundRect(new SKRoundRect(inner, rect.Width * 12.8f / 64), paint);
        canvas.Restore();
    }

    private void DrawSelection(SKCanvas canvas, SKRect rect, SKColor accent, bool dashed) {
        var r = SKRect.Inflate(rect, -_tile * .02f, -_tile * .02f);
        using var paint = new SKPaint {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = Math.Max(2, _tile * .055f),
            Color = accent,
        };
        if (dashed) {
            paint.PathEffect = SKPathEffect.CreateDash([_tile * .12f, _tile * .08f], 0);
        } else {
            using var glow = new SKPaint {
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = _tile * .16f,
                Color = accent.WithAlpha(50),
            };
            canvas.DrawRoundRect(r, _tile * .2f, _tile * .2f, glow);
        }
        canvas.DrawRoundRect(r, _tile * .2f, _tile * .2f, paint);
    }

    private void DrawPlayer(SKCanvas canvas, double now) {
        float u = _density;
        bool moving = _pMode != PlayerMode.None && now < _pStart + _pDur;
        double t = moving ? Motion.Progress(now, _pStart, _pDur) : 1;
        float col = _pTo.C, row = _pTo.R;
        var tf = ActorTransform.Identity;
        var (fdr, fdc) = _facing.Delta();
        float dx = fdc, dy = fdr;
        string pose = "idle";
        Dir dir = _facing;

        if (moving) {
            switch (_pMode) {
                case PlayerMode.Walk: {
                        double e = HakobuEasing.Step.Ease(t);
                        col = Motion.Lerp(_pFrom.C, _pTo.C, e);
                        row = Motion.Lerp(_pFrom.R, _pTo.R, e);
                        float k = Motion.Key(t, Motion.CssEase, (0, 0), (.45, 1), (1, 0));
                        tf = new(Ty: -3 * u * k, Sx: 1 - .02f * k, Sy: 1 + .03f * k);
                        pose = "walk";
                        break;
                    }
                case PlayerMode.Push: {
                        double e = HakobuEasing.Weight.Ease(t);
                        col = Motion.Lerp(_pFrom.C, _pTo.C, e);
                        row = Motion.Lerp(_pFrom.R, _pTo.R, e);
                        float k = Motion.Key(t, Motion.CssEase, (0, 0), (.35, 1), (1, 0));
                        tf = new(Tx: dx * 3 * u * k, Ty: dy * 3 * u * k, Rotate: dx * 10 * k, Sy: 1 - Math.Abs(dy) * .07f * k);
                        pose = "push";
                        break;
                    }
                case PlayerMode.Pull: {
                        // Stepping back, facing the box: lean 6° away from it.
                        double e = HakobuEasing.Weight.Ease(t);
                        col = Motion.Lerp(_pFrom.C, _pTo.C, e);
                        row = Motion.Lerp(_pFrom.R, _pTo.R, e);
                        float k = Motion.Key(t, Motion.CssEase, (0, 0), (.35, 1), (1, 0));
                        tf = new(Tx: -dx * 2 * u * k, Ty: -dy * 2 * u * k, Rotate: -dx * 6 * k, Sy: 1 - Math.Abs(dy) * .06f * k);
                        pose = "push";
                        break;
                    }
                case PlayerMode.Undo: {
                        double e = HakobuEasing.EaseOut.Ease(t);
                        col = Motion.Lerp(_pFrom.C, _pTo.C, e);
                        row = Motion.Lerp(_pFrom.R, _pTo.R, e);
                        pose = "walk";
                        break;
                    }
                case PlayerMode.Blocked: {
                        var (ndr, ndc) = _nudge.Delta();
                        float k = Motion.Key(t, HakobuEasing.EaseOut, (0, 0), (.4, 1), (1, 0));
                        tf = new(Tx: ndc * 5 * u * k, Ty: ndr * 5 * u * k, Sx: 1 - .03f * k, Sy: 1 - .03f * k);
                        break;
                    }
                case PlayerMode.Fade:
                    tf = new(Alpha: Motion.Lerp(.3f, 1, t));
                    break;
            }
        }

        bool blink = false;
        if (_solvedAt >= 0) {
            pose = "happy";
            dir = Dir.Down;
            if (!ReduceMotion) {
                double ht = Motion.Progress(now, _solvedAt + HakobuDurations.SolvedHopDelay, HakobuDurations.SolvedHop);
                if (ht > 0 && ht < 1) {
                    var ease = Motion.CssEase;
                    float ty = Motion.Key(ht, ease, (0, 0), (.14, 2), (.32, -13), (.5, 1), (.66, -7), (.84, 0), (1, 0));
                    float sx = Motion.Key(ht, ease, (0, 1), (.14, 1.07f), (.32, .95f), (.5, 1.06f), (.66, .98f), (.84, 1.03f), (1, 1));
                    float sy = Motion.Key(ht, ease, (0, 1), (.14, .9f), (.32, 1.06f), (.5, .92f), (.66, 1.03f), (.84, .97f), (1, 1));
                    tf = tf.Then(new(Ty: ty * u, Sx: sx, Sy: sy));
                }
            }
        } else if (!moving && !ReduceMotion) {
            // Idle: breathing (2.5% squash, 3.4 s) and a blink every 4.8 s.
            double idle = now - _idleEpoch;
            double bt = idle % HakobuDurations.IdleBreath / HakobuDurations.IdleBreath;
            float k = Motion.Key(bt, HakobuEasing.EaseInOut, (0, 0), (.5, 1), (1, 0));
            tf = tf.Then(new(Sx: 1 + .025f * k, Sy: 1 - .025f * k));
            double kt = idle % HakobuDurations.IdleBlink / HakobuDurations.IdleBlink;
            blink = kt > .94 && kt < .97 && dir != Dir.Up;
        }

        var rect = TileRect(col, row);
        var mrect = MascotRect(rect, _tile);
        float size = mrect.Width;
        var path = MascotPath(pose, dir);
        var img = blink
            ? Img(path, (int)size, "blink", CloseEyes)
            : Img(path, (int)size);
        if (img == null) {
            return;
        }

        var origin = new SKPoint(rect.MidX, rect.Top + rect.Height * .85f);
        using (Apply(canvas, tf, origin, out var paint)) {
            DrawImage(canvas, img, mrect, paint, tf.Alpha);
        }
    }

    // A blink variant of a mascot SVG: the eyes become thin lids.
    private static string CloseEyes(string svg) => svg
        .Replace("rx=\"2\" ry=\"2.7\"", "rx=\"2.1\" ry=\".45\"")
        .Replace("r=\".75\" fill=\"#fff\"", "r=\"0\" fill=\"#fff\"");

    private void DrawHintBelow(SKCanvas canvas) {
        if (Hint == null) {
            return;
        }

        var accent = Theme.For(Dark ? AppTheme.Dark : AppTheme.Light).Accent.ToSKColor();
        using var dot = new SKPaint { IsAntialias = true, Color = accent.WithAlpha(150) };
        foreach (var p in _hintDots) {
            var r = TileRect(p.C, p.R);
            canvas.DrawCircle(r.MidX, r.MidY, _tile * .07f, dot);
        }
        // The dashed square shows where the box ends up; for a pull, a dashed circle where the player ends.
        DrawSelection(canvas, TileRect(Hint.Target.C, Hint.Target.R), accent, dashed: true);
        if (Hint.Pull) {
            var end = TileRect(Hint.PlayerEnd.C, Hint.PlayerEnd.R);
            using var circle = new SKPaint {
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = Math.Max(2, _tile * .055f),
                Color = accent,
                PathEffect = SKPathEffect.CreateDash([_tile * .12f, _tile * .08f], 0),
            };
            canvas.DrawCircle(end.MidX, end.MidY, _tile * .36f, circle);
        }
    }

    private void DrawHintAbove(SKCanvas canvas) {
        if (Hint == null) {
            return;
        }

        var accent = Theme.For(Dark ? AppTheme.Dark : AppTheme.Light).Accent.ToSKColor();
        var box = TileRect(Hint.Box.C, Hint.Box.R);
        DrawSelection(canvas, box, accent, dashed: false);
        if (Hint.Pull) {
            DrawPullHint(canvas, box, accent);
            return;
        }
        // Arrow from the box edge toward the target.
        var (dr, dc) = Hint.Dir.Delta();
        var c = new SKPoint(box.MidX + dc * _tile * .5f, box.MidY + dr * _tile * .5f);
        var tip = new SKPoint(c.X + dc * _tile * .22f, c.Y + dr * _tile * .22f);
        var tail = new SKPoint(c.X - dc * _tile * .12f, c.Y - dr * _tile * .12f);
        using var paint = new SKPaint {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = Math.Max(2, _tile * .06f),
            StrokeCap = SKStrokeCap.Round,
            StrokeJoin = SKStrokeJoin.Round,
            Color = accent,
        };
        canvas.DrawLine(tail, tip, paint);
        float h = _tile * .12f;
        using var builder = new SKPathBuilder();
        builder.MoveTo(tip.X - dc * h + dr * h, tip.Y - dr * h + dc * h);
        builder.LineTo(tip);
        builder.LineTo(tip.X - dc * h - dr * h, tip.Y - dr * h - dc * h);
        using var head = builder.Detach();
        canvas.DrawPath(head, paint);
    }

    // A pull hint: a ring on the box, a dashed rope from it through the player's square, and a double chevron where the
    // player steps (never the push arrow).
    private void DrawPullHint(SKCanvas canvas, SKRect box, SKColor accent) {
        var (dr, dc) = Hint!.Dir.Delta();
        using var paint = new SKPaint {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = Math.Max(2, _tile * .06f),
            StrokeCap = SKStrokeCap.Round,
            StrokeJoin = SKStrokeJoin.Round,
            Color = accent,
        };
        canvas.DrawCircle(box.MidX, box.MidY, _tile * .13f, paint);
        var end = TileRect(Hint.PlayerEnd.C, Hint.PlayerEnd.R);
        var from = new SKPoint(box.MidX + dc * _tile * .13f, box.MidY + dr * _tile * .13f);
        var to = new SKPoint(end.MidX - dc * _tile * .2f, end.MidY - dr * _tile * .2f);
        using (var rope = new SKPaint {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = paint.StrokeWidth,
            StrokeCap = SKStrokeCap.Round,
            Color = accent,
            PathEffect = SKPathEffect.CreateDash([_tile * .1f, _tile * .08f], 0),
        }) {
            canvas.DrawLine(from, to, rope);
        }
        float h = _tile * .13f;
        for (int k = 0; k < 2; k++) {
            var tip = new SKPoint(end.MidX + dc * _tile * (.04f + .14f * k), end.MidY + dr * _tile * (.04f + .14f * k));
            using var builder = new SKPathBuilder();
            builder.MoveTo(tip.X - dc * h + dr * h, tip.Y - dr * h + dc * h);
            builder.LineTo(tip);
            builder.LineTo(tip.X - dc * h - dr * h, tip.Y - dr * h - dc * h);
            using var head = builder.Detach();
            canvas.DrawPath(head, paint);
        }
    }

    private void DrawCue(SKCanvas canvas, double now) {
        if (_cueStart < 0 || now >= _cueStart + _cueDur) {
            return;
        }

        double t = Motion.Progress(now, _cueStart, _cueDur);
        float alpha, scale;
        if (ReduceMotion) { alpha = 1 - (float)t; scale = 1; } else {
            alpha = Motion.Key(t, HakobuEasing.EaseOut, (0, 0), (.25, 1), (1, 0));
            scale = Motion.Key(t, HakobuEasing.EaseOut, (0, .6f), (.25, 1), (1, 1.1f));
        }
        var rect = TileRect(_cuePos.C, _cuePos.R);
        float size = _tile * .5f * scale;
        var color = (Dark ? Color.FromArgb("#FFEEF0E6") : Color.FromArgb("#FF232A24")).ToSKColor();
        var img = SvgCache.Image("Art/icons/ic_x.svg", Math.Max(8, (int)(_tile * .55f)), color.ToString(), SvgCache.Tint(color));
        if (img == null) {
            return;
        }

        using var bg = new SKPaint { IsAntialias = true, Color = (Dark ? SKColors.Black : SKColors.White).WithAlpha((byte)(170 * alpha)) };
        canvas.DrawCircle(rect.MidX, rect.MidY, size * .75f, bg);
        using var paint = new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * alpha)) };
        canvas.DrawImage(img, SKRect.Create(rect.MidX - size / 2, rect.MidY - size / 2, size, size),
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None), paint);
    }

    // Applies an actor transform about an origin. Dispose the result to restore the canvas.
    private static IDisposable Apply(SKCanvas canvas, ActorTransform tf, SKPoint origin, out SKPaint paint) {
        int save = canvas.Save();
        canvas.Translate(origin.X + tf.Tx, origin.Y + tf.Ty);
        if (tf.Rotate != 0) {
            canvas.RotateDegrees(tf.Rotate);
        }

        if (tf.Sx != 1 || tf.Sy != 1) {
            canvas.Scale(tf.Sx, tf.Sy);
        }

        canvas.Translate(-origin.X, -origin.Y);
        paint = new SKPaint { IsAntialias = true };
        if (tf.Brightness != 1) {
            float b = tf.Brightness;
            paint.ColorFilter = SKColorFilter.CreateColorMatrix([
                b, 0, 0, 0, 0,
                0, b, 0, 0, 0,
                0, 0, b, 0, 0,
                0, 0, 0, 1, 0,
            ]);
        }
        return new Restore(canvas, save, paint);
    }

    private sealed class Restore(SKCanvas canvas, int save, SKPaint paint) : IDisposable {
        public void Dispose() {
            canvas.RestoreToCount(save);
            paint.Dispose();
        }
    }

    // =====================================================================
    // Touch: swipe (moves after 20 px of travel, holding keeps walking) and tap
    // =====================================================================

    private Pos? TileAtPx(SKPoint p) {
        if (_game == null || _tile <= 0) {
            return null;
        }

        int c = (int)MathF.Floor((p.X - _ox) / _tile);
        int r = (int)MathF.Floor((p.Y - _oy) / _tile);
        if (r < 0 || c < 0 || r >= _game.Level.Rows || c >= _game.Level.Cols) {
            return null;
        }

        return new Pos(r, c);
    }

    private static Dir DirOf(SKPoint delta) {
        return Math.Abs(delta.X) > Math.Abs(delta.Y)
            ? (delta.X > 0 ? Dir.Right : Dir.Left)
            : (delta.Y > 0 ? Dir.Down : Dir.Up);
    }

    protected override void OnTouch(SKTouchEventArgs e) {
        switch (e.ActionType) {
            case SKTouchAction.Pressed:
                if (_touchId >= 0 && e.Id != _touchId) {
                    break;
                }

                _touchId = e.Id;
                _touchStart = _anchor = e.Location;
                _swiped = false;
                break;

            case SKTouchAction.Moved:
                if (e.Id != _touchId || !e.InContact) {
                    break;
                }

                if (!SwipeEnabled) {
                    break;
                }

                var delta = e.Location - _anchor;
                float threshold = (float)(HakobuDurations.SwipeThreshold * _density);
                if (Math.Abs(delta.X) < threshold && Math.Abs(delta.Y) < threshold) {
                    break;
                }

                var dir = DirOf(delta);
                // A new swipe, or the finger turned: move one tile now (not on release).
                if (!_swiped || dir != _swipeDir) {
                    _swiped = true;
                    _swipeDir = dir;
                    _swipeAt = Now;
                    Swiped?.Invoke(dir);
                    Redraw();
                }
                _anchor = e.Location;
                break;

            case SKTouchAction.Released:
                if (e.Id != _touchId) {
                    break;
                }

                if (!_swiped) {
                    var travel = e.Location - _touchStart;
                    float slop = (float)(HakobuDurations.SwipeThreshold * _density);
                    bool moved = Math.Abs(travel.X) >= slop || Math.Abs(travel.Y) >= slop;
                    if (moved && SwipeEnabled) {
                        // A fast flick can end before any move event crossed the threshold.
                        Swiped?.Invoke(DirOf(travel));
                        Redraw();
                    } else if (!moved && TileAtPx(e.Location) is Pos tile) {
                        TileTapped?.Invoke(tile);
                    }
                }
                _touchId = -1;
                _swiped = false;
                break;

            case SKTouchAction.Cancelled:
                _touchId = -1;
                _swiped = false;
                break;
        }
        e.Handled = true;
    }
}
