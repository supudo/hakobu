namespace Hakobu.Services;

// The app's sound effects (documentation/sound-effects.md). File: Resources/Raw/Sfx/sfx_<name>.mp3.
public enum Sound {
    Step, Push, Blocked, BoxOnGoal, BoxOffGoal, Undo, Restart,
    Solved, Best, PackComplete, Stuck, Hint, Achievement, Purchase, SheetOpen,
}

// Plays the sound effects: one place, by name (Sfx.Play(Sound.Push)). Modelled on Mojiri's Audio/Sfx.
// Clips: Resources/Raw/Sfx (made by audio/sfx.py outside the repo, levels set per group; never edited here),
// bundled as Sfx/sfx_<name>.mp3. A missing clip is logged once when loading and stays silent.
// Android: one SoundPool (USAGE_GAME, the media stream), every clip loaded once off the UI thread; nothing at
// media volume 0. iOS: prepared AVAudioPlayers in the Ambient session (the silent switch mutes them, the
// player's own music keeps playing). Windows: no sound.
// Rules:
// - Settings › Sound effects (AppSettings.SoundEffects, default on); turning it off stops what is playing.
// - Rewards (solved, best, pack complete, achievement, purchase) never overlap: Reward starts one when the one
//   before has ended, and the achievement pop-up waits for that (RewardIdleAsync).
// - Blocked plays at most once per 400 ms; a step at most once per walk tile (140 ms), its pitch varied ±3 %.
// - Undo held down: every step plays, quieter after the first few.
// - Nothing in the background: released when the window stops, loaded again when it resumes (App.xaml.cs).
// - Reduce motion doesn't mute sounds.
// Log tag HakobuSfx (adb logcat -s HakobuSfx): loading, and in Debug builds each sound played or skipped and why.
public static partial class Sfx {
    // Clip lengths (ms) after audio/sfx.py (the list's lengths): the reward queue waits for these.
    private static readonly Dictionary<Sound, int> Lengths = new() {
        [Sound.Step] = 120,
        [Sound.Push] = 200,
        [Sound.Blocked] = 150,
        [Sound.BoxOnGoal] = 400,
        [Sound.BoxOffGoal] = 200,
        [Sound.Undo] = 120,
        [Sound.Restart] = 400,
        [Sound.Solved] = 1200,
        [Sound.Best] = 1400,
        [Sound.PackComplete] = 2000,
        [Sound.Stuck] = 400,
        [Sound.Hint] = 500,
        [Sound.Achievement] = 1200,
        [Sound.Purchase] = 1000,
        [Sound.SheetOpen] = 300,
    };

    private const int BlockedEveryMs = 400;
    private const int StepEveryMs = (int)Animation.HakobuDurations.Walk;
    // Undo held down: 380 ms to the first repeat, then every 110 ms (each waits for its animation); steps closer
    // than this count as one run.
    private const int UndoRunMs = 600;
    private const int UndoLoudSteps = 3;
    private const float UndoQuietVolume = .5f;
    // A small gap between two rewards in a row.
    private const int RewardGapMs = 120;

    private static bool _foreground = true;
    private static DateTime _lastBlocked = DateTime.MinValue;
    private static DateTime _lastStep = DateTime.MinValue;
    private static DateTime _lastUndo = DateTime.MinValue;
    private static int _undoRun;
    private static DateTime _rewardEnd = DateTime.MinValue;
    private static readonly Random Jitter = new();

    // Bundled path of a sound: Sfx/sfx_box_on_goal.mp3.
    private static string FileOf(Sound sound) => $"Sfx/sfx_{Snake(sound)}.mp3";

    private static string Snake(Sound sound) =>
        string.Concat(sound.ToString().Select((c, i) => i > 0 && char.IsUpper(c) ? "_" + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString()));

