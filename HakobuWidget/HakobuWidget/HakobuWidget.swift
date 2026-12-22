import SwiftUI
import WidgetKit

// The daily puzzle widget (feature-ideas.md idea 3; design/daily-widgets/widgets: README.md, widget_spec.md and the
// mockups in mockups/ios, ios_lock and ios_tinted_clear). One unsolved level a day: its board, and a tap that opens it.
// Families: home screen small and medium, lock screen rectangular. Five states (WidgetState in Snapshot.swift), one
// tap target each (widgetURL; the pills only show it). The same data and links as the Android widget
// (github/Hakobu/Platforms/Android/Widgets/DailyWidget.Android.cs).

struct Entry: TimelineEntry {
    let date: Date
    let model: WidgetModel
}

struct Provider: TimelineProvider {
    func placeholder(in context: Context) -> Entry {
        Entry(date: .now, model: WidgetModel(Snapshot.sample, on: .now, isSample: true))
    }

    // The widget gallery always shows the sample (Hajime 12, Matcha); elsewhere the app's snapshot.
    func getSnapshot(in context: Context, completion: @escaping (Entry) -> Void) {
        if context.isPreview {
            completion(placeholder(in: context))
            return
        }
        completion(Entry(date: .now, model: WidgetModel(Snapshot.load(), on: .now)))
    }

    // The app can't ask for a reload (.NET for iOS has no WidgetKit bindings, README "Data from the app"), so the
    // timeline has an entry for now and for each coming midnight the snapshot covers (today and the days ahead), and
    // asks for a new timeline every 30 minutes to pick up a new snapshot (a solve, a purchase, a new board style).
    func getTimeline(in context: Context, completion: @escaping (Timeline<Entry>) -> Void) {
        let snapshot = Snapshot.load()
        let now = Date.now
        let calendar = Calendar.current
        var entries = [Entry(date: now, model: WidgetModel(snapshot, on: now))]
        var midnight = calendar.startOfDay(for: now)
        for _ in 0..<max(1, snapshot?.days.count ?? 1) {
            midnight = calendar.date(byAdding: .day, value: 1, to: midnight)!
            entries.append(Entry(date: midnight, model: WidgetModel(snapshot, on: midnight)))
        }
        completion(Timeline(entries: entries, policy: .after(now.addingTimeInterval(30 * 60))))
    }
}

// MARK: - Board frame

/// The board frame of the small and medium widgets: the board picture the app drew for this size (6 of air already
/// inside it), the solved mark and the small size's chip, or the mascot of the states without a level.
struct BoardFrame: View {
    let model: WidgetModel
    let size: Pictures.Size
    let palette: Palette

    private var small: Bool { size == .small }

    var body: some View {
        GeometryReader { geometry in
            ZStack {
                FrameFill(color: fill)
                content(width: geometry.size.width)
            }
        }
        .clipShape(RoundedRectangle(cornerRadius: Metrics.frameRadius, style: .continuous))
    }

    private var fill: Color {
        switch model.state {
        case .today, .solved:
            return model.level.map(palette.frame) ?? palette.firstFrame
        case .allSolved, .allOwned:
            return palette.surface2
        case .firstRun:
            return palette.firstFrame
        }
    }

