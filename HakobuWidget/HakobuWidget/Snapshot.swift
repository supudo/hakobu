import Foundation
import UIKit

// Mirror of Hakobu.Services.WidgetSnapshot, WidgetDay, WidgetState and WidgetModel (C#,
// github/Hakobu/Services/WidgetSnapshot.cs). The MAUI app writes the snapshot as camelCase JSON into the App Group's
// UserDefaults under "snapshot" (Platforms/iOS/Widgets/WidgetBridge.iOS.cs), and the board pictures as PNG files into
// the App Group container (pictures/<picture>_<small|medium>_<light|dark>.png). Keep both sides in sync.

enum App {
    /// Must match WidgetBridge.AppGroupId (C#), Platforms/iOS/WidgetEntitlements.plist and
    /// Config/HakobuWidget.entitlements.
    static let appGroupId = "group.com.supudo.net.apps.Hakobu"

    /// The links of the states without a level (WidgetModel.HomeLink / StoreLink in C#); a level's link comes in the
    /// snapshot (design widget_spec.md, "What a tap opens").
    static let homeURL = URL(string: "hakobu://home")!
    static let storeURL = URL(string: "hakobu://store?from=widget")!
}

struct SnapshotDay: Codable {
    var date = ""                       // yyyy-MM-dd, local time
    var pack = ""                       // "" on a day with no unsolved open level left
    var packName = ""
    var number = 0                      // from 1, as shown
    var title = ""                      // "" when the title is only "<pack name> <number>"
    var theme = ""
    var frameLight = ""                 // the pack theme's board background, "#RRGGBB"
    var frameDark = ""
    var solved = false                  // today only
    var stars = 0                       // today only
    var link = ""
    var picture = ""                    // the board pictures' base name

    var hasLevel: Bool { !pack.isEmpty }

    init() {}

    // Missing keys keep their defaults, so older or newer snapshots still decode.
    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        date = (try? c.decodeIfPresent(String.self, forKey: .date)) ?? ""
        pack = (try? c.decodeIfPresent(String.self, forKey: .pack)) ?? ""
        packName = (try? c.decodeIfPresent(String.self, forKey: .packName)) ?? ""
        number = (try? c.decodeIfPresent(Int.self, forKey: .number)) ?? 0
        title = (try? c.decodeIfPresent(String.self, forKey: .title)) ?? ""
        theme = (try? c.decodeIfPresent(String.self, forKey: .theme)) ?? ""
        frameLight = (try? c.decodeIfPresent(String.self, forKey: .frameLight)) ?? ""
        frameDark = (try? c.decodeIfPresent(String.self, forKey: .frameDark)) ?? ""
        solved = (try? c.decodeIfPresent(Bool.self, forKey: .solved)) ?? false
        stars = (try? c.decodeIfPresent(Int.self, forKey: .stars)) ?? 0
        link = (try? c.decodeIfPresent(String.self, forKey: .link)) ?? ""
        picture = (try? c.decodeIfPresent(String.self, forKey: .picture)) ?? ""
    }
}

struct Snapshot: Codable {
    var version = 1
    var built = ""                      // yyyy-MM-ddTHH:mm, local time
    var dayOffset = 0                   // Debug builds of the app only ("Widget: next day"); 0 in Release
    var everyPackOwned = false
    var days: [SnapshotDay] = []        // today first, then the days ahead

    init() {}

    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        version = (try? c.decodeIfPresent(Int.self, forKey: .version)) ?? 1
        built = (try? c.decodeIfPresent(String.self, forKey: .built)) ?? ""
        dayOffset = (try? c.decodeIfPresent(Int.self, forKey: .dayOffset)) ?? 0
        everyPackOwned = (try? c.decodeIfPresent(Bool.self, forKey: .everyPackOwned)) ?? false
        days = (try? c.decodeIfPresent([SnapshotDay].self, forKey: .days)) ?? []
    }

    static func load() -> Snapshot? {
        guard let json = UserDefaults(suiteName: App.appGroupId)?.string(forKey: "snapshot"),
              let data = json.data(using: .utf8) else {
            return nil
        }
        return try? JSONDecoder().decode(Snapshot.self, from: data)
    }

    /// The placeholder and the widget gallery's sample: the real Hajime level 12 in the Matcha theme (the design's
    /// sample). Its board is the SampleBoard image in Assets.xcassets (drawn by the app), not a file in the App Group.
    static var sample: Snapshot {
        var day = SnapshotDay()
        day.date = dayKey(Date())
        day.pack = "hajime"
        day.packName = "Hajime"
        day.number = 12
        day.theme = "matcha"
        day.frameLight = "#CCD5BA"
        day.frameDark = "#121713"
        day.link = "hakobu://play?pack=hajime&level=12&from=widget"
        var s = Snapshot()
        s.days = [day]
        return s
    }

    static func dayKey(_ date: Date) -> String { dayFormatter.string(from: date) }

    static let dayFormatter: DateFormatter = {
        let f = DateFormatter()
        f.calendar = Calendar(identifier: .gregorian)
        f.locale = Locale(identifier: "en_US_POSIX")
        f.timeZone = .current
        f.dateFormat = "yyyy-MM-dd"
        return f
    }()
}