    // Loads every clip (at start, and again after Release). Off the UI thread.
    public static void Load() {
        _foreground = true;
        _ = Task.Run(() => {
            try {
                PlatformLoad();
            } catch (Exception ex) {
                Log($"load failed: {ex.Message}");
            }
        });
    }

    // The app left the foreground: stop and free everything.
    public static void Release() {
        _foreground = false;
        _rewardEnd = DateTime.MinValue;
        try {
            PlatformRelease();
        } catch (Exception ex) {
            Log($"release failed: {ex.Message}");
        }
    }

    // Plays a sound now, unless sounds are off, the app is in the background or the sound's rate limit says no.
    public static void Play(Sound sound) => Play(sound, 1f, 1f);

    private static void Play(Sound sound, float rate, float volume) {
        if (!AppSettings.SoundEffects) {
            Trace($"{Snake(sound)} skipped: sound effects off");
            return;
        }
        if (!_foreground) {
            Trace($"{Snake(sound)} skipped: in the background");
            return;
        }
        var now = DateTime.UtcNow;
        if (sound == Sound.Blocked) {
            if ((now - _lastBlocked).TotalMilliseconds < BlockedEveryMs) {
                Trace("blocked skipped: rate limit");
                return;
            }
            _lastBlocked = now;
        }
        try {
            PlatformPlay(sound, rate, volume);
        } catch (Exception ex) {
            Log($"{Snake(sound)} not played: {ex.Message}");
        }
    }

    // The player walks one tile: never more often than the walk animation, the pitch varied by up to ±3 %.
    public static void Step() {
        var now = DateTime.UtcNow;
        // A little slack, so timer jitter on a 140 ms walk doesn't drop every other step.
        if ((now - _lastStep).TotalMilliseconds < StepEveryMs - 20) {
            Trace("step skipped: rate limit");
            return;
        }
        _lastStep = now;
        Play(Sound.Step, .97f + (float)Jitter.NextDouble() * .06f, 1f);
    }

    // One step back. Held down, every step plays, quieter after the first few.
    public static void Undo() {
        var now = DateTime.UtcNow;
        _undoRun = (now - _lastUndo).TotalMilliseconds < UndoRunMs ? _undoRun + 1 : 0;
        _lastUndo = now;
        Play(Sound.Undo, 1f, _undoRun < UndoLoudSteps ? 1f : UndoQuietVolume);
    }

    // A reward sound (solved, best, pack complete, achievement, purchase): never on top of another reward; it
    // starts when the one playing has ended.
    public static void Reward(Sound sound) {
        if (!AppSettings.SoundEffects || !_foreground) {
            Play(sound);   // logs why it is skipped
            return;
        }
        var now = DateTime.UtcNow;
        var start = _rewardEnd > now ? _rewardEnd : now;
        _rewardEnd = start.AddMilliseconds(Lengths[sound] + RewardGapMs);
        var wait = start - now;
        if (wait <= TimeSpan.Zero) {
            Play(sound);
        } else {
            Trace($"{Snake(sound)} waits {(int)wait.TotalMilliseconds} ms for the reward before it");
            MainThread.BeginInvokeOnMainThread(async () => {
                await Task.Delay(wait);
                Play(sound);
            });
        }
    }

    // Waits until no reward sound is playing (the achievement pop-up shows with its own sound after it).
    public static async Task RewardIdleAsync() {
        if (!AppSettings.SoundEffects) {
            return;
        }
        var wait = _rewardEnd - DateTime.UtcNow;
        if (wait > TimeSpan.Zero) {
            await Task.Delay(wait);
        }
    }

    // Stops every sound playing (sound effects switched off).
    public static void StopAll() {
        _rewardEnd = DateTime.MinValue;
        try {
            PlatformStopAll();
            Log("stopped");
        } catch (Exception ex) {
            Log($"stop failed: {ex.Message}");
        }
    }

    private static void Log(string message) {
#if ANDROID
        Android.Util.Log.Info("HakobuSfx", message);
#else
        System.Diagnostics.Debug.WriteLine($"HakobuSfx {message}");
#endif
    }

