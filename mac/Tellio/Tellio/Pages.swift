import SwiftUI

/// Movies, Series, Reminders and Search. Most of their rows are shared with the iPhone.

struct MoviesPage: View {
    @EnvironmentObject private var settings: AppSettings

    var body: some View {
        HeroPage(kind: .movie) {
            TokenNote()
            MyListRail(kind: .movie)
            if settings.prefs.showProviderMovies { ProviderMoviesRail() }
            ForEach(Catalog.movies) { CatalogRail(section: $0) }
        }
        .navigationTitle("Movies")
    }
}

struct SeriesPage: View {
    @EnvironmentObject private var settings: AppSettings

    var body: some View {
        HeroPage(kind: .tv) {
            TokenNote()
            MyListRail(kind: .tv)
            if settings.prefs.showProviderSeries { ProviderSeriesRail() }
            ForEach(Catalog.series) { CatalogRail(section: $0) }
        }
        .navigationTitle("Series")
    }
}

/// Says why Movies and Series are empty until there's a TMDB token.
private struct TokenNote: View {
    @EnvironmentObject private var settings: AppSettings

    var body: some View {
        if settings.tmdbToken.isEmpty {
            Text("Add your TMDB token in Settings › Connections to browse films and series.")
                .foregroundStyle(.secondary)
                .padding(.horizontal, 32)
        }
    }
}

private struct PageTitle: View {
    let text: LocalizedStringKey

    init(_ text: LocalizedStringKey) { self.text = text }

    var body: some View {
        Text(text)
            .font(.system(size: 28, weight: .black))
            .padding(.horizontal, 32)
            .padding(.top, 8)
            .accessibilityAddTraits(.isHeader)
    }
}

/// Programmes and matches you've asked to be reminded about.
struct RemindersPage: View {
    @EnvironmentObject private var settings: AppSettings
    @ObservedObject private var store = ReminderStore.shared

    private var programmes: [ProgrammeReminder] {
        store.reminders.filter { $0.end > Date() }.sorted { $0.start < $1.start }
    }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 18) {
                PageTitle("Reminders")
                if !programmes.isEmpty {
                    SettingsGroup("Programmes") {
                        ForEach(programmes) { reminder in
                            HStack(spacing: 0) {
                                Button {
                                    ChannelPlayback.play(reminder.channel, in: [reminder.channel], settings: settings,
                                                         nowPlaying: nil)
                                } label: {
                                    row(title: reminder.title, detail: "\(reminder.channelName) · \(reminder.whenLabel)") {
                                        ChannelLogo(channel: reminder.channel, width: 48, height: 30)
                                    }
                                }
                                .buttonStyle(.plain)
                                .help("Watch channel")
                                removeButton { store.remove(reminder) }
                            }
                        }
                    }
                    .padding(.horizontal, 32)
                }
                if !store.matches.isEmpty {
                    SettingsGroup("Matches") {
                        ForEach(store.matches) { reminder in
                            HStack(spacing: 0) {
                                NavigationLink(value: reminder.fixture) {
                                    row(title: reminder.title, detail: "\(reminder.fixture.competition) · \(reminder.whenLabel)") {
                                        Image(systemName: reminder.fixture.isRace ? "flag.checkered" : "sportscourt")
                                            .font(.system(size: 16, weight: .semibold))
                                            .frame(width: 48, height: 30)
                                    }
                                }
                                .buttonStyle(.plain)
                                removeButton { store.remove(fixture: reminder.fixture) }
                            }
                        }
                    }
                    .padding(.horizontal, 32)
                }
            }
            .padding(.bottom, 32)
            .frame(maxWidth: 764, alignment: .leading)
            .frame(maxWidth: .infinity, alignment: .leading)
        }
        .overlay {
            if programmes.isEmpty && store.matches.isEmpty {
                ContentUnavailableView("No reminders", systemImage: "bell",
                                       description: Text("Pick a programme in the guide, or a match in Sports, and choose Remind me."))
            }
        }
        .navigationTitle("Reminders")
        .toolbar(removing: .title)
    }

    private func removeButton(_ remove: @escaping () -> Void) -> some View {
        Button("Remove reminder", systemImage: "xmark.circle.fill", action: remove)
            .labelStyle(.iconOnly)
            .buttonStyle(.plain)
            .font(.system(size: 16))
            .foregroundStyle(.secondary)
            .frame(width: 44, height: 56)
            .contentShape(.rect)
            .help("Remove reminder")
    }

    private func row<Badge: View>(title: String, detail: String, @ViewBuilder badge: () -> Badge) -> some View {
        HStack(spacing: 12) {
            badge()
            VStack(alignment: .leading, spacing: 2) {
                Text(title).font(.system(size: 13, weight: .bold))
                Text(detail).font(.system(size: 12)).foregroundStyle(.secondary)
            }
            .lineLimit(1)
            Spacer(minLength: 8)
        }
        .padding(.leading, 14)
        .frame(height: 56)
        .contentShape(.rect)
    }
}

/// Films, series and channels matching what's typed at the top of the window.
struct SearchPage: View {
    let query: String
    @EnvironmentObject private var settings: AppSettings
    @State private var titles: [TMDBItem] = []
    @State private var channels: [XtreamChannel] = []
    @State private var epg: [Int: [XtreamEPGEntry]] = [:]
    @State private var searching = true

    private var text: String { query.trimmingCharacters(in: .whitespacesAndNewlines) }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 28) {
                TitleRow(title: "Films", items: titles.filter { $0.kind == .movie })
                TitleRow(title: "Series", items: titles.filter { $0.kind == .tv })
                if !channels.isEmpty {
                    VStack(alignment: .leading, spacing: 10) {
                        RailTitle(text: "Channels")
                        LazyVStack(spacing: 2) {
                            ForEach(channels) { channel in
                                Button {
                                    ChannelPlayback.play(channel, in: channels, settings: settings,
                                                         nowPlaying: NowNext.current(epg[channel.id], at: Date())?.title)
                                } label: {
                                    ChannelRow(channel: channel,
                                               number: settings.prefs.showChannelNumbers ? channel.number : nil,
                                               favourite: settings.prefs.favouriteChannelIDs.contains(channel.id),
                                               folderName: channel.folderName, entries: epg[channel.id], now: Date(),
                                               showsGuide: settings.prefs.showEPG)
                                }
                                .buttonStyle(.plain)
                            }
                        }
                        .padding(.horizontal, 20)
                        .frame(maxWidth: 760)
                    }
                }
            }
            .padding(.vertical, 12)
        }
        .overlay {
            if titles.isEmpty && channels.isEmpty {
                if searching { ProgressView() } else { ContentUnavailableView.search(text: text) }
            }
        }
        .navigationTitle("Search")
        .toolbar(removing: .title)
        .task(id: text) { await search() }
    }

    private func search() async {
        guard !text.isEmpty else { return }
        searching = true
        try? await Task.sleep(for: .milliseconds(300))
        guard !Task.isCancelled else { return }
        async let films = settings.tmdbToken.isEmpty ? [] : (try? settings.tmdb.search(text)) ?? []
        async let found = ChannelPlayback.search(text, settings: settings, parental: .shared, limit: 40)
        let (newTitles, newChannels) = await (films, found)
        guard !Task.isCancelled else { return }
        titles = newTitles
        channels = newChannels
        searching = false
        guard settings.prefs.showEPG else { return }
        await NowNext.load(newChannels.map(\.id).filter { epg[$0] == nil }, client: settings.xtreamClient) { batch in
            epg.merge(batch) { _, new in new }
        }
    }
}