/// The widget's five states (design widget_spec.md).
enum WidgetState {
    case today      // today's level, not solved yet: the board and Play
    case solved     // today's level solved: the solved board, stars, "Next puzzle tomorrow"
    case allSolved  // no unsolved open level, and packs left in the Store
    case allOwned   // no unsolved open level, and every pack owned: "Well done"
    case firstRun   // no snapshot yet (the app was never opened), or one too old to have today
}

/// The view of a snapshot on one day (WidgetModel.For in C#). A snapshot that does not reach the day (the app not
/// opened for a week) shows the first-run state: "Open Hakobu".
struct WidgetModel {
    let state: WidgetState
    let level: SnapshotDay?
    let url: URL
    let isSample: Bool

    init(_ snapshot: Snapshot?, on date: Date, isSample: Bool = false) {
        self.isSample = isSample
        guard let s = snapshot else {
            state = .firstRun
            level = nil
            url = App.homeURL
            return
        }
        let calendar = Calendar.current
        let day = calendar.date(byAdding: .day, value: s.dayOffset, to: calendar.startOfDay(for: date)) ?? date
        let key = Snapshot.dayKey(day)
        guard let entry = s.days.first(where: { $0.date == key }) else {
            state = .firstRun
            level = nil
            url = App.homeURL
            return
        }
        if !entry.hasLevel {
            state = s.everyPackOwned ? .allOwned : .allSolved
            level = nil
            url = s.everyPackOwned ? App.homeURL : App.storeURL
            return
        }
        state = entry.solved ? .solved : .today
        level = entry
        url = URL(string: entry.link) ?? App.homeURL
    }

    /// The screen reader's one label (design text/widget_strings.json, widget_a11y_*; the same as Android).
    var accessibilityLabel: String {
        switch state {
        case .today:
            let l = level!
            return l.title.isEmpty
                ? String(format: Strings.get("widget_a11y_today_untitled"), l.packName, l.number)
                : String(format: Strings.get("widget_a11y_today"), l.packName, l.number, l.title)
        case .solved:
            let l = level!
            return String(format: Strings.get("widget_a11y_solved"), l.packName, l.number, l.stars)
        case .allSolved:
            return Strings.get("widget_a11y_all_solved")
        case .allOwned:
            return Strings.get("widget_a11y_all_owned")
        case .firstRun:
            return Strings.get("widget_a11y_first_run")
        }
    }
}

/// The design's strings (en.lproj / bg.lproj Widget.strings, written by tools/make_widget_res.py).
enum Strings {
    static func get(_ key: String) -> String {
        NSLocalizedString(key, tableName: "Widget", comment: "")
    }

    static func level(_ number: Int) -> String { String(format: get("widget_level"), number) }
}

/// A board picture the app wrote into the App Group container.
enum Pictures {
    enum Size: String {
        case small
        case medium
    }

    static func board(_ level: SnapshotDay, size: Size, dark: Bool) -> UIImage? {
        guard !level.picture.isEmpty,
              let root = FileManager.default.containerURL(forSecurityApplicationGroupIdentifier: App.appGroupId) else {
            return nil
        }
        let name = "\(level.picture)_\(size.rawValue)_\(dark ? "dark" : "light").png"
        let url = root.appendingPathComponent("pictures").appendingPathComponent(name)
        return UIImage(contentsOfFile: url.path)
    }
}
