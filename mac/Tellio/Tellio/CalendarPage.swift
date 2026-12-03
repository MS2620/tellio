import SwiftUI

/// A month of what's coming out from My List: new episodes, and films on their release day.
/// Click a day to see what's on it, on the right.
struct CalendarPage: View {
    @EnvironmentObject private var settings: AppSettings
    /// The day that's picked. Its month is the one on show.
    @State private var day = Calendar.current.startOfDay(for: Date())
    @State private var releases: [Date: [Release]] = [:]
    @State private var loading = false
    @State private var dates = ReleaseDates()

    /// Whole weeks, so a few days either side of the month show too.
    private var weeks: [[Date]] {
        let calendar = Calendar.current
        guard let month = calendar.dateInterval(of: .month, for: day) else { return [] }
        var weeks: [[Date]] = []
        var start = calendar.dateInterval(of: .weekOfYear, for: month.start)?.start
        while let first = start, first < month.end {
            weeks.append((0..<7).compactMap { calendar.date(byAdding: .day, value: $0, to: first) }
                .map { calendar.startOfDay(for: $0) })
            start = calendar.date(byAdding: .day, value: 7, to: first)
        }
        return weeks
    }

    private var loadKey: String {
        settings.prefs.myList.map(\.uid).joined(separator: ",")
            + "|\(settings.tmdbToken.count)|\(weeks.first?.first?.timeIntervalSince1970 ?? 0)"
    }

    var body: some View {
        HStack(alignment: .top, spacing: 24) {
            VStack(spacing: 14) {
                header.frame(height: 36)
                month
            }
            .frame(maxWidth: 1000)
            dayList.frame(width: 320)
        }
        .padding(.horizontal, 32)
        .padding(.top, 8)
        .padding(.bottom, 32)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        .navigationTitle("Calendar")
        .toolbar(removing: .title)
        .task(id: loadKey) { await load() }
    }

    private var header: some View {
        HStack(spacing: 8) {
            Text(day, format: .dateTime.month(.wide).year())
                .font(.system(size: 28, weight: .black))
                .lineLimit(1)
                .accessibilityAddTraits(.isHeader)
            if loading { ProgressView().controlSize(.small).padding(.leading, 4) }
            Spacer()
            Button("Previous month", systemImage: "chevron.left") { move(-1) }
                .labelStyle(.iconOnly)
                .help("Previous month")
            Button("Today") { day = Calendar.current.startOfDay(for: Date()) }
            Button("Next month", systemImage: "chevron.right") { move(1) }
                .labelStyle(.iconOnly)
                .help("Next month")
        }
        .buttonStyle(.glass)
    }

    private var month: some View {
        VStack(spacing: 6) {
            HStack(spacing: 6) {
                ForEach(weeks.first ?? [], id: \.self) { date in
                    Text(date, format: .dateTime.weekday(.abbreviated))
                        .font(.system(size: 12, weight: .bold))
                        .foregroundStyle(.secondary)
                        .frame(maxWidth: .infinity)
                }
            }
            ForEach(weeks, id: \.self) { week in
                HStack(spacing: 6) {
                    ForEach(week, id: \.self) { date in
                        Button { day = date } label: {
                            DayCell(date: date, releases: releases[date] ?? [], picked: date == day,
                                    inMonth: Calendar.current.isDate(date, equalTo: day, toGranularity: .month))
                        }
                        .buttonStyle(.plain)
                    }
                }
            }
        }
    }

    /// What's out on the picked day.
    private var dayList: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text(DayFormat.label(day))
                .font(.system(size: 20, weight: .heavy))
                .lineLimit(1)
                .frame(height: 36)
                .accessibilityAddTraits(.isHeader)
            if let out = releases[day] {
                ScrollView {
                    LazyVStack(spacing: 10) {
                        ForEach(out) { release in
                            NavigationLink(value: release.item) { ReleaseCard(release: release) }
                                .buttonStyle(.plain)
                                .contextMenu { TitleMenu(item: release.item) }
                        }
                    }
                }
            } else {
                Text(note).foregroundStyle(.secondary)
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
    }

