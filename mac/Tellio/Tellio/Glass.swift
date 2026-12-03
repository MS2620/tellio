import SwiftUI

/// Panels, headings and text sizes for the Mac. The names match the iPhone's Glass.swift, so
/// the screens both apps share use these here.

extension View {
    /// A panel behind grouped rows and cards. Real glass is kept for controls that float over
    /// the page, as in other Mac apps.
    func glassPanel(cornerRadius: CGFloat = 14) -> some View {
        let shape = RoundedRectangle(cornerRadius: min(cornerRadius, 14), style: .continuous)
        return background(.white.opacity(0.1), in: shape)
            .overlay { shape.strokeBorder(.white.opacity(0.08)).allowsHitTesting(false) }
    }

    /// The window already has Tellio's background.
    func appBackground() -> some View { self }
}

/// macOS's own sizes for these are 10 to 13 points, too small for the iPhone's rows and cards.
extension Font {
    static var largeTitle: Font { .system(size: 28) }
    static var title2: Font { .system(size: 19) }
    static var title3: Font { .system(size: 16) }
    static var subheadline: Font { .system(size: 13) }
    static var footnote: Font { .system(size: 12) }
    static var caption: Font { .system(size: 12) }
    static var caption2: Font { .system(size: 11) }
}

/// A small heading above a panel.
struct SectionHeader: View {
    let title: String

    init(_ title: String) { self.title = title }

    var body: some View {
        Text(title.localizedUI)
            .font(.system(size: 12, weight: .bold))
            .foregroundStyle(.secondary)
            .padding(.horizontal, 14)
            .frame(maxWidth: .infinity, alignment: .leading)
            .accessibilityAddTraits(.isHeader)
    }
}

/// Lifts a card a little under the pointer.
struct HoverLift: ViewModifier {
    @State private var hovering = false

    func body(content: Content) -> some View {
        content
            .scaleEffect(hovering ? 1.03 : 1)
            .shadow(color: .black.opacity(hovering ? 0.4 : 0), radius: 15, y: 10)
            .animation(.easeOut(duration: 0.15), value: hovering)
            .onHover { hovering = $0 }
    }
}