    @ViewBuilder
    private func content(width: CGFloat) -> some View {
        switch model.state {
        case .today:
            board
                .frame(maxWidth: .infinity, maxHeight: .infinity)
        case .solved:
            board
                .frame(maxWidth: .infinity, maxHeight: .infinity)
                .overlay(alignment: .topTrailing) {
                    SolvedMark(size: small ? 26 : 30)
                        .padding(6)
                }
                .overlay(alignment: .bottom) {
                    if small {
                        // Design decision 6: the short text when the frame is under 125 wide
                        Chip(text: Strings.get(width < 125 ? "widget_next_tomorrow_short" : "widget_next_tomorrow"),
                             play: false, palette: palette)
                    }
                }
        case .allSolved, .allOwned:
            VStack(spacing: 4) {
                Mascot(pose: "MascotRest", width: small ? 50 : 70, height: small ? 56 : 78)
                if small {
                    Text(Strings.get("widget_all_solved"))
                        .font(Fonts.bold(12))
                        .foregroundStyle(palette.text)
                        .lineLimit(1)
                    Text(Strings.get(model.state == .allOwned ? "widget_well_done" : "widget_more_short"))
                        .font(Fonts.regular(11))
                        .foregroundStyle(palette.muted)
                        .lineLimit(1)
                }
            }
            .widgetAccentable()
            .padding(.horizontal, 6)
        case .firstRun:
            Mascot(pose: "MascotPush", width: min(96, width - 20), height: 58)
                .offset(y: small ? -10 : 0)
                .frame(maxWidth: .infinity, maxHeight: .infinity)
                .overlay(alignment: .bottom) {
                    if small {
                        Chip(text: Strings.get("widget_open"), play: true, palette: palette)
                    }
                }
        }
    }

    @ViewBuilder
    private var board: some View {
        if model.isSample {
            // The sample's board (Assets.xcassets/SampleBoard), drawn by the app without the air
            Image("SampleBoard")
                .resizable()
                .interpolation(.high)
                .pictureRendering()
                .scaledToFit()
                .padding(Metrics.air)
        } else if let level = model.level, let image = Pictures.board(level, size: size, dark: palette.dark) {
            // Drawn by the app for this frame's size in pixels, so it fits without scaling
            Image(uiImage: image)
                .resizable()
                .interpolation(.high)
                .pictureRendering()
                .scaledToFit()
        }
    }
}

/// The chip at the bottom of the small frame: inset 4, height 20, radius frame − 6.
struct Chip: View {
    let text: String
    let play: Bool
    let palette: Palette

    var body: some View {
        HStack(spacing: 6) {
            if play {
                Image("PlayGlyph")
                    .renderingMode(.template)
                    .resizable()
                    .scaledToFit()
                    .frame(width: 9, height: 9)
            }
            Text(text)
                .font(Fonts.regular(11))
                .lineLimit(1)
        }
        .foregroundStyle(palette.text)
        .padding(.horizontal, 6)
        .frame(maxWidth: .infinity)
        .frame(height: 20)
        .background(RoundedRectangle(cornerRadius: Metrics.frameRadius - 6, style: .continuous).fill(palette.chip))
        .widgetAccentable()
        .padding(4)
    }
}

// MARK: - Small

struct SmallView: View {
    let model: WidgetModel
    let palette: Palette

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack(spacing: 4) {
                Text(Strings.get("widget_daily"))
                    .font(Fonts.rounded(15))
                    .foregroundStyle(palette.text)
                    .lineLimit(1)
                    .layoutPriority(1)
                Spacer(minLength: 6)
                if let level = model.level {
                    if model.state == .solved {
                        Stars(earned: level.stars, size: 15, spacing: 4)
                    } else {
                        Text(level.packName)
                            .font(Fonts.bold(12))
                            .foregroundStyle(palette.muted)
                            .lineLimit(1)
                        Text("\(level.number)")
                            .font(Fonts.rounded(13))
                            .foregroundStyle(palette.text)
                            .lineLimit(1)
                            .layoutPriority(1)
                    }
                }
            }
            .frame(height: 18)
            .widgetAccentable()
            BoardFrame(model: model, size: .small, palette: palette)
        }
        .padding(Metrics.padding)
    }
}

// MARK: - Medium

struct MediumView: View {
    let model: WidgetModel
    let palette: Palette