    private var note: LocalizedStringKey {
        if settings.tmdbToken.isEmpty {
            return "Add your TMDB token in Settings › Connections to see release dates."
        }
        if settings.prefs.myList.isEmpty { return "Add films and series to My List to see when they come out." }
        return loading ? "Loading…" : "Nothing from My List on this day."
    }

    /// This month opens on today, and any other on its first day.
    private func move(_ months: Int) {
        let calendar = Calendar.current
        guard let date = calendar.date(byAdding: .month, value: months, to: day),
              let first = calendar.dateInterval(of: .month, for: date)?.start else { return }
        let today = calendar.startOfDay(for: Date())
        day = calendar.isDate(today, equalTo: first, toGranularity: .month) ? today : first
    }

    private func load() async {
        guard !settings.tmdbToken.isEmpty, let from = weeks.first?.first else {
            releases = [:]
            loading = false
            return
        }
        loading = true
        let tmdb = settings.tmdb
        let dates = dates
        var found: [Release] = []
        await withTaskGroup(of: [Release].self) { group in
            for item in settings.prefs.myList {
                group.addTask { await dates.releases(of: item, from: from, tmdb: tmdb) }
            }
            for await list in group { found += list }
        }
        // Moving to another month cuts this short, and the load for that month takes over.
        guard !Task.isCancelled else { return }
        releases = Dictionary(grouping: found.sorted { $0.item.displayTitle < $1.item.displayTitle }, by: \.date)
        loading = false
    }
}

/// A film, or a series with its episodes from one day.
private struct Release: Identifiable {
    let item: TMDBItem
    let date: Date
    /// None for a film.
    var episodes: [TVEpisode] = []

    var id: String { item.uid }

    /// "S2 · E4 · Name", "S2 · E1–8" when several come out together, or "Film".
    var detail: String {
        guard let first = episodes.first, let last = episodes.last else { return String(localized: "Film") }
        let number = "S\(first.seasonNumber) · E\(first.episodeNumber)"
        if episodes.count > 1 { return "\(number)–\(last.episodeNumber)" }
        return [number, first.name].compactMap { $0 }.joined(separator: " · ")
    }
}

/// When things in My List come out. It keeps what TMDB said, so moving between months is quick.
private actor ReleaseDates {
    private var films: [Int: TMDBItem] = [:]
    private var series: [Int: TMDBDetails] = [:]
    private var seasons: [String: [TVEpisode]] = [:]

    func releases(of item: TMDBItem, from: Date, tmdb: TMDBClient) async -> [Release] {
        item.kind == .movie ? await film(item, tmdb: tmdb) : await episodes(of: item, from: from, tmdb: tmdb)
    }

    /// A date that's missing or still to come is looked up again, because those move.
    private func film(_ item: TMDBItem, tmdb: TMDBClient) async -> [Release] {
        var date = DayFormat.parseDay(item.releaseDate)
        if (date ?? .distantFuture) > Date() {
            if films[item.id] == nil { films[item.id] = try? await tmdb.item(.movie, id: item.id) }
            date = DayFormat.parseDay(films[item.id]?.releaseDate) ?? date
        }
        guard let date else { return [] }
        return [Release(item: item, date: Calendar.current.startOfDay(for: date))]
    }

    /// Goes through the seasons from the newest, back to the one that was on at `from`.
    private func episodes(of show: TMDBItem, from: Date, tmdb: TMDBClient) async -> [Release] {
        if series[show.id] == nil { series[show.id] = try? await tmdb.tvDetails(id: show.id) }
        guard let details = series[show.id] else { return [] }
        // It finished before then.
        if details.nextEpisodeToAir == nil,
           let last = DayFormat.parseDay(details.lastEpisodeToAir?.airDate), last < from { return [] }

        var days: [Date: [TVEpisode]] = [:]
        for season in (details.seasons ?? []).map(\.seasonNumber).filter({ $0 > 0 }).sorted(by: >) {
            let key = "\(show.id)-\(season)"
            if seasons[key] == nil { seasons[key] = try? await tmdb.episodes(tvID: show.id, season: season) }
            var start = Date.distantFuture
            for episode in seasons[key] ?? [] {
                guard let date = DayFormat.parseDay(episode.airDate) else { continue }
                start = min(start, date)
                if date >= from { days[Calendar.current.startOfDay(for: date), default: []].append(episode) }
            }
            if start < from { break }
        }
        // The next episode can have a date before its season's list does.
        if let next = details.nextEpisodeToAir, let date = DayFormat.parseDay(next.airDate), date >= from,
           !days.values.joined().contains(where: { $0.id == next.id }) {
            days[Calendar.current.startOfDay(for: date), default: []].append(next)
        }
        return days.map { date, episodes in
            Release(item: show, date: date, episodes: episodes.sorted { $0.episodeNumber < $1.episodeNumber })
        }
    }
}

