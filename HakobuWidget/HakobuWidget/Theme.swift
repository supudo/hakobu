import SwiftUI
import WidgetKit

// The widget's tokens (design/daily-widgets/widgets/widget_spec.md, the Matcha & Shu colours): the same values as
// the Android widget's widget_colors.xml (github/tools/make_widget_res.py). Light and dark follow the system; in
// tinted and clear mode (iOS 18) the system takes over the colours (see the .widgetAccentable() groups in the views).

extension Color {
    init(hex: UInt32, opacity: Double = 1) {
        self.init(red: Double((hex >> 16) & 0xFF) / 255, green: Double((hex >> 8) & 0xFF) / 255,
                  blue: Double(hex & 0xFF) / 255, opacity: opacity)
    }

    /// "#RRGGBB" from the snapshot; nil when it is not one.
    init?(hexString: String) {
        let digits = hexString.hasPrefix("#") ? String(hexString.dropFirst()) : hexString
        guard digits.count == 6, let value = UInt32(digits, radix: 16) else {
            return nil
        }
        self.init(hex: value)
    }
}

struct Palette {
    let dark: Bool
    let surface: Color      // widget background
    let surface2: Color     // the board frame when every level is solved
    let text: Color
    let muted: Color
    let cta: Color          // the Play pill
    let btn: Color          // the Store pill
    let btnIcon: Color
    let btnLine: Color
    let chip: Color         // the chip at the bottom of the small frame (surface at 92 %)
    let firstFrame: Color   // the first-run frame: Matcha's board background

    init(_ scheme: ColorScheme) {
        dark = scheme == .dark
        surface = Color(hex: dark ? 0x222622 : 0xF8F9F2)
        surface2 = Color(hex: dark ? 0x1A1E1A : 0xEEF0E4)
        text = Color(hex: dark ? 0xEEF0E6 : 0x232A24)
        muted = Color(hex: dark ? 0xA3A99F : 0x4D5A4B)
        cta = Color(hex: 0xA83F33)
        btn = Color(hex: dark ? 0x1F2822 : 0xF4F1E6)
        btnIcon = Color(hex: dark ? 0xB9D3A8 : 0x3E5640)
        btnLine = dark ? Color(hex: 0xB9D3A8, opacity: 0x2E / 255.0) : Color(hex: 0x3E5640, opacity: 0x38 / 255.0)
        chip = Color(hex: dark ? 0x222622 : 0xF8F9F2, opacity: 0.92)
        firstFrame = Color(hex: dark ? 0x121713 : 0xCCD5BA)
    }

    /// A level's board frame: its pack theme's background.
    func frame(_ level: SnapshotDay) -> Color {
        Color(hexString: dark ? level.frameDark : level.frameLight) ?? firstFrame
    }
}

/// The two app fonts (Info.plist UIAppFonts): M PLUS Rounded 1c ExtraBold (PostScript name RoundedMplus1c-ExtraBold)
/// for titles and numbers, Atkinson Hyperlegible for the rest.
enum Fonts {
    static func rounded(_ size: CGFloat) -> Font { .custom("RoundedMplus1c-ExtraBold", size: size) }
    static func regular(_ size: CGFloat) -> Font { .custom("AtkinsonHyperlegible-Regular", size: size) }
    static func bold(_ size: CGFloat) -> Font { .custom("AtkinsonHyperlegible-Bold", size: size) }
}

enum Metrics {
    static let padding: CGFloat = 12
    static let frameRadius: CGFloat = 10      // widget radius − 12 (spec)
    static let air: CGFloat = 6               // inside the frame, around the board (the app draws it into the picture)
    static let chipRoom: CGFloat = 22         // kept free under the small solved board
}

extension Image {
    /// The board picture and the mascot in tinted and clear mode (iOS 18): desaturated (spec "iOS 18 tinted and
    /// clear"); a no-op before. widgetAccentedRenderingMode is an Image modifier, so this goes after resizable()
    /// and before scaledToFit / frame.
    @ViewBuilder
    func pictureRendering() -> some View {
        if #available(iOS 18.0, *) {
            self.widgetAccentedRenderingMode(.desaturated)
        } else {
            self
        }
    }
}

/// Earned and missed stars (design decision 2: a filled disc or a dashed ring). In full colour the coloured art; in
/// tinted, clear and on the lock screen the template art in the system's tint.
struct Stars: View {
    let earned: Int
    let size: CGFloat
    let spacing: CGFloat
    @Environment(\.widgetRenderingMode) private var mode

    var body: some View {
        HStack(spacing: spacing) {
            ForEach(0..<2, id: \.self) { i in
                star(on: i < earned)
                    .frame(width: size, height: size)
            }
        }
        .widgetAccentable()
        .accessibilityHidden(true)
    }

    private func star(on: Bool) -> some View {
        let full = mode == .fullColor
        let name = on ? (full ? "StarOn" : "StarOnTemplate") : (full ? "StarOff" : "StarOffTemplate")
        return Image(name).resizable().scaledToFit()
    }
}

/// The solved mark: the crate with the seal and check (design decision 2).
struct SolvedMark: View {
    let size: CGFloat
    @Environment(\.widgetRenderingMode) private var mode

    var body: some View {
        Image(mode == .fullColor ? "SolvedMark" : "SolvedMarkTemplate")
            .resizable()
            .scaledToFit()
            .frame(width: size, height: size)
            .widgetAccentable()
            .accessibilityHidden(true)
    }
}

/// The mascot: resting (every level solved) or pushing a crate (first run), light and dark art from the catalog.
struct Mascot: View {
    let pose: String    // "MascotRest" or "MascotPush"
    let width: CGFloat
    let height: CGFloat

    var body: some View {
        Image(pose)
            .resizable()
            .pictureRendering()
            .scaledToFit()
            .frame(width: width, height: height)
            .accessibilityHidden(true)
    }
}

/// The board frame: the pack theme's fill with radius 10; white at 8 % in tinted and clear mode.
struct FrameFill: View {
    let color: Color
    @Environment(\.widgetRenderingMode) private var mode

    var body: some View {
        RoundedRectangle(cornerRadius: Metrics.frameRadius, style: .continuous)
            .fill(mode == .fullColor ? color : Color.white.opacity(0.08))
    }
}
