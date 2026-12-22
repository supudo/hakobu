namespace Hakobu.Services;

// The system's reduce-motion setting: iOS Reduce Motion, Android "Remove animations" (animator duration
// scale 0), Windows "Animation effects" off. Read at start and again when the app comes back
// (AppSettings.RefreshSystemMotion); iOS also tells the app when it changes. Platform halves:
// Platforms/*/Services/SystemMotion.*.cs.
public static partial class SystemMotion {
    public static partial bool Reduced();
}