    // " (rate 0.98, volume 0.50)" when either is not 1, for the log.
    private static string Detail(float rate, float volume) =>
        rate == 1f && volume == 1f ? "" : $" (rate {rate:0.00}, volume {volume:0.00})";

    // Each sound played or skipped: Debug builds only (a long walk writes a line per tile).
    [System.Diagnostics.Conditional("DEBUG")]
    private static void Trace(string message) => Log(message);

#if ANDROID
    private static Android.Media.SoundPool? _pool;
    private static readonly Dictionary<Sound, int> Ids = [];
    private static readonly HashSet<int> Loaded = [];
    private static readonly HashSet<int> Failed = [];
    private static readonly List<int> Streams = [];
    private static readonly object Gate = new();

    private static void PlatformLoad() {
        lock (Gate) {
            if (_pool is not null) {
                return;
            }
            var pool = new Android.Media.SoundPool.Builder()
                .SetMaxStreams(6)!
                // Game sounds: the media stream and its volume, like other games.
                .SetAudioAttributes(new Android.Media.AudioAttributes.Builder()
                    .SetUsage(Android.Media.AudioUsageKind.Game)!
                    .SetContentType(Android.Media.AudioContentType.Sonification)!
                    .Build())!
                .Build()!;
            pool.LoadComplete += (_, e) => {
                lock (Gate) {
                    if (_pool != pool) {
                        return;
                    }
                    if (e.Status == 0) {
                        Loaded.Add(e.SampleId);
                    } else {
                        Failed.Add(e.SampleId);
                    }
                    if (Loaded.Count + Failed.Count == Ids.Count) {
                        Log($"loaded {Loaded.Count} of {Ids.Count} clips" + (Failed.Count > 0
                            ? $"; not loaded: {string.Join(", ", Ids.Where(i => Failed.Contains(i.Value)).Select(i => Snake(i.Key)))}" : ""));
                    }
                }
            };
            _pool = pool;
            Ids.Clear();
            Loaded.Clear();
            Failed.Clear();
            var missing = new List<string>();
            foreach (var sound in Enum.GetValues<Sound>()) {
                try {
                    using var fd = Platform.AppContext.Assets!.OpenFd(FileOf(sound));
                    Ids[sound] = pool.Load(fd, 1);
                } catch (Java.IO.IOException) {
                    missing.Add(Snake(sound));
                } catch (Exception ex) {
                    Log($"{FileOf(sound)} not loaded: {ex.Message}");
                }
            }
            Log($"loading {Ids.Count} of {Lengths.Count} clips" + (missing.Count > 0 ? $"; missing: {string.Join(", ", missing)}" : ""));
        }
    }

    private static void PlatformRelease() {
        lock (Gate) {
            _pool?.Release();
            _pool = null;
            Ids.Clear();
            Loaded.Clear();
            Failed.Clear();
            Streams.Clear();
        }
        Log("released");
    }

    private static void PlatformPlay(Sound sound, float rate, float volume) {
        Android.Media.SoundPool? pool;
        int id;
        lock (Gate) {
            pool = _pool;
            if (pool is null) {
                Trace($"{Snake(sound)} skipped: not loaded yet");
                return;
            }
            if (!Ids.TryGetValue(sound, out id) || Failed.Contains(id)) {
                Trace($"{Snake(sound)} skipped: missing clip{Detail(rate, volume)}");
                return;
            }
            if (!Loaded.Contains(id)) {
                Trace($"{Snake(sound)} skipped: still loading");
                return;
            }
        }
        // Zero media volume: nothing to play.
        if (Platform.AppContext.GetSystemService(Android.Content.Context.AudioService) is Android.Media.AudioManager audio
            && audio.GetStreamVolume(Android.Media.Stream.Music) == 0) {
            Trace($"{Snake(sound)} skipped: media volume 0{Detail(rate, volume)}");
            return;
        }
        int stream = pool.Play(id, volume, volume, 1, 0, rate);
        lock (Gate) {
            Streams.Add(stream);
            if (Streams.Count > 12) {
                Streams.RemoveAt(0);
            }
        }
        Trace($"{Snake(sound)} played{Detail(rate, volume)}");
    }

