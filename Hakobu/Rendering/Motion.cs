namespace Hakobu.Rendering;

// Small helpers for time-based animation: clamped progress and CSS-like keyframes.
internal static class Motion {
    // Progress 0..1 of an animation that starts at start and runs duration ms.
    public static double Progress(double now, double start, double duration) =>
        duration <= 0 ? 1 : Math.Clamp((now - start) / duration, 0, 1);

    public static bool Running(double now, double start, double duration) => start >= 0 && now >= start && now < start + duration;

    public static float Lerp(float a, float b, double t) => (float)(a + (b - a) * t);

    // Value of a keyframe track at progress t. Like CSS, the easing applies to each segment
    // between two keyframes.
    public static float Key(double t, Easing easing, params (double at, float value)[] frames) {
        if (t <= frames[0].at) {
            return frames[0].value;
        }

        for (int i = 1; i < frames.Length; i++) {
            if (t <= frames[i].at) {
                var (a0, v0) = frames[i - 1];
                var (a1, v1) = frames[i];
                double local = (t - a0) / (a1 - a0);
                return Lerp(v0, v1, easing.Ease(local));
            }
        }
        return frames[^1].value;
    }

    // The CSS default "ease" curve, used by keyframe animations that name no curve.
    public static readonly Easing CssEase = Animation.CubicBezier.Create(.25, .1, .25, 1);
}

// A 2D transform about an origin, applied like CSS: translate, then rotate, then scale.
internal record struct ActorTransform(float Tx = 0, float Ty = 0, float Rotate = 0, float Sx = 1, float Sy = 1, float Alpha = 1, float Brightness = 1) {
    // Not new(): a parameterless struct constructor would zero the scale and alpha.
    public static readonly ActorTransform Identity = new(0, 0, 0, 1, 1, 1, 1);

    public ActorTransform Then(ActorTransform o) => new(Tx + o.Tx, Ty + o.Ty, Rotate + o.Rotate, Sx * o.Sx, Sy * o.Sy, Alpha * o.Alpha, Brightness * o.Brightness);
}
