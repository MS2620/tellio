import SwiftUI

/// Building blocks for the Settings window. Same names as the iPhone's
/// (ios/Sources/App/Settings/SettingsRows.swift), so its settings screens can be shared, with
/// the Mac's sizes.

/// A settings page: a scrolling column of groups.
struct SettingsPage<Content: View>: View {
    let title: String
    let content: Content

    init(_ title: String, @ViewBuilder content: () -> Content) {
        self.title = title
        self.content = content()
    }

    var body: some View {
        ScrollView {
            VStack(spacing: 18) {
                content
            }
            .padding(.horizontal, 20)
            .padding(.top, 12)
            .padding(.bottom, 24)
            .frame(maxWidth: 640)
            .frame(maxWidth: .infinity)
        }
        .navigationTitle(title.localizedUI)
    }
}

/// A titled panel of rows with hairlines between them.
struct SettingsGroup<Content: View>: View {
    let title: String?
    let content: Content

    init(_ title: String? = nil, @ViewBuilder content: () -> Content) {
        self.title = title
        self.content = content()
    }

    var body: some View {
        VStack(spacing: 7) {
            if let title { SectionHeader(title) }
            VStack(spacing: 0) {
                Group(subviews: content) { rows in
                    ForEach(Array(rows.enumerated()), id: \.element.id) { index, row in
                        if index > 0 {
                            Divider().overlay(.white.opacity(0.08)).padding(.leading, 51)
                        }
                        row
                    }
                }
            }
            .glassPanel()
        }
    }
}

/// The icon in front of a row.
private struct RowIcon: View {
    let name: String

    var body: some View {
        Image(systemName: name)
            .font(.system(size: 13, weight: .semibold))
            .frame(width: 28, height: 28)
            .background(.white.opacity(0.16), in: .rect(cornerRadius: 8))
            .accessibilityHidden(true)
    }
}

/// Icon, title, optional subtitle and a value on the right. Every kind of row uses it.
struct SettingsRowLabel: View {
    let title: String
    var subtitle: String? = nil
    let icon: String
    var value: String? = nil
    var showsChevron = false

    var body: some View {
        HStack(spacing: 11) {
            RowIcon(name: icon)
            VStack(alignment: .leading, spacing: 2) {
                Text(title.localizedUI).font(.system(size: 13, weight: .semibold))
                if let subtitle {
                    Text(subtitle.localizedUI).font(.system(size: 12)).foregroundStyle(.secondary)
                }
            }
            Spacer(minLength: 8)
            if let value {
                Text(value.localizedUI).font(.system(size: 13)).foregroundStyle(.secondary).lineLimit(1)
            }
            if showsChevron {
                Image(systemName: "chevron.right")
                    .font(.system(size: 11, weight: .semibold))
                    .foregroundStyle(.secondary)
            }
        }
        .padding(.horizontal, 12)
        .padding(.vertical, 7)
        .frame(minHeight: subtitle == nil ? 46 : 50)
        .contentShape(.rect)
    }
}

/// A row that opens another page.
struct SettingsLink<Destination: View>: View {
    let title: String
    var subtitle: String? = nil
    let icon: String
    var value: String? = nil
    @ViewBuilder let destination: () -> Destination

    var body: some View {
        NavigationLink {
            destination()
        } label: {
            SettingsRowLabel(title: title, subtitle: subtitle, icon: icon, value: value, showsChevron: true)
        }
        .buttonStyle(.plain)
    }
}

/// A row that only shows a value.
struct SettingsInfoRow: View {
    let title: String
    let icon: String
    let value: String

    var body: some View {
        SettingsRowLabel(title: title, icon: icon, value: value)
    }
}

/// A row with a switch.
struct SettingsToggleRow: View {
    let title: String
    var subtitle: String? = nil
    let icon: String
    @Binding var isOn: Bool

    var body: some View {
        HStack(spacing: 0) {
            SettingsRowLabel(title: title, subtitle: subtitle, icon: icon)
            Toggle(title.localizedUI, isOn: $isOn)
                .toggleStyle(.switch)
                .labelsHidden()
                .padding(.trailing, 12)
        }
    }
}

/// A row with a text field, such as a server address or password.
struct SettingsFieldRow: View {
    let title: String
    let icon: String
    var prompt = ""
    var secure = false
    var keyboard: UIKeyboardType = .default
    @Binding var text: String

    var body: some View {
        HStack(spacing: 11) {
            RowIcon(name: icon)
            Text(title.localizedUI).font(.system(size: 13, weight: .semibold))
            Group {
                if secure {
                    SecureField(title.localizedUI, text: $text, prompt: Text(prompt.localizedUI))
                } else {
                    TextField(title.localizedUI, text: $text, prompt: Text(prompt.localizedUI))
                }
            }
            .labelsHidden()
            .textFieldStyle(.plain)
            .multilineTextAlignment(.trailing)
            .autocorrectionDisabled()
        }
        .padding(.horizontal, 12)
        .padding(.vertical, 7)
        .frame(minHeight: 46)
    }
}

/// A small note under a group.
struct SettingsNote: View {
    let text: String

    init(_ text: String) { self.text = text }

    var body: some View {
        Text(text.localizedUI)
            .font(.system(size: 12))
            .foregroundStyle(.secondary)
            .padding(.horizontal, 14)
            .frame(maxWidth: .infinity, alignment: .leading)
    }
}

/// A row with a pop-up menu of choices.
struct SettingsOptionRow<Value: Hashable>: View {
    let title: String
    var subtitle: String? = nil
    let icon: String
    @Binding var selection: Value
    let options: [(Value, String)]

    var body: some View {
        HStack(spacing: 0) {
            SettingsRowLabel(title: title, subtitle: subtitle, icon: icon)
            Picker(title.localizedUI, selection: $selection) {
                ForEach(options, id: \.0) { option in
                    Text(option.1.localizedUI).tag(option.0)
                }
            }
            .labelsHidden()
            .pickerStyle(.menu)
            .fixedSize()
            .padding(.trailing, 12)
        }
    }
}

/// A row that does something when clicked, with an optional value or status on the right.
struct SettingsActionRow: View {
    let title: String
    var subtitle: String? = nil
    let icon: String
    var value: String? = nil
    let action: () -> Void

    var body: some View {
        Button(action: action) {
            SettingsRowLabel(title: title, subtitle: subtitle, icon: icon, value: value)
        }
        .buttonStyle(.plain)
    }
}

