import SwiftUI

/// Move into the selected tab once, leaving Up and Back free to return to the bar.
struct TabPage<Content: View>: View {
    var rowsOnly = false
    @ViewBuilder let content: Content

    @State private var hasRows = false
    @FocusState private var containsFocus: Bool

    var body: some View {
        // When all the controls live in rows, the page itself can hold focus
        // during loading and in the empty state. Retire it once cards appear.
        let waitingForRows = rowsOnly && !hasRows
        content
            .focusable(waitingForRows)
            .focusEffectDisabled(waitingForRows)
            .focusSection()
            .focused($containsFocus)
            .onPreferenceChange(HasFocusRow.self) { available in
                if rowsOnly { hasRows = available }
            }
            .task(id: waitingForRows) {
                // Let tvOS restore the previously focused card when popping a page.
                await Task.yield()
                guard !Task.isCancelled, !containsFocus else { return }
                containsFocus = true
            }
    }
}

/// Catalogue and calendar rows appear asynchronously, sometimes in a different
/// order from their requests. Only the first available row should trigger focus.
struct HasFocusRow: PreferenceKey {
    static let defaultValue = false

    static func reduce(value: inout Bool, nextValue: () -> Bool) {
        value = value || nextValue()
    }
}
