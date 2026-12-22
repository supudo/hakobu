namespace Hakobu.Services;

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

// What the daily puzzle widget shows (feature-ideas.md idea 3; design/daily-widgets/widgets), written by
// Services/WidgetPublisher. It holds today and the next DailyPick.AheadDays days, worked out when it is written, so a
// widget stays right after midnight without the app: the widget picks the day it is drawn on (WidgetModel.For).
// Small on purpose: no level data, only what the widget draws and the names of the board pictures.
// The iOS widget extension (github/HakobuWidget) reads the same JSON from the App Group: keep its
// HakobuWidget/Snapshot.swift in sync with this file and WidgetModel below.
public sealed class WidgetSnapshot {
    public const int CurrentVersion = 1;

    public int Version { get; set; } = CurrentVersion;
    // "yyyy-MM-ddTHH:mm", local time of writing.
    public string Built { get; set; } = "";
    // Debug builds only ("Widget: next day" in Settings › About): days added to the phone's date. 0 in Release.
    public int DayOffset { get; set; }
    // No pack left to buy: a day with nothing left is "well done", not "more in the Store".
    public bool EveryPackOwned { get; set; }
    // Today first, then the days ahead.
    public List<WidgetDay> Days { get; set; } = [];

    public string ToJson() => JsonSerializer.Serialize(this, WidgetJsonContext.Default.WidgetSnapshot);

    public static WidgetSnapshot? FromJson(string? json) {
        if (string.IsNullOrEmpty(json)) {
            return null;
        }
        try {
            return JsonSerializer.Deserialize(json, WidgetJsonContext.Default.WidgetSnapshot);
        } catch (JsonException) {
            return null;
        }
    }

    public static string DayKey(DateTime day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

// One day. Pack is "" on a day with no unsolved open level left (then only Date and Link are set).
// Number counts from 1, as shown. Title is "" when the level's title is only "<pack name> <number>" (the shipped
// levels' titles), so the widget leaves that line out. FrameLight / FrameDark: the pack theme's board background
// (tbg, "#RRGGBB"); a free pack uses the board style picked in Settings (Theme). Solved and Stars are for today only.
// Picture: the board pictures' base name (Widgets: "<pack>_<number>_<theme>", "_solved" added once solved). iOS: the
// app writes pictures/<Picture>_<small|medium>_<light|dark>.png into the App Group container; Android draws
// <Picture>_<width>x<height>_<light|dark>.png in the app's files folder for the size each widget has.
public sealed class WidgetDay {
    public string Date { get; set; } = "";
    public string Pack { get; set; } = "";
    public string PackName { get; set; } = "";
    public int Number { get; set; }
    public string Title { get; set; } = "";
    public string Theme { get; set; } = "";
    public string FrameLight { get; set; } = "";
    public string FrameDark { get; set; } = "";
    public bool Solved { get; set; }
    public int Stars { get; set; }
    public string Link { get; set; } = "";
    public string Picture { get; set; } = "";

    [JsonIgnore]
    public bool HasLevel => Pack.Length > 0;
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(WidgetSnapshot))]
internal partial class WidgetJsonContext : JsonSerializerContext {
}

// The widget's five states (design: widget_spec.md).
public enum WidgetState {
    Today,       // today's level, not solved yet: the board and Play
    Solved,      // today's level solved: the solved board, stars, "Next puzzle tomorrow"
    AllSolved,   // no unsolved open level, and packs left in the Store
    AllOwned,    // no unsolved open level, and every pack owned: "Well done"
    FirstRun,    // no snapshot yet (the app was never opened), or one too old to have today
}

// The view of a snapshot on one day, worked out when a widget draws (the snapshot can be hours or days old). A
// snapshot that does not reach today (the app not opened for a week) shows the first-run state: "Open Hakobu".
// The links are the design's (widget_spec.md, "What a tap opens"); Hakobu.Core/AppLink reads them.
public sealed record WidgetModel(WidgetState State, DateTime Day, WidgetDay? Level, string Link) {
    public const string HomeLink = "hakobu://home";
    public const string StoreLink = "hakobu://store?from=widget";
    public const string DailyLink = "hakobu://daily";

    public static string PlayLink(string pack, int number) =>
        $"hakobu://play?pack={Uri.EscapeDataString(pack)}&level={number}&from=widget";

    public static WidgetModel For(WidgetSnapshot? snapshot, DateTime now) {
        if (snapshot == null) {
            return new WidgetModel(WidgetState.FirstRun, now.Date, null, HomeLink);
        }
        var today = now.AddDays(snapshot.DayOffset).Date;
        var day = snapshot.Days.FirstOrDefault(d => d.Date == WidgetSnapshot.DayKey(today));
        if (day == null) {
            return new WidgetModel(WidgetState.FirstRun, today, null, HomeLink);
        }
        if (!day.HasLevel) {
            return snapshot.EveryPackOwned
                ? new WidgetModel(WidgetState.AllOwned, today, null, HomeLink)
                : new WidgetModel(WidgetState.AllSolved, today, null, StoreLink);
        }
        return new WidgetModel(day.Solved ? WidgetState.Solved : WidgetState.Today, today, day, day.Link);
    }
}