    var body: some View {
        HStack(spacing: 14) {
            BoardFrame(model: model, size: .medium, palette: palette)
                .aspectRatio(1, contentMode: .fit)
            VStack(alignment: .leading, spacing: 0) {
                Text(Strings.get("widget_daily"))
                    .font(Fonts.rounded(15))
                    .foregroundStyle(palette.text)
                    .frame(height: 18)
                if let level = model.level {
                    Text(level.packName)
                        .font(Fonts.bold(13))
                        .foregroundStyle(palette.muted)
                        .frame(height: 17)
                }
                Spacer(minLength: 4)
                column
            }
            .lineLimit(1)
            .frame(maxWidth: .infinity, alignment: .leading)
            .widgetAccentable()
        }
        .padding(Metrics.padding)
    }

    @ViewBuilder
    private var column: some View {
        switch model.state {
        case .today, .solved:
            let level = model.level!
            Text(Strings.level(level.number))
                .font(Fonts.rounded(20))
                .foregroundStyle(palette.text)
            if !level.title.isEmpty {
                Text(level.title)
                    .font(Fonts.regular(14))
                    .foregroundStyle(palette.text)
            }
            if model.state == .today {
                PlayPill(palette: palette)
                    .padding(.top, 10)
            } else {
                HStack(spacing: 6) {
                    Stars(earned: level.stars, size: 18, spacing: 4)
                    Text(Strings.get("widget_solved"))
                        .font(Fonts.bold(13))
                        .foregroundStyle(palette.text)
                }
                .padding(.top, 8)
                Text(Strings.get("widget_next_tomorrow"))
                    .font(Fonts.regular(13))
                    .foregroundStyle(palette.muted)
            }
        case .allSolved:
            Text(Strings.get("widget_all_solved"))
                .font(Fonts.rounded(17))
                .foregroundStyle(palette.text)
                .lineLimit(2)
            Text(Strings.get("widget_more_long"))
                .font(Fonts.regular(13))
                .foregroundStyle(palette.muted)
                .lineLimit(2)
            StorePill(palette: palette)
                .padding(.top, 10)
        case .allOwned:
            Text(Strings.get("widget_well_done"))
                .font(Fonts.rounded(17))
                .foregroundStyle(palette.text)
            Text(Strings.get("widget_well_done_body"))
                .font(Fonts.regular(13))
                .foregroundStyle(palette.muted)
                .lineLimit(2)
        case .firstRun:
            // No pill: the whole widget is the button (design decision 4)
            Text(Strings.get("widget_open"))
                .font(Fonts.rounded(20))
                .foregroundStyle(palette.text)
            Text(Strings.get("widget_first_body"))
                .font(Fonts.regular(13))
                .foregroundStyle(palette.muted)
        }
    }
}

/// Play: height 34, radius 17, padding 14 left and 16 right, `cta` fill, the play glyph 12 and "Play" in white.
struct PlayPill: View {
    let palette: Palette

    var body: some View {
        HStack(spacing: 8) {
            Image("PlayGlyph")
                .renderingMode(.template)
                .resizable()
                .scaledToFit()
                .frame(width: 12, height: 12)
            Text(Strings.get("widget_play"))
                .font(Fonts.rounded(15))
        }
        .foregroundStyle(.white)
        .padding(.leading, 14)
        .padding(.trailing, 16)
        .frame(height: 34)
        .background(Capsule().fill(palette.cta))
    }
}

/// Store: the app's quiet button (`btn` fill, `btnLine` inner line, bag glyph and "Store" in `btnIcon`).
struct StorePill: View {
    let palette: Palette

    var body: some View {
        HStack(spacing: 8) {
            Image("StoreGlyph")
                .renderingMode(.template)
                .resizable()
                .scaledToFit()
                .frame(width: 14, height: 14)
            Text(Strings.get("widget_store"))
                .font(Fonts.rounded(15))
        }
        .foregroundStyle(palette.btnIcon)
        .padding(.leading, 14)
        .padding(.trailing, 16)
        .frame(height: 34)
        .background(Capsule().fill(palette.btn))
        .overlay(Capsule().strokeBorder(palette.btnLine, lineWidth: 1))
    }
}

