import SwiftUI

/// The pages in the Settings window.
enum SettingsTab: String, Hashable {
    case connections, liveTV, content, streams, player, subtitles, language, home, appearance, sports
    case parental, backup, about
}

/// The Settings window (⌘,). Most pages are the iPhone's; Player, Language and About are the Mac's own.
struct SettingsView: View {
    /// Saved, so the menu bar can open a page.
    @AppStorage("settings.tab") private var tab: SettingsTab = .connections
    @EnvironmentObject private var settings: AppSettings

    var body: some View {
        NavigationSplitView {
            List(selection: Binding<SettingsTab?>(get: { tab }, set: { if let new = $0 { tab = new } })) {
                Section("Media") {
                    Label("Connections", systemImage: "link").tag(SettingsTab.connections)
                    Label("Live TV & Guide", systemImage: "antenna.radiowaves.left.and.right").tag(SettingsTab.liveTV)
                    Label("Content", systemImage: "square.stack.3d.up").tag(SettingsTab.content)
                    Label("Streams", systemImage: "list.bullet.rectangle").tag(SettingsTab.streams)
                }
                Section("Playback") {
                    Label("Player", systemImage: "play.rectangle").tag(SettingsTab.player)
                    Label("Subtitles", systemImage: "captions.bubble").tag(SettingsTab.subtitles)
                }
                Section("Personalise") {
                    Label("Language", systemImage: "globe").tag(SettingsTab.language)
                    Label("Home screen", systemImage: "house").tag(SettingsTab.home)
                    Label("Appearance", systemImage: "paintbrush").tag(SettingsTab.appearance)
                    Label("Sports", systemImage: "sportscourt").tag(SettingsTab.sports)
                    Label("Parental controls", systemImage: "lock").tag(SettingsTab.parental)
                }
                Section("Tellio") {
                    Label("Backup & restore", systemImage: "externaldrive").tag(SettingsTab.backup)
                    Label("About", systemImage: "info.circle").tag(SettingsTab.about)
                }
            }
            .navigationSplitViewColumnWidth(220)
            .toolbar(removing: .sidebarToggle)
        } detail: {
            NavigationStack { page }
                .id(tab)
        }
        .frame(width: 860, height: 640)
        .containerBackground(for: .window) {
            AppBackground().environmentObject(settings)
        }
    }

    @ViewBuilder
    private var page: some View {
        switch tab {
        case .connections: ConnectionsView()
        case .liveTV: LiveTVSettingsView()
        case .content: ContentSettingsView()
        case .streams: StreamSettingsView()
        case .player: PlayerPage()
        case .subtitles: SubtitleSettingsView()
        case .language: LanguagePage()
        case .home: HomeScreenSettingsView()
        case .appearance: AppearanceView()
        case .sports: SportsSettingsView()
        case .parental: ParentalControlsView()
        case .backup: BackupView()
        case .about: AboutPage()
        }
    }
}

private struct PlayerPage: View {
    @EnvironmentObject private var settings: AppSettings
    @AppStorage("player.liveOpensMini") private var liveOpensMini = false

    private static let seconds = [5, 10, 15, 30, 60, 120].map { ($0, String(localized: "\($0) seconds")) }

    var body: some View {
        SettingsPage("Player") {
            SettingsGroup("Audio language") {
                SettingsOptionRow(title: "Preferred audio", icon: "speaker.wave.2",
                                  selection: $settings.prefs.audioLanguage,
                                  options: LanguageOptions.audio.map { ($0.code, $0.name) })
            }
            SettingsGroup("Skipping") {
                SettingsOptionRow(title: "Skip back", icon: "gobackward", selection: $settings.prefs.seekBackSeconds,
                                  options: Self.seconds)
                SettingsOptionRow(title: "Skip forward", icon: "goforward", selection: $settings.prefs.seekForwardSeconds,
                                  options: Self.seconds)
            }
            SettingsNote("Used by the buttons in the player and the left and right arrow keys.")
            SettingsGroup("Audio") {
                SettingsToggleRow(title: "Dialogue boost", icon: "person.wave.2", isOn: $settings.prefs.dialogueBoost)
                SettingsToggleRow(title: "Night mode", subtitle: "Quieter loud scenes", icon: "moon",
                                  isOn: $settings.prefs.nightMode)
            }
            SettingsGroup("Mini player") {
                SettingsToggleRow(title: "Open live channels in the mini player", icon: "pip", isOn: $liveOpensMini)
            }
        }
    }
}

private struct LanguagePage: View {
    @Environment(\.openURL) private var openURL

    /// The language Tellio is shown in, named in itself ("Deutsch").
    private var name: String {
        let code = Bundle.main.preferredLocalizations.first ?? "en"
        let locale = Locale(identifier: code)
        let name = locale.localizedString(forIdentifier: code) ?? code
        return name.prefix(1).uppercased(with: locale) + name.dropFirst()
    }

    var body: some View {
        SettingsPage("Language") {
            SettingsGroup {
                SettingsActionRow(title: "Language", icon: "globe", value: name) {
                    if let url = URL(string: "x-apple.systempreferences:com.apple.Localization-Settings.extension") {
                        openURL(url)
                    }
                }
            }
            SettingsNote("Tellio follows your Mac's language. To choose another, click Language, then add Tellio under Applications.")
        }
    }
}

private struct AboutPage: View {
    private var version: String {
        let info = Bundle.main.infoDictionary
        return "\(info?["CFBundleShortVersionString"] as? String ?? "?") (\(info?["CFBundleVersion"] as? String ?? "?"))"
    }

    var body: some View {
        SettingsPage("About") {
            SettingsGroup {
                SettingsInfoRow(title: "Version", icon: "info.circle", value: version)
                SettingsInfoRow(title: "Player engine", icon: "cpu",
                                value: PlayerSession.shared.engine == nil ? "Not available" : "AetherEngine")
                SettingsLink(title: "Send feedback", subtitle: "A problem or an idea", icon: "bubble.left",
                             value: FeedbackService.isAvailable ? nil : "Not in this build") { FeedbackView() }
                SettingsLink(title: "Acknowledgements", subtitle: "Open-source software in Tellio", icon: "doc.text") {
                    AcknowledgementsView()
                }
            }
        }
    }
}
