import SwiftUI

/// A film or series: the picture, details, episodes and more like it. Keep it in step with the
/// iPhone's, ios/Sources/App/Title/TitleView.swift.
struct TitleView: View {
    let item: TMDBItem
    /// From Continue Watching: what to look for streams for straight away.
    var opening: StreamTarget? = nil
    @EnvironmentObject private var settings: AppSettings
    @EnvironmentObject private var streams: StreamsModel
    @ObservedObject private var history = WatchHistory.shared

    @State private var details: TMDBDetails?
    @State private var season: Int?
    @State private var episodes: [TVEpisode] = []

    private var imdbID: String? { details?.externalIds?.imdbId }

    private var seasons: [TVSeasonSummary] {
        (details?.seasons ?? []).filter { $0.seasonNumber > 0 }
    }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 32) {
                header.padding(.horizontal, 32)
                if !seasons.isEmpty {
                    episodeList.padding(.horizontal, 20)
                }
                TitleRow(title: "More like this",
                         items: Array((details?.recommendations?.results ?? []).prefix(20)))
            }
            .padding(.top, 84)
            .padding(.bottom, 32)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(alignment: .top) { backdrop }
        }
        .ignoresSafeArea(edges: .top)
        .navigationTitle(item.displayTitle)
        .toolbar(removing: .title)
        .toolbarBackgroundVisibility(.hidden, for: .windowToolbar)
        .onAppear {
            if let opening { streams.show(opening) }
        }
        .task { await load() }
        .task(id: season) { await loadEpisodes() }
        .onDisappear { streams.close(item) }
    }

    // MARK: - Header

    private var backdrop: some View {
        Artwork(url: item.backdropURL ?? item.posterURL)
            .frame(height: 560)
            .overlay {
                // Keeps the text readable over a bright picture.
                LinearGradient(stops: [.init(color: Theme.base.opacity(0.9), location: 0),
                                       .init(color: Theme.base.opacity(0.75), location: 0.28),
                                       .init(color: .clear, location: 0.62)],
                               startPoint: .leading, endPoint: .trailing)
            }
            .mask {
                LinearGradient(stops: [.init(color: .black, location: 0.5), .init(color: .clear, location: 1)],
                               startPoint: .top, endPoint: .bottom)
            }
            .backgroundExtensionEffect()
            .accessibilityHidden(true)
    }

    private var header: some View {
        VStack(alignment: .leading, spacing: 11) {
            Text(item.displayTitle)
                .font(.system(size: 50, weight: .black))
                .lineLimit(2)
                .minimumScaleFactor(0.6)
            Text(info)
                .font(.system(size: 13, weight: .semibold))
                .foregroundStyle(.secondary)
            if let overview = item.overview, !overview.isEmpty {
                Text(overview)
                    .font(.system(size: 15))
                    .lineSpacing(3)
                    .frame(maxWidth: 540, alignment: .leading)
            }
            HStack(spacing: 10) {
                playButton
                Button("My List", systemImage: settings.isInMyList(item) ? "checkmark" : "plus") {
                    settings.toggleMyList(item)
                }
                .buttonStyle(.glass)
            }
            .controlSize(.large)
            .padding(.top, 6)
        }
        .frame(maxWidth: 640, alignment: .leading)
    }

    @ViewBuilder
    private var playButton: some View {
        if let play {
            Button {
                streams.show(play.target)
                // Brings its season up if you were looking at another one.
                season = play.target.watch?.season ?? season
            } label: {
                Label(play.label, systemImage: "play.fill").foregroundStyle(Theme.ink)
            }
            .buttonStyle(.glassProminent)
            .tint(.white)
        } else if details == nil {
            ProgressView().controlSize(.small)
        } else if imdbID == nil {
            Text("Can't be played: this title has no IMDb id for addons to look up.")
                .font(.callout)
                .foregroundStyle(.secondary)
        }
    }

    /// Play (or resume) for a film; for a series, the episode you're part-way through, else
    /// the first episode.
    private var play: (target: StreamTarget, label: String)? {
        guard let imdbID else { return nil }
        if item.kind == .movie {
            let target = StreamTarget.movie(item: item, imdbID: imdbID)
            if let entry = history.entry(item: item), entry.isResumable {
                return (target, String(localized: "Resume · \(entry.timeLeftLabel)"))
            }
            return (target, String(localized: "Play"))
        }
        if let latest = history.latestEpisode(of: item), latest.isResumable,
           let season = latest.context.season, let episode = latest.context.episode {
            return (.episode(item: item, imdbID: imdbID, season: season, episode: episode,
                             name: latest.context.episodeName),
                    String(localized: "Resume S\(season) · E\(episode)"))
        }
        guard let first = seasons.first else { return nil }
        let name = episodes.first { $0.seasonNumber == first.seasonNumber && $0.episodeNumber == 1 }?.name
        return (.episode(item: item, imdbID: imdbID, season: first.seasonNumber, episode: 1, name: name),
                String(localized: "Play S\(first.seasonNumber) · E1"))
    }

    /// "2024 · Drama · ★ 8.1 · 2 seasons".
    private var info: String {
        var parts: [String] = []
        if let year = item.year { parts.append(year) }
        let genres = details?.genres?.prefix(2).map(\.name) ?? item.genreNames
        if !genres.isEmpty { parts.append(genres.joined(separator: ", ")) }
        if let rating = item.rating { parts.append("★ \(rating)") }
        if let runtime = details?.runtime, runtime > 0 {
            parts.append(runtime >= 60 ? "\(runtime / 60)h \(runtime % 60)m" : "\(runtime)m")
        }
        if let count = details?.numberOfSeasons {
            parts.append(String(localized: "\(count) seasons"))
        }
        return parts.joined(separator: " · ")
    }

    // MARK: - Episodes

    private var episodeList: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack(spacing: 14) {
                Text("Episodes")
                    .font(.system(size: 20, weight: .heavy))
                seasonMenu
                Spacer()
            }
            .padding(.horizontal, 12)

            LazyVStack(spacing: 4) {
                ForEach(episodes) { episode in
                    row(episode)
                }
            }
        }
        .frame(maxWidth: 1000)
    }

    /// Beside the heading, where the picture is dark enough for it to stand out.
    private var seasonMenu: some View {
        Menu {
            Picker("Season", selection: $season) {
                ForEach(seasons) { Text(name(of: $0)).tag($0.seasonNumber) }
            }
            .pickerStyle(.inline)
            .labelsHidden()
        } label: {
            HStack(spacing: 8) {
                Text(seasons.first { $0.seasonNumber == season }.map { name(of: $0) } ?? String(localized: "Season"))
                Image(systemName: "chevron.down").font(.system(size: 10, weight: .semibold))
            }
            .font(.system(size: 13))
            .padding(.horizontal, 15)
            .frame(height: 28)
            .contentShape(.capsule)
        }
        // Menus ignore the glass button style, so the glass goes round it, to match My List.
        .menuStyle(.button)
        .buttonStyle(.plain)
        .menuIndicator(.hidden)
        .fixedSize()
        .glassEffect(.regular.interactive(), in: .capsule)
    }

    private func name(of season: TVSeasonSummary) -> String {
        season.name ?? String(localized: "Season \(season.seasonNumber)")
    }

    private func row(_ episode: TVEpisode) -> some View {
        let target = imdbID.map {
            StreamTarget.episode(item: item, imdbID: $0, season: episode.seasonNumber,
                                 episode: episode.episodeNumber, name: episode.name)
        }
        return Button {
            if let target { streams.show(target) }
        } label: {
            EpisodeRow(item: item, episode: episode,
                       selected: target != nil && streams.target?.id == target?.id)
        }
        .buttonStyle(.plain)
        .contextMenu {
            if let context = target?.watch {
                let watched = history.isWatched(item, season: episode.seasonNumber, episode: episode.episodeNumber)
                Button(watched ? "Mark as unwatched" : "Mark as watched",
                       systemImage: watched ? "eye.slash" : "checkmark.circle") {
                    history.setWatched(!watched, context: context)
                }
            }
        }
    }

    // MARK: - Loading

    private func load() async {
        guard details == nil, !settings.tmdbToken.isEmpty else { return }
        details = try? await settings.tmdb.details(for: item)
        if item.kind == .tv, season == nil {
            // Opens on the season you're watching, else the first.
            season = opening?.watch?.season ?? history.latestEpisode(of: item)?.context.season
                ?? seasons.first?.seasonNumber
        }
    }

    private func loadEpisodes() async {
        guard let season else { return }
        let loaded = try? await settings.tmdb.episodes(tvID: item.id, season: season)
        // Another season was picked in the meantime.
        guard !Task.isCancelled else { return }
        episodes = loaded ?? []
    }
}

