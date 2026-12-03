import SwiftUI

/// iPhone-only calls in the screens this app shares with the iPhone, so they compile here.
/// Most do nothing: the Mac has no on-screen keyboard, large titles or Edit button.

enum UIKeyboardType { case `default`, URL, emailAddress, numberPad }
enum TextCapitalization { case never, words, characters }
enum PageTitleMode { case automatic, inline }

extension View {
    func keyboardType(_ type: UIKeyboardType) -> some View { self }
    func textInputAutocapitalization(_ mode: TextCapitalization?) -> some View { self }
    /// The size is for sheets that only hold a list, which would be tiny on the Mac.
    func navigationBarTitleDisplayMode(_ mode: PageTitleMode) -> some View { frame(minWidth: 420, minHeight: 360) }
}

extension ToolbarItemPlacement {
    static var topBarTrailing: ToolbarItemPlacement { .primaryAction }
}

/// Where the iPhone puts a page's own search field. On the Mac it goes at the top of the page: the
/// toolbar already has one, and a second makes the app crash.
enum PageSearchPlacement {
    enum DrawerMode { case always, automatic }
    case navigationBarDrawer(displayMode: DrawerMode)
}

extension View {
    func searchable(text: Binding<String>, placement: PageSearchPlacement, prompt: LocalizedStringKey) -> some View {
        modifier(PageSearch(text: text, prompt: prompt))
    }

    func searchable(text: Binding<String>, prompt: LocalizedStringKey) -> some View {
        modifier(PageSearch(text: text, prompt: prompt))
    }
}

private struct PageSearch: ViewModifier {
    @Binding var text: String
    let prompt: LocalizedStringKey

    func body(content: Content) -> some View {
        content.safeAreaBar(edge: .top) {
            HStack(spacing: 8) {
                Image(systemName: "magnifyingglass").foregroundStyle(.secondary)
                TextField(prompt, text: $text).textFieldStyle(.plain)
            }
            .font(.system(size: 13))
            .padding(.horizontal, 12)
            .frame(height: 32)
            .glassEffect(in: .capsule)
            .padding(.horizontal, 20)
            .padding(.vertical, 8)
        }
    }
}

/// Lists on the Mac can always be reordered by dragging.
struct EditButton: View {
    var body: some View { EmptyView() }
}

enum EditMode { case active, inactive }

extension EnvironmentValues {
    @Entry var editMode: Binding<EditMode>? = nil
}

@MainActor
final class UIPasteboard {
    static let general = UIPasteboard()

    var string: String? {
        didSet {
            NSPasteboard.general.clearContents()
            if let string { NSPasteboard.general.setString(string, forType: .string) }
        }
    }
}

/// A wrong PIN: a buzz on the iPhone, a beep here.
struct UINotificationFeedbackGenerator {
    enum FeedbackType { case error }
    func notificationOccurred(_ type: FeedbackType) { NSSound.beep() }
}

extension Bundle {
    /// Where Acknowledgements looks for the licence texts.
    static var module: Bundle { .main }
}
