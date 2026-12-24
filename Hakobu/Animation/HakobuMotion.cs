// Hakobu motion tokens for .NET MAUI.
// All durations are at 1× speed. The "Animation speed" setting multiplies them by 1.3 (Relaxed) or 0.75 (Brisk).
// When reduce motion is on, replace every slide, lean, bob, ring and hop with a 160–180 ms fade.

namespace Hakobu.Animation;

using Microsoft.Maui.Controls;

/// <summary>CSS-style cubic-bézier easing (x1, y1, x2, y2), solved with Newton–Raphson plus bisection.</summary>
public static class CubicBezier {
    public static Easing Create(double x1, double y1, double x2, double y2) => new(t => Solve(t, x1, y1, x2, y2));

    private static double Solve(double x, double x1, double y1, double x2, double y2) {
        if (x <= 0) {
            return 0;
        }

        if (x >= 1) {
            return 1;
        }

        double t = x;
        for (int i = 0; i < 8; i++) {
            double cx = Bez(t, x1, x2) - x;
            if (Math.Abs(cx) < 1e-6) {
                return Bez(t, y1, y2);
            }

            double d = Deriv(t, x1, x2);
            if (Math.Abs(d) < 1e-6) {
                break;
            }

            t -= cx / d;
        }
        double lo = 0, hi = 1; t = x;
        while (hi - lo > 1e-6) {
            double cx = Bez(t, x1, x2);
            if (cx < x) {
                lo = t;
            } else {
                hi = t;
            }

            t = (lo + hi) / 2;
        }
        return Bez(t, y1, y2);
    }

    private static double Bez(double t, double p1, double p2) => 3 * (1 - t) * (1 - t) * t * p1 + 3 * (1 - t) * t * t * p2 + t * t * t;
    private static double Deriv(double t, double p1, double p2) => 3 * (1 - t) * (1 - t) * p1 + 6 * (1 - t) * t * (p2 - p1) + 3 * t * t * (1 - p2);
}

public static class HakobuEasing {
    /// <summary>Walk, screens, sheets, dialogs, button press.</summary>
    public static readonly Easing Step = CubicBezier.Create(.22, .61, .36, 1);
    /// <summary>Push and box travel.</summary>
    public static readonly Easing Weight = CubicBezier.Create(.45, .05, .3, 1);
    /// <summary>Box from a push (starts 35 ms after the player).</summary>
    public static readonly Easing BoxTravel = CubicBezier.Create(.5, 0, .2, 1);
    /// <summary>Seal, rings, stamps.</summary>
    public static readonly Easing Settle = CubicBezier.Create(.2, .8, .3, 1);
    public static readonly Easing EaseOut = CubicBezier.Create(0, 0, .58, 1);
    /// <summary>Exits (the achievement pop-up leaving): Step mirrored. The board writes (.64, .39, .78, 0); the mirror of Step is this.</summary>
    public static readonly Easing EaseIn = CubicBezier.Create(.64, 0, .78, .39);
    /// <summary>Idle breathing and blink.</summary>
    public static readonly Easing EaseInOut = CubicBezier.Create(.42, 0, .58, 1);
}

public static class HakobuDurations {
    public const uint Walk = 140;            // per tile, 3 px step bob
    public const uint Push = 180;            // player; lean 10° sideways, 6% squash vertically
    public const uint BoxDelay = 35;         // box starts after the player
    public const uint BoxSettle = 200;       // 6% squash on landing, starts at 170 ms
    public const uint Blocked = 100;         // 5 px nudge toward the wall and back
    public const uint BoxOnGoal = 300;       // press 14%, wood → shu red, seal scales in; starts at 190 ms
    public const uint GoalRing = 560;        // one ring to 1.85×, starts at 200 ms
    public const uint Undo = 100;            // reverse of the last move, ease-out
    public const uint UndoRepeatDelay = 380; // hold to repeat
    public const uint UndoRepeatEvery = 110;
    public const uint ArrowRepeatDelay = 300;
    public const uint ArrowRepeatEvery = 150;
    public const uint SolvedGlowStagger = 170; // each box lights up 170 ms after the previous, from 340 ms
    public const uint SolvedGlow = 460;
    public const uint SolvedHop = 900;        // two hops, starts at 300 ms
    public const uint ResultsAfter = 1200;    // Level complete appears after ~1.2 s
    public const uint IdleBreath = 3400;      // 2.5% squash loop
    public const uint IdleBlink = 4800;
    public const uint ScreenPush = 320;       // 24 px slide + fade
    public const uint Sheet = 320;
    public const uint Dialog = 320;           // 60% → 104% → 100%
    public const uint ButtonPress = 120;      // drop 2 px onto its edge, scale 0.97
    public const uint Stamp = 480;            // medal / seal stamp
    public const uint Toggle = 200;
    public const uint CantGoCue = 700;
    public const uint ReducedMotionFade = 170;
    public const double SwipeThreshold = 20;  // px of travel before a swipe moves
    public const uint SwipeRepeatDelay = 280; // holding after a swipe: first repeat, then one tile per walk
    public const uint BoxTravel = 180;        // the box's own slide, after BoxDelay
    public const uint GoalPressDelay = 190;
    public const uint GoalRingDelay = 200;
    public const uint ReducedWalkFade = 160;
    public const uint ReducedPushFade = 180;
    public const uint ReducedCantGoCue = 300;
    public const uint SolvedHopDelay = 300;
    public const uint SolvedGlowDelay = 340;
    public const uint SolvedNextLevelPause = 700; // after the solve animation, before the next level loads
    public const uint Toast = 2600;
    // Reverse mode (design/reverse-mode tokens). A pull is Push's 180 ms with the box BoxDelay late.
    public const uint Grab = 120;             // grab outline fades in, rope draws out from the player
    public const uint ReducedGrab = 160;      // reduce motion: a fade
    public const uint LetGo = 100;            // rope retracts, outline fades
    public const uint TargetRing = 440;       // one ring in the target colour to 1.5×
    public const uint StartReady = 240;       // start square: footprints to the accent, the disc scales in from 80%
    public const uint UndoPullLag = 30;       // undo of a pull: the box goes back first, the player 30 ms later
    public const uint ReverseSolvedBack = 2400; // after a reverse solve, back to Level select at 2.4 s
    public const uint ReverseStarStamp = 450; // then the level's Reverse row stars stamp in
    public const uint AchArrive = 420;        // achievement pop-up: +124 → −8 (230 ms) → 0, Settle; opacity in 150 ms
    public const uint AchBadgePopDelay = 180; // badge 60 % → 112 % → 100 % over 320 ms; haptic here
    public const uint AchBadgePop = 320;
    public const uint AchSparksDelay = 260;   // six sparks fly 30–36 pt out over 520 ms, Ease-out
    public const uint AchSparks = 520;
    public const uint AchHold = 3000;
    public const uint AchLeave = 240;         // +124, Ease-in; fades over the last 120 ms
    public const uint AchQueueGap = 160;      // the next card arrives 160 ms after the last leaves
    public const uint AchReducedFade = 200;   // Reduce motion: fade in 200, hold 3 s, fade out 200
    public const uint TilePulse = 2000;       // current level tile: a goal-red ring grows 6 px and fades, then returns
    public const double TilePulseSpread = 6;
}