/// A day in the month, with the poster of what's out.
private struct DayCell: View {
    let date: Date
    let releases: [Release]
    let picked: Bool
    let inMonth: Bool
    @State private var hovering = false

    var body: some View {
        let shape = RoundedRectangle(cornerRadius: 10, style: .continuous)
        let today = Calendar.current.isDateInToday(date)
        ZStack {
            if let first = releases.first {
                Artwork(url: first.item.posterURL)
                LinearGradient(colors: [.black.opacity(0.5), .black.opacity(0.1), .black.opacity(0.85)],
                               startPoint: .top, endPoint: .bottom)
            } else {
                Color.white.opacity(0.05)
            }
        }
        .overlay(alignment: .topLeading) {
            Text(verbatim: "\(Calendar.current.component(.day, from: date))")
                .font(.system(size: 13, weight: .bold))
                .foregroundStyle(today ? Theme.ink : .white)
                .frame(minWidth: 22, minHeight: 22)
                .background(today ? .white : .clear, in: .circle)
                .padding(5)
        }
        .overlay(alignment: .bottomLeading) {
            if let first = releases.first {
                VStack(alignment: .leading, spacing: 1) {
                    Text(first.item.displayTitle).lineLimit(2)
                    if releases.count > 1 { Text(verbatim: "+\(releases.count - 1)") }
                }
                .font(.system(size: 11, weight: .semibold))
                .multilineTextAlignment(.leading)
                .padding(7)
            }
        }
        .clipShape(shape)
        .overlay {
            shape.strokeBorder(.white.opacity(picked ? 1 : hovering ? 0.35 : 0.08), lineWidth: picked ? 2 : 1)
        }
        .opacity(inMonth ? 1 : 0.4)
        .contentShape(shape)
        .onHover { hovering = $0 }
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(date.formatted(.dateTime.weekday(.wide).day().month(.wide)))
        .accessibilityValue(releases.map(\.item.displayTitle).joined(separator: ", "))
        .accessibilityAddTraits(picked ? .isSelected : [])
    }
}

private struct ReleaseCard: View {
    let release: Release
    @State private var hovering = false

    var body: some View {
        HStack(spacing: 12) {
            Artwork(url: release.episodes.first?.stillURL ?? release.item.backdropURL ?? release.item.posterURL)
                .frame(width: 112, height: 63)
                .clipShape(.rect(cornerRadius: 8))
            VStack(alignment: .leading, spacing: 3) {
                Text(release.item.displayTitle)
                    .font(.system(size: 14, weight: .bold))
                    .lineLimit(2)
                Text(release.detail)
                    .font(.system(size: 12))
                    .foregroundStyle(.secondary)
                    .lineLimit(2)
            }
            .multilineTextAlignment(.leading)
            Spacer(minLength: 0)
        }
        .padding(10)
        .glassPanel()
        .background(.white.opacity(hovering ? 0.08 : 0), in: .rect(cornerRadius: 14))
        .contentShape(.rect)
        .onHover { hovering = $0 }
        .accessibilityElement(children: .combine)
    }
}
