import SwiftUI

/// The menu bar. The player's plain keys (Space, arrows, M, F, L, C) only work while its window
/// has the keyboard, so they never get in the way of typing.
struct AppCommands: Commands {
    @ObservedObject var settings: AppSettings
    @ObservedObject private var session = PlayerSession.shared

    var body: some Commands {
        CommandGroup(after: .appSettings) {
            SettingsMenuItem(title: "Send feedback…", tab: .about)
        }
        CommandGroup(replacing: .newItem) {
            SettingsMenuItem(title: "Restore from a code…", tab: .backup)
        }
        CommandGroup(before: .sidebar) { ViewMenuItems(settings: settings) }
        CommandMenu("Playback") { PlaybackMenuItems(session: session) }
        CommandMenu("Channel") { ChannelMenuItems(session: session, settings: settings) }
    }
}

private struct SettingsMenuItem: View {
    let title: LocalizedStringKey
    let tab: SettingsTab
    @Environment(\.openSettings) private var openSettings

    var body: some View {
        Button(title) {
            UserDefaults.standard.set(tab.rawValue, forKey: "settings.tab")
            openSettings()
        }
    }
}

private struct ViewMenuItems: View {
    @ObservedObject var settings: AppSettings
    @ObservedObject private var router = AppRouter.shared

    private static let pages: [(title: LocalizedStringKey, tab: AppTab)] = [
        ("Home", .home), ("Movies", .movies), ("Series", .series), ("Calendar", .calendar),
        ("Live TV", .live), ("Sports", .sports), ("Reminders", .reminders),
    ]

    var body: some View {
        ForEach(Array(Self.pages.enumerated()), id: \.offset) { index, page in
            Button(page.title) {
                MainWindowModel.shared.query = ""
                router.tab = page.tab
                MainWindow.show()
            }
            .keyboardShortcut(KeyEquivalent(Character("\(index + 1)")))
        }
        Divider()
        Button("Search") {
            MainWindow.show()
            MainWindowModel.shared.searchRequests += 1
        }
        .keyboardShortcut("f")
        Button("Back") { MainWindowModel.shared.goBack() }
            .keyboardShortcut("[")
        Divider()
        Picker("Live TV layout", selection: $settings.prefs.liveLayout) {
            ForEach(LiveLayout.allCases, id: \.self) { Text($0.label).tag($0) }
        }
        .pickerStyle(.inline)
        Divider()
    }
}

private struct PlaybackMenuItems: View {
    @ObservedObject var session: PlayerSession

    /// A key on its own, while the player has the keyboard.
    private func plain(_ key: KeyEquivalent) -> KeyboardShortcut? {
        session.isKey ? KeyboardShortcut(key, modifiers: []) : nil
    }

    var body: some View {
        Group {
            Button("Play or pause") { session.togglePause() }.keyboardShortcut(plain(.space))
            Button("Restart from the beginning") { session.restart() }.disabled(session.isLive)
            Button("Skip back") { session.skipBack() }.keyboardShortcut(plain(.leftArrow))
            Button("Skip forward") { session.skipForward() }.keyboardShortcut(plain(.rightArrow))
            Divider()
            Toggle("Mute", isOn: Binding(get: { session.isMuted }, set: { _ in session.toggleMute() }))
                .keyboardShortcut(plain("m"))
            Button("Volume up") { session.setVolume(session.volume + 0.1) }.keyboardShortcut(.upArrow)
            Button("Volume down") { session.setVolume(session.volume - 0.1) }.keyboardShortcut(.downArrow)
            Divider()
            if let engine = session.engine {
                Menu("Audio") { AudioMenuItems(engine: engine) }
                Menu("Subtitles") { SubtitleMenuItems(session: session, engine: engine) }
            }
            Menu("Speed") { SpeedMenuItems(session: session) }.disabled(session.isLive)
            Divider()
            PictureMenuItems(session: session)
            Divider()
            Toggle("Picture in picture", isOn: Binding(get: { session.isMini }, set: { _ in session.toggleMini() }))
                .keyboardShortcut("p", modifiers: [.control, .command])
            Button("Player full screen") { session.toggleFullScreen() }.keyboardShortcut(plain("f"))
        }
        .disabled(session.request == nil)
    }
}

private struct ChannelMenuItems: View {
    @ObservedObject var session: PlayerSession
    @ObservedObject var settings: AppSettings

    private func plain(_ key: KeyEquivalent) -> KeyboardShortcut? {
        session.isKey && session.isLive ? KeyboardShortcut(key, modifiers: []) : nil
    }

    var body: some View {
        Group {
            Button("Next channel") { session.zap(by: 1) }.keyboardShortcut(plain(.downArrow))
            Button("Previous channel") { session.zap(by: -1) }.keyboardShortcut(plain(.upArrow))
            Button("Last channel") { session.lastChannel() }.keyboardShortcut(plain("l"))
            Toggle("Channels", isOn: $session.showsChannels).keyboardShortcut(plain("c"))
            Divider()
            Button("Jump to live") { session.jumpToLive() }
            Button("Reload channel") { session.reload() }
            Divider()
            Toggle("Favourite", isOn: Binding(
                get: { session.channel.map { settings.prefs.favouriteChannelIDs.contains($0.id) } ?? false },
                set: { _ in session.toggleFavourite() }))
                .keyboardShortcut("d")
            Button("Add to Multiview") { session.openMultiview() }
                .keyboardShortcut("m", modifiers: [.shift, .command])
        }
        .disabled(!session.isLive)
        if settings.xtreamAccounts.count > 1 {
            Divider()
            Menu("Switch account") { AccountMenuItems(settings: settings) }
        }
    }
}

