import SwiftUI

/// Search with its own on-screen keyboard on the left, so results never sit
/// underneath it and the tab bar stays reachable. Selecting the search field
/// opens the system keyboard instead (useful for typing from an iPhone).
struct SearchView: View {
    @EnvironmentObject var settings: AppSettings
    @State private var query = ""
    @State private var numbers = false
    @State private var movies: [TMDBItem] = []
    @State private var series: [TMDBItem] = []
    @State private var channels: [XtreamChannel] = []
    @State private var trendingMovies: [TMDBItem] = []
    @State private var trendingSeries: [TMDBItem] = []
    @State private var resultsQuery = ""
    @State private var submittedQuery: String?
    @State private var playback: PlaybackRequest?
    @FocusState private var fieldFocused: Bool
    @FocusState private var focusedTitle: String?
    @FocusState private var focusedChannel: Int?

    private static let letters: [String] = "abcdefghijklmnopqrstuvwxyz".map { String($0) }
    private static let digits: [String] = "1234567890".map { String($0) } + ["-", "'", "&", ":", ".", "!"]

    private var trimmed: String {
        query.trimmingCharacters(in: .whitespacesAndNewlines)
    }

    private var hasResults: Bool {
        !movies.isEmpty || !series.isEmpty || !channels.isEmpty
    }

    private var submittedResultsReady: Bool {
        submittedQuery == trimmed && resultsQuery == trimmed
    }