    private static void PlatformStopAll() {
        lock (Gate) {
            if (_pool is null) {
                return;
            }
            foreach (int stream in Streams) {
                _pool.Stop(stream);
            }
            Streams.Clear();
        }
    }
#elif IOS || MACCATALYST
    private static readonly Dictionary<Sound, AVFoundation.AVAudioPlayer[]> Players = [];
    // Sounds that can overlap themselves (a walk, a push run): several players for them.
    private static readonly HashSet<Sound> Overlapping = [Sound.Step, Sound.Push, Sound.Undo];
    private static readonly object Gate = new();

    private static void PlatformLoad() {
        // Ambient: muted by the ring / silent switch, mixes with the player's own music.
        var session = AVFoundation.AVAudioSession.SharedInstance();
        session.SetCategory(AVFoundation.AVAudioSessionCategory.Ambient);
        session.SetActive(true, out _);
        lock (Gate) {
            if (Players.Count > 0) {
                return;
            }
            var missing = new List<string>();
            foreach (var sound in Enum.GetValues<Sound>()) {
                string file = FileOf(sound);
                var path = Foundation.NSBundle.MainBundle.PathForResource(Path.GetFileNameWithoutExtension(file), "mp3", "Sfx");
                if (path is null) {
                    missing.Add(Snake(sound));
                    continue;
                }
                int count = Overlapping.Contains(sound) ? 4 : 1;
                var list = new List<AVFoundation.AVAudioPlayer>();
                for (int i = 0; i < count; i++) {
                    var player = AVFoundation.AVAudioPlayer.FromUrl(Foundation.NSUrl.FromFilename(path), out _);
                    if (player is null) {
                        continue;
                    }
                    player.EnableRate = sound == Sound.Step;
                    player.PrepareToPlay();
                    list.Add(player);
                }
                Players[sound] = [.. list];
            }
            Log($"loaded {Players.Count} of {Lengths.Count} clips" + (missing.Count > 0 ? $"; missing: {string.Join(", ", missing)}" : ""));
        }
    }

    private static void PlatformRelease() {
        lock (Gate) {
            foreach (var player in Players.Values.SelectMany(p => p)) {
                player.Stop();
                player.Dispose();
            }
            Players.Clear();
        }
        Log("released");
    }

    private static void PlatformPlay(Sound sound, float rate, float volume) {
        AVFoundation.AVAudioPlayer? player;
        lock (Gate) {
            if (!Players.TryGetValue(sound, out var list) || list.Length == 0) {
                Trace($"{Snake(sound)} skipped: missing clip{Detail(rate, volume)}");
                return;
            }
            player = list.FirstOrDefault(p => !p.Playing) ?? list[0];
        }
        player.Stop();
        player.CurrentTime = 0;
        player.Volume = volume;
        if (player.EnableRate) {
            player.Rate = rate;
        }
        player.Play();
        Trace($"{Snake(sound)} played{Detail(rate, volume)}");
    }

    private static void PlatformStopAll() {
        lock (Gate) {
            foreach (var player in Players.Values.SelectMany(p => p)) {
                if (player.Playing) {
                    player.Stop();
                }
            }
        }
    }
#else
    // Windows: no sound; the calls stay no-ops.
    private static void PlatformLoad() {
    }

    private static void PlatformRelease() {
    }

    private static void PlatformPlay(Sound sound, float rate, float volume) => Trace($"{Snake(sound)} skipped: no sound on this platform");

    private static void PlatformStopAll() {
    }
#endif
}
