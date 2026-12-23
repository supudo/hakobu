namespace Hakobu.Controls;

using Hakobu.Animation;

// A "pressable piece" button from the handoff: a face with a thin border sitting on a short solid bottom edge.
// Pressing drops it 2 px onto its edge and scales it to 97% (120 ms). It fires on release, so a scroll
// that starts on it does not press it. With HoldRepeat it fires on press instead, and again while held
// (after RepeatDelay, then every RepeatEvery).
// A real, invisible Button on top gives keyboard focus, screen reader activation and press events.
public sealed class PieceButton : Grid {
    public event EventHandler? Activated;

    public bool HoldRepeat { get; set; }
    public uint RepeatDelay { get; set; } = HakobuDurations.UndoRepeatDelay;
    public uint RepeatEvery { get; set; } = HakobuDurations.UndoRepeatEvery;
    // True while Activated fires from the hold timer (a repeat), false for the press itself.
    public bool IsRepeating { get; private set; }

    private readonly Border _edge;
    private readonly Border _face;
    private readonly Button _hit;
    private IDispatcherTimer? _repeat;
    private bool _firedByPress;
    private float _edgeOffset;

    public Border Face => _face;
    public Border Edge => _edge;

    public PieceButton(View content, double cornerRadius, float edgeOffset = 3) {
        _edgeOffset = edgeOffset;
        _edge = new Border {
            StrokeThickness = 0,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = cornerRadius },
            TranslationY = edgeOffset,
            InputTransparent = true,
        };
        _face = new Border {
            StrokeThickness = 1,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = cornerRadius },
            Content = content,
            InputTransparent = true,
        };
        _hit = new Button {
            BackgroundColor = Colors.Transparent,
            BorderWidth = 0,
            Opacity = 0.011,
            Padding = 0,
            Text = "",
            CornerRadius = (int)cornerRadius,
        };
        _hit.Pressed += OnPressed;
        _hit.Released += OnReleased;
        _hit.Clicked += OnClicked;
        AutomationProperties.SetIsInAccessibleTree(_edge, false);
        AutomationProperties.SetIsInAccessibleTree(_face, false);
        Children.Add(_edge);
        Children.Add(_face);
        Children.Add(_hit);
    }

    // The screen reader label (on the real button).
    public string Description {
        get => SemanticProperties.GetDescription(_hit);
        set => SemanticProperties.SetDescription(_hit, value);
    }

    public string Hint {
        get => SemanticProperties.GetHint(_hit);
        set => SemanticProperties.SetHint(_hit, value);
    }

    protected override void OnPropertyChanged(string? propertyName = null) {
        base.OnPropertyChanged(propertyName);
        if (propertyName == nameof(IsEnabled)) {
            _hit.IsEnabled = IsEnabled;
            Opacity = IsEnabled ? 1 : .4;
            if (!IsEnabled) {
                StopRepeat();
            }
        }
    }

    private void OnPressed(object? sender, EventArgs e) {
        SetPressed(true);
        if (HoldRepeat) {
            _firedByPress = true;
            Activated?.Invoke(this, EventArgs.Empty);
            _repeat ??= CreateRepeatTimer();
            _repeat.Interval = TimeSpan.FromMilliseconds(RepeatDelay);
            _repeat.Start();
        }
    }

    private IDispatcherTimer CreateRepeatTimer() {
        var t = Dispatcher.CreateTimer();
        t.Tick += (_, _) => {
            if (!IsEnabled) { StopRepeat(); return; }
            t.Interval = TimeSpan.FromMilliseconds(RepeatEvery);
            IsRepeating = true;
            try {
                Activated?.Invoke(this, EventArgs.Empty);
            } finally {
                IsRepeating = false;
            }
        };
        return t;
    }

    private void OnReleased(object? sender, EventArgs e) {
        SetPressed(false);
        StopRepeat();
    }

    private void OnClicked(object? sender, EventArgs e) {
        // A hold-to-repeat button already fired on press; every other click activates the button once.
        if (_firedByPress) { _firedByPress = false; return; }
        Activated?.Invoke(this, EventArgs.Empty);
    }

    private void StopRepeat() => _repeat?.Stop();

    private void SetPressed(bool down) {
        _face.AbortAnimation("press");
        double fromY = _face.TranslationY, toY = down ? 2 : 0;
        double fromS = _face.Scale, toS = down ? .97 : 1;
        _face.Animate("press", new Microsoft.Maui.Controls.Animation(v => {
            _face.TranslationY = fromY + (toY - fromY) * v;
            _face.Scale = fromS + (toS - fromS) * v;
        }), length: HakobuDurations.ButtonPress, easing: HakobuEasing.Step);
    }
}