/// An episode: still, number and name, date, length and overview, and a tick once it's watched.
private struct EpisodeRow: View {
    let item: TMDBItem
    let episode: TVEpisode
    let selected: Bool
    @ObservedObject private var history = WatchHistory.shared
    @State private var hovering = false

    private var entry: WatchEntry? {
        history.entry(item: item, season: episode.seasonNumber, episode: episode.episodeNumber)
    }

    private var watched: Bool {
        history.isWatched(item, season: episode.seasonNumber, episode: episode.episodeNumber)
    }

    var body: some View {
        HStack(spacing: 18) {
            Artwork(url: episode.stillURL)
                .frame(width: 160, height: 90)
                .clipShape(.rect(cornerRadius: 10))
                .overlay(alignment: .bottom) {
                    if let entry, entry.isResumable {
                        ProgressView(value: entry.fraction).tint(.white).padding(8)
                    }
                }
            VStack(alignment: .leading, spacing: 3) {
                Text(verbatim: "\(episode.episodeNumber). \(episode.name ?? String(localized: "Episode \(episode.episodeNumber)"))")
                    .font(.system(size: 15, weight: .bold))
                    .lineLimit(1)
                Text(detail)
                    .font(.system(size: 12, weight: .medium))
                    .foregroundStyle(.secondary)
                if let overview = episode.overview, !overview.isEmpty {
                    Text(overview)
                        .font(.system(size: 13))
                        .lineLimit(2)
                }
            }
            Spacer(minLength: 0)
            if watched {
                Image(systemName: "checkmark.circle.fill")
                    .font(.system(size: 22))
                    .symbolRenderingMode(.palette)
                    .foregroundStyle(Theme.ink, .white)
                    .accessibilityLabel("Watched")
            } else if selected {
                Image(systemName: "chevron.right")
                    .font(.system(size: 14, weight: .bold))
            }
        }
        .padding(.horizontal, 12)
        .padding(.vertical, 10)
        .background(.white.opacity(selected ? 0.16 : hovering ? 0.08 : 0), in: .rect(cornerRadius: 14))
        // Makes the gaps clickable too.
        .contentShape(.rect(cornerRadius: 14))
        .onHover { hovering = $0 }
        .accessibilityElement(children: .combine)
    }

    /// "26 Nov 2026 · 47 min · 23 min left".
    private var detail: String {
        var parts: [String] = []
        if let air = DayFormat.parseDay(episode.airDate) {
            let day = air.formatted(date: .abbreviated, time: .omitted)
            parts.append(air > Date() ? String(localized: "Airs \(day)") : day)
        }
        if let runtime = episode.runtime, runtime > 0 { parts.append(String(localized: "\(runtime) min")) }
        if let entry, entry.isResumable { parts.append(entry.timeLeftLabel) }
        return parts.joined(separator: " · ")
    }
}
