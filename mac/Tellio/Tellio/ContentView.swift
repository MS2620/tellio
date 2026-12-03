import SwiftUI

/// The pages in the sidebar. The name is the iPhone's, for the router both apps share.
enum AppTab: Hashable {
    case home, movies, series, calendar, live, sports, reminders
}

/// What the main window is doing, so the menu bar can reach it.
@MainActor
final class MainWindowModel: ObservableObject {
    static let shared = MainWindowModel()

    @Published var query = ""
    /// Goes up when Search is chosen from the menu bar.
    @Published var searchRequests = 0
    /// Where each page had got to, so it's still there when you come back.
    @Published var paths: [AppTab: NavigationPath] = [:]

    func path(of tab: AppTab) -> NavigationPath {
        tab == .sports ? AppRouter.shared.sportsPath : paths[tab] ?? NavigationPath()
    }

    func setPath(_ path: NavigationPath, of tab: AppTab) {
        if tab == .sports { AppRouter.shared.sportsPath = path } else { paths[tab] = path }
    }

    func goBack() {
        let tab = AppRouter.shared.tab
        var path = path(of: tab)
        guard !path.isEmpty else { return }
        path.removeLast()
        setPath(path, of: tab)
    }
}

struct ContentView: View {
    @EnvironmentObject private var settings: AppSettings
    @ObservedObject private var router = AppRouter.shared
    @ObservedObject private var window = MainWindowModel.shared
    @ObservedObject private var reminders = ReminderStore.shared
    @StateObject private var streams = StreamsModel()
    @State private var searchPath = NavigationPath()
    @FocusState private var searching: Bool

    private var reminderCount: Int {
        reminders.reminders.filter { $0.end > Date() }.count + reminders.matches.count
    }

    /// Anywhere but Live TV, typing in the search field shows the results instead of the page.
    private var showsResults: Bool {
        router.tab != .live && !window.query.trimmingCharacters(in: .whitespaces).isEmpty
    }

    var body: some View {
        NavigationSplitView {
            List(selection: Binding<AppTab?>(get: { router.tab }, set: { pick($0) })) {
                Label("Home", systemImage: "house").tag(AppTab.home)
                Section("Entertainment") {
                    Label("Movies", systemImage: "film").tag(AppTab.movies)
                    Label("Series", systemImage: "play.tv").tag(AppTab.series)
                    Label("Calendar", systemImage: "calendar").tag(AppTab.calendar)
                }

                Section("Live") {
                    Label("Live TV", systemImage: "dot.radiowaves.left.and.right").tag(AppTab.live)
                    Label("Sports", systemImage: "soccerball").tag(AppTab.sports)
                    // The tag has to come last, or the row can't be picked.
                    Label("Reminders", systemImage: "bell").badge(reminderCount).tag(AppTab.reminders)
                }
            }
            .navigationSplitViewColumnWidth(220)
            .safeAreaBar(edge: .bottom) { SettingsButton() }
        } detail: {
            detail
        }
        .searchable(text: $window.query, placement: .toolbar, prompt: "Search films, series and channels")
        .searchFocused($searching)
        .inspector(isPresented: $streams.isOpen) {
            StreamsPanel()
                .inspectorColumnWidth(min: 300, ideal: 352, max: 440)
                .toolbar {
                    if streams.target != nil || streams.isOpen {
                        ToolbarSpacer(.flexible)
                        ToolbarItem {
                            Button("Streams", systemImage: "sidebar.trailing") { streams.isOpen.toggle() }
                        }
                    }
                }
        }
        .frame(minWidth: 1100, minHeight: 640)
        .environmentObject(streams)
        .overlay(alignment: .top) {
            ReminderBanner()
                // The banner's own margins, so the glass fits it.
                .padding(.horizontal, -12)
                .frame(maxWidth: 520)
                .glassEffect(.regular, in: .rect(cornerRadius: 14))
                .padding(.top, 8)
        }
        .containerBackground(for: .window) {
            AppBackground().environmentObject(settings)
        }
        // No grey bar at the top: the background runs up behind the search field on every page.
        .toolbarBackgroundVisibility(.hidden, for: .windowToolbar)
        .onAppear { PlayerSession.shared.settings = settings }
        .task { await ReminderStore.shared.run() }
        // What each addon offers, for addons added before categories (and ones that changed).
        .task { await settings.detectAddonUses() }
        .task {
            TraktSync.shared.attach(settings)
            await TraktSync.shared.run()
        }
        // Reminders become notifications too, for when Tellio isn't in front.
        .onReceive(reminders.$allReminders) { _ in ReminderNotifications.sync() }
        .onReceive(reminders.$matches) { _ in ReminderNotifications.sync() }
        .onChange(of: settings.prefs.reminderLeadMinutes) { ReminderNotifications.sync() }
        .onChange(of: settings.xtream.id) { ReminderNotifications.sync() }
        .onChange(of: router.routed) {
            window.query = ""
            MainWindow.show()
        }
        .onChange(of: window.searchRequests) { searching = true }
    }

    @ViewBuilder
    private var detail: some View {
        if showsResults {
            NavigationStack(path: $searchPath) {
                SearchPage(query: window.query).destinations()
            }
        } else {
            let tab = router.tab
            NavigationStack(path: Binding(get: { window.path(of: tab) }, set: { window.setPath($0, of: tab) })) {
                page(tab).destinations()
            }
            .id(tab)
        }
    }

    @ViewBuilder
    private func page(_ tab: AppTab) -> some View {
        switch tab {
        case .home: HomeView()
        case .movies: MoviesPage()
        case .series: SeriesPage()
        case .calendar: CalendarPage()
        case .live: LiveTVPage(query: window.query)
        case .sports: SportsPage()
        case .reminders: RemindersPage()
        }
    }

    private func pick(_ tab: AppTab?) {
        guard let tab else { return }
        window.query = ""
        router.tab = tab
    }
}

/// Settings, at the bottom of the sidebar. It opens the same window as ⌘,.
private struct SettingsButton: View {
    @Environment(\.openSettings) private var openSettings
    @State private var hovering = false

    var body: some View {
        Button { openSettings() } label: {
            Label("Settings", systemImage: "gearshape")
                .padding(.horizontal, 8)
                .frame(maxWidth: .infinity, minHeight: 32, alignment: .leading)
                .background(.white.opacity(hovering ? 0.1 : 0), in: .rect(cornerRadius: 8))
                .contentShape(.rect)
        }
        .buttonStyle(.plain)
        .padding(.horizontal, 10)
        .padding(.bottom, 10)
        .onHover { hovering = $0 }
    }
}

extension View {
    /// The pages a film, series, episode or match can lead to, from any page in the sidebar.
    func destinations() -> some View {
        titleDestinations()
            .sportsDestinations()
            .navigationDestination(for: XtreamSeries.self) { ProviderSeriesView(series: $0) }
    }

    func titleDestinations() -> some View {
        navigationDestination(for: TMDBItem.self) { TitleView(item: $0) }
            // Continue Watching: its page, with the streams panel already open.
            .navigationDestination(for: StreamTarget.self) { target in
                if let item = target.watch?.item { TitleView(item: item, opening: target) }
            }
    }
}

#Preview {
    ContentView()
        .environmentObject(AppSettings())
        .frame(width: 1200, height: 750)
        .preferredColorScheme(.dark)
}
