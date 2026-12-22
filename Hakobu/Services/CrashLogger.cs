namespace Hakobu.Services;

using System.Text;

// Saves crashes on the device (feature-ideas.md item 20), from Pixelffector's CrashLogger. On iOS the system crash
// report shows only the runtime's native frames for a .NET exception, never the managed type, message and stack
// trace, so the app writes them itself. Nothing is ever sent: Home offers the report once on the next launch, and it
// leaves the phone only in an email the player sends (Services/Feedback).
//
// crash.log in the app data folder (not in the backup: Platforms/Android/Resources/xml/backup_rules.xml) keeps the last
// MaxCrashes crashes, newest last, at most MaxBytes. Each has the time, app version and build, OS version, device model
// and the screen that was open, then the exception with its stack trace and inner exceptions. Nothing personal: no
// progress, no account names. The logger never throws.
public static class CrashLogger {
    public const int MaxCrashes = 3;
    public const int MaxBytes = 64 * 1024;
    // A crash is offered again after "Not now" on this many later launches, then no more.
    public const int MaxReasks = 2;

    private const string Separator = "===== Hakobu crash =====";
    private const string HandledKey = "crash_handled";      // the id (time) of the newest crash already dealt with
    private const string AsksKey = "crash_asks";            // "<id>|<count>": how often the newest crash was offered
    private const string DontAskKey = "crash_dont_ask";
    private const string Closed = "The app closed.";

    private static readonly object Gate = new();
    private static Exception? _lastWritten;

    private static string LogPath => Path.Combine(FileSystem.Current.AppDataDirectory, "crash.log");

    // The screen that was open (AppShell sets it after each navigation).
    public static string Screen { get; set; } = "";

    // In MauiProgram, before anything else.
    public static void Install() {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Write(e.ExceptionObject as Exception ?? new Exception(e.ExceptionObject?.ToString() ?? "Unknown"));
        // Does not end the app, but it is a bug worth seeing.
        TaskScheduler.UnobservedTaskException += (_, e) => {
            Write(e.Exception, ended: false);
            e.SetObserved();
        };
#if ANDROID
        // A crash on the UI thread reaches this before AppDomain sees it.
        Android.Runtime.AndroidEnvironment.UnhandledExceptionRaiser += (_, e) => Write(e.Exception);
#elif IOS
        // A managed exception that would cross into Objective-C code.
        ObjCRuntime.Runtime.MarshalManagedException += (_, e) => Write(e.Exception);
#endif
    }

    public static bool HasLog => SafeRead() is { Length: > 0 };

    // The whole log, or null when there is none.
    public static string? Read() => SafeRead() is { Length: > 0 } text ? text : null;

    // Home asks once per new crash, unless the player said "Don't ask".
    public static bool ShouldOffer {
        get {
            if (Preferences.Default.Get(DontAskKey, false) || NewestId() is not { } id) {
                return false;
            }
            return Preferences.Default.Get(HandledKey, "") != id;
        }
    }

    // The crash was offered: "Not now" asks again on the next launch, at most MaxReasks more times.
    public static void Offered(bool later) {
        if (NewestId() is not { } id) {
            return;
        }
        var stored = Preferences.Default.Get(AsksKey, "").Split('|');
        int asks = (stored.Length == 2 && stored[0] == id && int.TryParse(stored[1], out int n) ? n : 0) + 1;
        if (!later || asks > MaxReasks) {
            Preferences.Default.Set(HandledKey, id);
            Preferences.Default.Remove(AsksKey);
        } else {
            Preferences.Default.Set(AsksKey, $"{id}|{asks}");
        }
    }

    // "Don't ask": the log is kept (Send feedback can still attach it), the question never comes again.
    public static void StopAsking() {
        Preferences.Default.Set(DontAskKey, true);
        Offered(later: false);
    }

    // A copy of the log in the cache, for an email attachment.
    public static string? CopyForSending() {
        try {
            if (Read() is not { } text) {
                return null;
            }
            string path = Path.Combine(FileSystem.Current.CacheDirectory, "hakobu-crash-report.txt");
            File.WriteAllText(path, text);
            return path;
        } catch {
            return null;
        }
    }

    // "Hakobu 1.0 (1), Android 14, samsung SM-A515F": no personal details.
    public static string DeviceLine() {
        try {
            return $"Hakobu {AppInfo.Current.VersionString} ({AppInfo.Current.BuildString}), {DeviceInfo.Current.Platform} {DeviceInfo.Current.VersionString}, "
                + $"{DeviceInfo.Current.Manufacturer} {DeviceInfo.Current.Model}";
        } catch {
            return "Hakobu";
        }
    }

    // The newest crash that closed the app: its first line (the time it was written) is its id.
    private static string? NewestId() {
        var text = SafeRead();
        if (string.IsNullOrEmpty(text)) {
            return null;
        }
        foreach (var crash in text.Split(Separator, StringSplitOptions.RemoveEmptyEntries).Reverse()) {
            var lines = crash.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length > 4 && lines[3].Trim() == Closed) {
                return lines[0].Trim();
            }
        }
        return null;
    }

    private static string? SafeRead() {
        try {
            return File.Exists(LogPath) ? File.ReadAllText(LogPath) : null;
        } catch {
            return null;
        }
    }

    // Appends one crash and keeps the newest MaxCrashes within MaxBytes.
    private static void Write(Exception exception, bool ended = true) {
        try {
            lock (Gate) {
                // The same exception often comes through two hooks.
                if (ReferenceEquals(exception, _lastWritten)) {
                    return;
                }
                _lastWritten = exception;
                var entry = new StringBuilder();
                entry.Append(Separator).Append('\n');
                entry.Append(DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss.fff 'UTC'", System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
                entry.Append(DeviceLine()).Append('\n');
                entry.Append("Screen: ").Append(string.IsNullOrEmpty(Screen) ? "?" : Screen).Append('\n');
                entry.Append(ended ? Closed : "Not observed (the app went on).").Append('\n');
                string details = exception.ToString();
                // One huge stack trace must not push out the others.
                int room = MaxBytes / MaxCrashes - entry.Length - 64;
                if (details.Length > room) {
                    details = details[..Math.Max(0, room)] + "\n[…]";
                }
                entry.Append(details).Append("\n\n");

                var crashes = (SafeRead() ?? "").Split(Separator, StringSplitOptions.RemoveEmptyEntries)
                    .Select(c => Separator + c)
                    .Where(c => c.Length > Separator.Length + 1)
                    .ToList();
                crashes.Add(entry.ToString());
                while (crashes.Count > MaxCrashes || (crashes.Count > 1 && crashes.Sum(c => Encoding.UTF8.GetByteCount(c)) > MaxBytes)) {
                    crashes.RemoveAt(0);
                }
                File.WriteAllText(LogPath, string.Concat(crashes));
            }
        } catch {
            // Nothing more useful to do: the original crash goes on as it would have.
        }
    }
}