// MARK: - Lock screen

/// Three lines in the system's tint (spec "Lock screen"): the box glyph and a bold line, then two lines at 72 %.
struct LockView: View {
    let model: WidgetModel

    var body: some View {
        VStack(alignment: .leading, spacing: 1) {
            HStack(spacing: 5) {
                Image(glyph)
                    .renderingMode(.template)
                    .resizable()
                    .scaledToFit()
                    .frame(width: 15, height: 15)
                Text(line1).font(Fonts.bold(15))
            }
            .widgetAccentable()
            if !line2.isEmpty {
                Text(line2)
                    .font(Fonts.regular(14))
                    .opacity(0.72)
            }
            line3
                .opacity(0.72)
        }
        .lineLimit(1)
        .frame(maxWidth: .infinity, alignment: .leading)
    }

    private var daily: String { Strings.get("widget_daily") }

    private var levelName: String {
        model.level.map { "\($0.packName) \($0.number)" } ?? ""
    }

    private var glyph: String {
        model.state == .today || model.state == .firstRun ? "BoxGlyph" : "BoxGlyphSolved"
    }

    private var line1: String {
        switch model.state {
        case .today: return "\(daily) · \(levelName)"
        case .solved: return "\(daily) · \(Strings.get("widget_solved"))"
        case .allSolved, .allOwned: return daily
        case .firstRun: return "Hakobu"
        }
    }

    private var line2: String {
        switch model.state {
        case .today: return model.level?.title ?? ""
        case .solved: return Strings.get("widget_next_tomorrow")
        case .allSolved, .allOwned: return Strings.get("widget_all_solved")
        case .firstRun: return Strings.get("widget_open")
        }
    }

    @ViewBuilder
    private var line3: some View {
        switch model.state {
        case .today:
            EmptyView()
        case .solved:
            HStack(spacing: 5) {
                Stars(earned: model.level?.stars ?? 0, size: 12, spacing: 3)
                Text(levelName).font(Fonts.regular(14))
            }
        case .allSolved:
            Text(Strings.get("widget_more_short")).font(Fonts.regular(14))
        case .allOwned:
            Text(Strings.get("widget_well_done")).font(Fonts.regular(14))
        case .firstRun:
            Text(Strings.get("widget_lock_first")).font(Fonts.regular(14))
        }
    }
}

// MARK: - Widget

struct DailyWidgetView: View {
    @Environment(\.widgetFamily) private var family
    @Environment(\.colorScheme) private var scheme
    let entry: Entry

    var body: some View {
        let palette = Palette(scheme)
        Group {
            switch family {
            case .accessoryRectangular:
                LockView(model: entry.model)
            case .systemMedium:
                MediumView(model: entry.model, palette: palette)
            default:
                SmallView(model: entry.model, palette: palette)
            }
        }
        // Widgets keep their layout at the largest text sizes (spec "Largest text size")
        .dynamicTypeSize(...DynamicTypeSize.xLarge)
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(entry.model.accessibilityLabel)
        .containerBackground(for: .widget) {
            if family == .accessoryRectangular {
                Color.clear
            } else {
                palette.surface
            }
        }
        // One tap target per state (design decision 3)
        .widgetURL(entry.model.url)
    }
}

struct DailyWidget: Widget {
    var body: some WidgetConfiguration {
        StaticConfiguration(kind: "Daily", provider: Provider()) { entry in
            DailyWidgetView(entry: entry)
        }
        .configurationDisplayName(Strings.get("widget_picker_name"))
        .description(Strings.get("widget_picker_desc"))
        .supportedFamilies([.systemSmall, .systemMedium, .accessoryRectangular])
        // The spec's padding is 12 on every side, not the system's margins
        .contentMarginsDisabled()
    }
}

@main
struct HakobuWidgets: WidgetBundle {
    var body: some Widget {
        DailyWidget()
    }
}
