import SwiftUI

/// The Search tab: films and series (from TMDB) and channels (from the IPTV account), like
/// the Apple TV app. With nothing typed it shows what's trending.
struct SearchView: View {
    @EnvironmentObject private var settings: AppSettings
    @ObservedObject private var parental = ParentalLock.shared

    @State private var query = ""
    @State private var movies: [TMDBItem] = []
    @State private var series: [TMDBItem] = []
    @State private var channels: [XtreamChannel] = []
    @State private var trendingMovies: [TMDBItem] = []
    @State private var trendingSeries: [TMDBItem] = []
    @State private var epg: [Int: [XtreamEPGEntry]] = [:]
    @State private var searching = false
    @State private var now = Date()

    private var trimmed: String { query.trimmingCharacters(in: .whitespacesAndNewlines) }
    private var hasTMDB: Bool { !settings.tmdbToken.isEmpty }
    private var hasResults: Bool { !movies.isEmpty || !series.isEmpty || !channels.isEmpty }

    var body: some View {
        NavigationStack {
            Group {
                if trimmed.count < 2 {
                    if trendingMovies.isEmpty && trendingSeries.isEmpty {
                        ContentUnavailableView {
                            Label("Search", systemImage: "magnifyingglass")
                        } description: {
                            Text(hasTMDB || settings.xtream.isConfigured
                                 ? "Find films, series and channels."
                                 : "Add your TMDB token or an IPTV account in Settings › Connections to search.")
                        }
                    } else {
                        trending
                    }
                } else if hasResults {
                    results
                } else if searching {
                    ProgressView()
                } else {
                    ContentUnavailableView.search(text: trimmed)
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
            .appBackground()
            .navigationTitle("Search")
            .titleDestinations()
        }
        .searchable(text: $query, prompt: "Search channels, movies and series")
        .task(id: query) { await search() }
        .task(id: "\(settings.tmdbToken.count)|\(settings.prefs.catalogueLanguageInUse)|\(settings.prefs.tmdbRegion)") {
            await loadTrending()
        }
        .task {
            while !Task.isCancelled {
                try? await Task.sleep(for: .seconds(30))
                now = Date()
            }
        }
    }

    // MARK: - Nothing typed

    private var trending: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 24) {
                if !trendingMovies.isEmpty { posterRail("Trending Movies", trendingMovies) }
                if !trendingSeries.isEmpty { posterRail("Trending Series", trendingSeries) }
            }
            .padding(.vertical, 12)
        }
        .scrollDismissesKeyboard(.immediately)
    }

    // MARK: - Results

    private var results: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 24) {
                if !movies.isEmpty { posterRail("Movies", movies) }
                if !series.isEmpty { posterRail("Series", series) }
                if !channels.isEmpty { channelList }
            }
            .padding(.vertical, 12)
            .padding(.bottom, 24)
        }
        .scrollDismissesKeyboard(.immediately)
    }

    private func posterRail(_ title: String, _ items: [TMDBItem]) -> some View {
        Rail(title: title) {
            ForEach(items, id: \.uid) { item in
                NavigationLink(value: item) {
                    PosterCard(item: item)
                }
                .buttonStyle(.plain)
                .contextMenu { TitleMenu(item: item) }
            }
        }
    }

    private var channelList: some View {
        LazyVStack(alignment: .leading, spacing: 4) {
            SectionHeader(String(localized: "\(channels.count) channels"))
                .padding(.horizontal, 12)
            ForEach(channels) { channel in
                Button {
                    ChannelPlayback.play(channel, in: channels, settings: settings,
                                         nowPlaying: NowNext.current(epg[channel.id], at: Date())?.title)
                } label: {
                    ChannelRow(channel: channel,
                               number: settings.prefs.showChannelNumbers ? channel.number : nil,
                               favourite: settings.prefs.favouriteChannelIDs.contains(channel.id),
                               folderName: channel.folderName,
                               entries: epg[channel.id],
                               now: now,
                               showsGuide: settings.prefs.showEPG)
                }
                .buttonStyle(.plain)
                .padding(.horizontal, 8)
            }
        }
    }

    // MARK: - Loading

    private func loadTrending() async {
        guard hasTMDB else {
            trendingMovies = []
            trendingSeries = []
            return
        }
        let tmdb = settings.tmdb
        async let films = tmdb.trending(.movie)
        async let shows = tmdb.trending(.tv)
        trendingMovies = (try? await films) ?? []
        trendingSeries = (try? await shows) ?? []
    }

    private func search() async {
        let text = trimmed
        // Clearing (or a single letter) empties the old results straight away.
        guard text.count >= 2 else {
            movies = []
            series = []
            channels = []
            searching = false
            return
        }
        searching = true
        // Debounce typing; a newer keystroke cancels this task.
        try? await Task.sleep(for: .milliseconds(300))
        guard !Task.isCancelled else { return }

        async let catalogue = searchCatalogue(text)
        async let live = ChannelPlayback.search(text, settings: settings, parental: parental)
        let (items, found) = await (catalogue, live)

        // Ignore results for a query that has already changed.
        guard !Task.isCancelled, text == trimmed else { return }
        movies = items.filter { $0.kind == .movie }
        series = items.filter { $0.kind == .tv }
        channels = found
        searching = false

        guard settings.prefs.showEPG else { return }
        let pending = found.prefix(60).map(\.id).filter { epg[$0] == nil }
        await NowNext.load(pending, client: settings.xtreamClient) { batch in
            epg.merge(batch) { _, new in new }
        }
    }

    private func searchCatalogue(_ text: String) async -> [TMDBItem] {
        guard hasTMDB else { return [] }
        return (try? await settings.tmdb.search(text)) ?? []
    }
}