    var body: some View {
        HStack(alignment: .top, spacing: 60) {
            // Give Left and Right a full-height target even when a key and
            // the nearest poster don't line up.
            keyboard
                .frame(width: 480)
                .frame(maxHeight: .infinity, alignment: .topLeading)
                .focusSection()

            ScrollView {
                // Keep all three possible rows available for focus. Each row
                // still loads its posters or channel tiles lazily.
                VStack(alignment: .leading, spacing: 30) {
                    results
                }
                .padding(.bottom, 60)
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
            .focusSection()
        }
        .padding(.leading, 90)
        .padding(.top, 20)
        .background(AppBackground())
        .task {
            await Task.yield()
            guard !Task.isCancelled, trimmed.isEmpty else { return }
            fieldFocused = true
        }
        .task(id: settings.tmdbToken) { await loadTrending() }
        .task(id: trimmed) { await search() }
        .task(id: submittedResultsReady) {
            // Only an explicit submission should move focus. Typing another
            // letter must leave the remote on the keyboard.
            guard submittedResultsReady else { return }
            await Task.yield()
            guard !Task.isCancelled, submittedResultsReady else { return }
            submittedQuery = nil
            if let first = movies.first ?? series.first {
                focusedTitle = first.uid
            } else if let first = channels.first {
                focusedChannel = first.id
            } else {
                fieldFocused = true
            }
        }
        .fullScreenCover(item: $playback) { request in
            PlayerView(request: request).ignoresSafeArea()
        }
    }

    // MARK: - Keyboard

    private var keyboard: some View {
        VStack(alignment: .leading, spacing: 18) {
            TextField("Search channels, movies and series", text: $query)
                .autocorrectionDisabled()
                .focused($fieldFocused)
                .submitLabel(.search)
                .onSubmit {
                    if trimmed.count >= 2 { submittedQuery = trimmed }
                }

            HStack(spacing: 12) {
                Button {
                    numbers = false
                } label: {
                    PillLabel(title: "abc", selected: !numbers)
                }
                .buttonStyle(PlainPressStyle())
                Button {
                    numbers = true
                } label: {
                    PillLabel(title: "123", selected: numbers)
                }
                .buttonStyle(PlainPressStyle())
                if trimmed.count >= 2 {
                    Button {
                        submittedQuery = trimmed
                    } label: {
                        PillLabel(title: String(localized: "Results"), icon: "arrow.right")
                    }
                    .buttonStyle(PlainPressStyle())
                    .disabled(resultsQuery == trimmed && !hasResults)
                }
            }

            LazyVGrid(columns: Array(repeating: GridItem(.fixed(72), spacing: 8), count: 6),
                      alignment: .leading, spacing: 8) {
                ForEach(numbers ? Self.digits : Self.letters, id: \.self) { key in
                    Button {
                        query.append(key)
                    } label: {
                        KeyLabel(text: key)
                    }
                    .buttonStyle(PlainPressStyle())
                }
            }

            HStack(spacing: 12) {
                Button {
                    query.append(" ")
                } label: {
                    PillLabel(title: String(localized: "Space"))
                }
                .buttonStyle(PlainPressStyle())
                Button {
                    if !query.isEmpty { query.removeLast() }
                } label: {
                    PillLabel(title: String(localized: "Delete"), icon: "delete.left")
                }
                .buttonStyle(PlainPressStyle())
                Button {
                    query = ""
                } label: {
                    PillLabel(title: String(localized: "Clear"))
                }
                .buttonStyle(PlainPressStyle())
            }
        }
    }

    // MARK: - Results

    @ViewBuilder
    private var results: some View {
        if trimmed.count < 2 {
            if !settings.prefs.recentSearches.isEmpty {
                VStack(alignment: .leading, spacing: 12) {
                    Text("Recent").font(.title3).bold()
                    ScrollView(.horizontal) {
                        HStack(spacing: 14) {
                            ForEach(settings.prefs.recentSearches, id: \.self) { recent in
                                Button {
                                    query = recent
                                    submittedQuery = recent
                                } label: {
                                    PillLabel(title: recent, selected: true)
                                }
                                .buttonStyle(PlainPressStyle())
                            }
                            Button {
                                settings.prefs.recentSearches = []
                            } label: {
                                PillLabel(title: String(localized: "Clear"), icon: "xmark")
                            }
                            .buttonStyle(PlainPressStyle())
                        }
                        .padding(.vertical, 10)
                    }
                    .focusRow()
                    .scrollClipDisabled()
                }
            }
            if !trendingMovies.isEmpty {
                RailView(title: String(localized: "Trending Movies"), items: trendingMovies, inset: 0)
            }
            if !trendingSeries.isEmpty {
                RailView(title: String(localized: "Trending Series"), items: trendingSeries, inset: 0)
            }
        } else if resultsQuery != trimmed {
            ProgressView()
                .frame(maxWidth: .infinity)
                .padding(.top, 60)
        } else if hasResults {
            if !movies.isEmpty {
                RailView(title: String(localized: "Movies"), items: movies, inset: 0, itemFocus: $focusedTitle)
            }
            if !series.isEmpty {
                RailView(title: String(localized: "Series"), items: series, inset: 0, itemFocus: $focusedTitle)
            }
            if !channels.isEmpty { channelRow }
        } else {
            Text("No results for “\(trimmed)”")
                .foregroundStyle(.white.opacity(0.7))
                .frame(maxWidth: .infinity)
                .padding(.top, 60)
        }
    }

    private var channelRow: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text("Live Channels")
                .font(.title3).bold()
            ScrollView(.horizontal) {
                LazyHStack(alignment: .top, spacing: 40) {
                    ForEach(Array(channels.enumerated()), id: \.element.id) { index, channel in
                        Button {
                            play(index)
                        } label: {
                            ChannelTile(channel: channel)
                        }
                        .buttonStyle(PlainPressStyle())
                        .focused($focusedChannel, equals: channel.id)
                    }
                }
                .padding(.vertical, 30)
            }
            .focusRow()
            .scrollClipDisabled()
        }
    }

    // MARK: - Loading

    private func loadTrending() async {
        guard !settings.tmdbToken.isEmpty else { return }
        let tmdb = settings.tmdb
        async let films = tmdb.trending(.movie)
        async let shows = tmdb.trending(.tv)
        trendingMovies = (try? await films) ?? []
        trendingSeries = (try? await shows) ?? []
    }

    private func search() async {
        let text = trimmed
        if submittedQuery != text { submittedQuery = nil }
        // Clearing (or a single letter) empties the old results straight away.
        guard text.count >= 2 else {
            movies = []
            series = []
            channels = []
            resultsQuery = ""
            return
        }
        // Debounce typing; a newer keystroke cancels this task.
        try? await Task.sleep(for: .milliseconds(350))
        guard !Task.isCancelled else { return }

        async let catalogue = searchCatalogue(text)
        async let live = searchChannels(text)
        let (items, foundChannels) = await (catalogue, live)

        // Ignore results for a query the user has already changed.
        guard !Task.isCancelled, text == trimmed else { return }
        movies = items.filter { $0.kind == .movie }
        series = items.filter { $0.kind == .tv }
        channels = foundChannels
        resultsQuery = text

        // Remember searches that found something, once typing has stopped.
        guard hasResults, text.count >= 3 else { return }
        try? await Task.sleep(for: .seconds(2))
        guard !Task.isCancelled, text == trimmed else { return }
        var recent = settings.prefs.recentSearches.filter { $0.caseInsensitiveCompare(text) != .orderedSame }
        recent.insert(text, at: 0)
        settings.prefs.recentSearches = Array(recent.prefix(6))
    }

    private func searchCatalogue(_ text: String) async -> [TMDBItem] {
        guard !settings.tmdbToken.isEmpty else { return [] }
        return (try? await settings.tmdb.search(text)) ?? []
    }

    private func searchChannels(_ text: String) async -> [XtreamChannel] {
        guard settings.xtream.isConfigured else { return [] }
        let all = (try? await XtreamCache.shared.liveStreams(settings.xtreamClient)) ?? []
        return Array(all.filter { settings.isVisible($0) && $0.name.localizedCaseInsensitiveContains(text) }.prefix(40))
    }

    private func play(_ index: Int) {
        let client = settings.xtreamClient
        let channel = channels[index]
        guard let url = client.liveURL(for: channel, format: settings.prefs.liveFormat) else { return }
        playback = PlaybackRequest(
            url: url,
            title: channel.name,
            artworkURL: channel.icon.flatMap { URL(string: $0) },
            sourceName: String(localized: "Search"),
            isLive: true,
            httpHeaders: client.requestHeaders,
            live: LiveContext(channels: channels, index: index)
        )
    }
}

/// One key of the search keyboard.
private struct KeyLabel: View {
    let text: String
    @Environment(\.isFocused) private var isFocused

    var body: some View {
        Text(text)
            .font(.system(size: 38, weight: .medium))
            .foregroundStyle(isFocused ? Theme.ink : Color.white)
            .frame(width: 72, height: 64)
            .background(
                RoundedRectangle(cornerRadius: 14, style: .continuous)
                    .fill(isFocused ? Color.white : Color.clear)
            )
            .animation(.easeOut(duration: 0.12), value: isFocused)
    }
}
