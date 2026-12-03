import SwiftUI

/// Sports: your teams' fixtures today and over the next days, your teams, and the tables on the
/// right. The rules are the iPhone's, in ios/Sources/App/Sports/SportsView.swift; keep the two
/// in step.
struct SportsPage: View {
    @EnvironmentObject private var settings: AppSettings
    @ObservedObject private var liveScores = LiveScores.shared
    @State private var fixtures: [Fixture] = []
    @State private var loading = false
    /// Today's games in each followed competition that has some.
    @State private var competitionGames: [(competition: FavouriteCompetition, fixtures: [Fixture])] = []

    private var teams: [FavouriteTeam] { settings.prefs.favouriteTeams }
    private var competitions: [FavouriteCompetition] { settings.prefs.favouriteCompetitions }
    private var days: Int { settings.prefs.sportsDaysAhead }

    /// On today, or already under way.
    private var today: [Fixture] {
        fixtures.filter { Calendar.current.isDateInToday($0.guideTime) || $0.guideTime <= Date() }
    }

    var body: some View {
        let today = today
        let todayIDs = Set(today.map(\.id))
        let later = fixtures.filter { !todayIDs.contains($0.id) }
        ScrollView {
            VStack(alignment: .leading, spacing: 28) {
                header
                if teams.isEmpty {
                    chooseTeams.padding(.horizontal, 32)
                } else if loading && fixtures.isEmpty {
                    ProgressView().frame(maxWidth: .infinity).padding(.top, 40)
                } else if fixtures.isEmpty {
                    Text("No fixtures for your teams in the next \(days) days.")
                        .foregroundStyle(.secondary)
                        .padding(.horizontal, 32)
                }
                if !today.isEmpty { row(String(localized: "Today"), today) }
                ForEach(competitionGames, id: \.competition.id) { entry in
                    row(String(localized: "\(entry.competition.name) · \(entry.fixtures.count) today"), entry.fixtures)
                }
                if !teams.isEmpty {
                    HStack(alignment: .top, spacing: 0) {
                        VStack(alignment: .leading, spacing: 28) {
                            if !later.isEmpty { comingUp(later) }
                            myTeams
                        }
                        .frame(maxWidth: 732, alignment: .leading)
                        TablesColumn(teams: teams)
                            .frame(width: 424)
                            .padding(.trailing, 32)
                    }
                }
            }
            .padding(.top, 8)
            .padding(.bottom, 32)
        }
        .navigationTitle("Sports")
        .toolbar(removing: .title)
        .task(id: teams.map(\.id).joined(separator: ",") + "|\(days)") { await load() }
        .task(id: competitions.map(\.id)) {
            competitionGames = competitions.isEmpty ? [] : await SportsLoader.today(in: competitions, teams: teams)
        }
        .task { await liveScores.run() }
    }

    private var header: some View {
        HStack {
            VStack(alignment: .leading, spacing: 2) {
                Text("Sports").font(.system(size: 28, weight: .black))
                Text("Next \(days) days · all competitions")
                    .font(.system(size: 13, weight: .semibold))
                    .foregroundStyle(.secondary)
            }
            Spacer()
            NavigationLink {
                TeamsManagerView()
            } label: {
                Label("My Teams", systemImage: "star")
            }
            .buttonStyle(.glass)
            .controlSize(.large)
        }
        .padding(.horizontal, 32)
    }

    private var chooseTeams: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text("Choose your teams to see when they next play or race, with live scores and the channels showing each match.")
                .foregroundStyle(.secondary)
            NavigationLink {
                TeamsManagerView()
            } label: {
                Label("Choose teams", systemImage: "star").foregroundStyle(Theme.ink)
            }
            .buttonStyle(.glassProminent)
            .tint(.white)
            .controlSize(.large)
        }
        .padding(18)
        .glassPanel()
    }

    private func row(_ title: String, _ fixtures: [Fixture]) -> some View {
        Rail(title: title) {
            ForEach(fixtures) { fixture in
                NavigationLink(value: fixture) { FixtureTile(fixture: fixture, width: 300) }
                    .buttonStyle(.plain)
                    .matchReminderMenu(fixture)
            }
        }
    }

    private func comingUp(_ fixtures: [Fixture]) -> some View {
        VStack(alignment: .leading, spacing: 14) {
            RailTitle(text: "Coming up")
            LazyVStack(spacing: 8) {
                ForEach(fixtures) { fixture in
                    HStack(spacing: 8) {
                        NavigationLink(value: fixture) { UpcomingFixtureRow(fixture: fixture).contentShape(.rect) }
                            .buttonStyle(.plain)
                            .matchReminderMenu(fixture)
                        MatchReminderButton(fixture: fixture, iconOnly: true)
                            .buttonStyle(.glass)
                            .buttonBorderShape(.circle)
                            .controlSize(.large)
                    }
                }
            }
            .padding(.horizontal, 32)
        }
    }

    /// Small cards that wrap, so they stay clear of the tables.
    private var myTeams: some View {
        VStack(alignment: .leading, spacing: 14) {
            RailTitle(text: "My Teams")
            LazyVGrid(columns: [GridItem(.adaptive(minimum: 200), spacing: 10)], spacing: 10) {
                ForEach(teams) { team in
                    let next = fixtures.first {
                        $0.followed.contains(team.name) && liveScores.score(for: $0)?.phase != .finished
                    }
                    if let next {
                        NavigationLink(value: next) { TeamCard(team: team, next: next) }.buttonStyle(.plain)
                    } else {
                        TeamCard(team: team, next: nil)
                    }
                }
            }
            .padding(.horizontal, 32)
        }
    }

    private func load() async {
        guard !teams.isEmpty else {
            fixtures = []
            return
        }
        loading = true
        let found = await SportsLoader.upcoming(teams: teams, days: days)
        guard !Task.isCancelled else { return }
        fixtures = found
        loading = false
    }
}

/// A followed team with its next fixture.
private struct TeamCard: View {
    let team: FavouriteTeam
    let next: Fixture?
    @State private var hovering = false

    /// "Next: Sat 5 Dec 17:30", short enough for the card.
    private var line: String {
        guard let date = next?.guideTime else { return String(localized: "No fixture soon") }
        let near = Calendar.current.isDateInToday(date) || Calendar.current.isDateInTomorrow(date)
        let day = near ? DayFormat.label(date)
            : date.formatted(.dateTime.weekday(.abbreviated).day().month(.abbreviated))
        return String(localized: "Next: \(day) \(DayFormat.time(date))")
    }

    var body: some View {
        HStack(spacing: 12) {
            Group {
                if team.isF1 {
                    Image(systemName: "flag.checkered").font(.system(size: 22, weight: .bold))
                } else {
                    AsyncImage(url: team.logo.flatMap { URL(string: $0) }) { image in
                        image.resizable().aspectRatio(contentMode: .fit)
                    } placeholder: {
                        Image(systemName: "shield").font(.system(size: 22))
                    }
                }
            }
            .frame(width: 38, height: 38)
            VStack(alignment: .leading, spacing: 2) {
                Text(team.name).font(.system(size: 14, weight: .bold))
                Text(line).font(.system(size: 12)).foregroundStyle(.secondary)
            }
            .lineLimit(1)
            Spacer(minLength: 0)
        }
        .padding(.horizontal, 14)
        .frame(height: 72)
        .glassPanel()
        .background(.white.opacity(hovering && next != nil ? 0.08 : 0), in: .rect(cornerRadius: 14))
        .contentShape(.rect)
        .onHover { hovering = $0 }
        .accessibilityElement(children: .combine)
    }
}

/// League tables for your teams' leagues, and the F1 championships. It follows the iPhone's, in
/// ios/Sources/App/Sports/LeagueTables.swift, but the buttons wrap, so every league is in reach.
private struct TablesColumn: View {
    let teams: [FavouriteTeam]
    @State private var tabs: [StandingTab] = []
    @State private var selectedID: String?
    @State private var loading = true

    private var selected: StandingTab? { tabs.first { $0.id == selectedID } ?? tabs.first }

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text("Tables")
                .font(.system(size: 20, weight: .heavy))
                .accessibilityAddTraits(.isHeader)
            if tabs.isEmpty {
                Text(loading ? "Loading tables…" : "No tables for your teams' leagues.").foregroundStyle(.secondary)
            }
            WrappingRow {
                ForEach(tabs) { tab in
                    let picked = tab.id == selected?.id
                    Button { selectedID = tab.id } label: {
                        Text(tab.title)
                            .font(.system(size: 13, weight: .bold))
                            .lineLimit(1)
                            .padding(.horizontal, 14)
                            .frame(height: 30)
                            .foregroundStyle(picked ? Theme.ink : .white)
                            .background(.white.opacity(picked ? 1 : 0.12), in: .capsule)
                            .contentShape(.capsule)
                    }
                    .buttonStyle(.plain)
                    .accessibilityAddTraits(picked ? .isSelected : [])
                }
            }
            ForEach(selected?.tables ?? []) { table in
                TableCard(table: table, showsTitle: (selected?.tables.count ?? 0) > 1)
            }
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .task(id: teams.map(\.id)) {
            loading = true
            tabs = await StandingsClient().tabs(for: teams)
            loading = false
        }
    }
}

/// One table. Your teams' rows stand out.
private struct TableCard: View {
    let table: StandingTable
    let showsTitle: Bool

    private var football: Bool { table.showsPlayedAndDifference }

    var body: some View {
        VStack(alignment: .leading, spacing: 2) {
            if showsTitle {
                Text(table.title.uppercased())
                    .font(.system(size: 12, weight: .heavy))
                    .foregroundStyle(.secondary)
                    .padding(.horizontal, 10)
                    .padding(.bottom, 4)
            }
            columns(rank: "#", name: Text(football ? "TEAM" : "NAME"), played: football ? "P" : "WINS",
                    difference: "GD", points: "PTS")
                .font(.system(size: 11, weight: .heavy))
                .foregroundStyle(.secondary)
                .padding(.vertical, 4)
            ForEach(table.rows) { row in
                columns(rank: "\(row.rank)", name: name(row),
                        played: (row.played ?? "—").replacingOccurrences(of: " wins", with: ""),
                        difference: row.difference ?? "—", points: row.points)
                    .font(.system(size: 13, weight: row.isFollowed ? .heavy : .medium))
                    .monospacedDigit()
                    .padding(.vertical, 7)
                    .background(.white.opacity(row.isFollowed ? 0.14 : 0), in: .rect(cornerRadius: 8))
                    .accessibilityElement(children: .combine)
            }
        }
        .padding(10)
        .glassPanel()
    }

    private func columns(rank: String, name: some View, played: String, difference: String, points: String) -> some View {
        HStack(spacing: 0) {
            Text(rank).frame(width: 30, alignment: .leading)
            name.frame(maxWidth: .infinity, alignment: .leading)
            Text(played).foregroundStyle(.secondary).frame(width: football ? 34 : 50, alignment: .trailing)
            if football { Text(difference).foregroundStyle(.secondary).frame(width: 42, alignment: .trailing) }
            Text(points).frame(width: 44, alignment: .trailing)
        }
        .padding(.horizontal, 10)
    }

    private func name(_ row: StandingRow) -> some View {
        HStack(spacing: 8) {
            if let logo = row.logo.flatMap({ URL(string: $0) }) {
                AsyncImage(url: logo) { $0.resizable().scaledToFit() } placeholder: { Color.clear }
                    .frame(width: 22, height: 22)
            }
            VStack(alignment: .leading, spacing: 1) {
                Text(row.name)
                if let detail = row.detail {
                    Text(detail).font(.system(size: 11)).foregroundStyle(.secondary)
                }
            }
            .lineLimit(1)
        }
    }
}

/// Lays its views out in a row, and starts another when the next one doesn't fit.
private struct WrappingRow: Layout {
    var spacing: CGFloat = 8

    func sizeThatFits(proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) -> CGSize {
        let frames = frames(in: proposal.width ?? .infinity, subviews)
        return CGSize(width: frames.map(\.maxX).max() ?? 0, height: frames.map(\.maxY).max() ?? 0)
    }

    func placeSubviews(in bounds: CGRect, proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) {
        for (subview, frame) in zip(subviews, frames(in: bounds.width, subviews)) {
            subview.place(at: CGPoint(x: bounds.minX + frame.minX, y: bounds.minY + frame.minY),
                          proposal: ProposedViewSize(frame.size))
        }
    }

    private func frames(in width: CGFloat, _ subviews: Subviews) -> [CGRect] {
        var frames: [CGRect] = []
        var x: CGFloat = 0, y: CGFloat = 0, height: CGFloat = 0
        for subview in subviews {
            var size = subview.sizeThatFits(.unspecified)
            size.width = min(size.width, width)
            if x > 0, x + size.width > width {
                x = 0
                y += height + spacing
                height = 0
            }
            frames.append(CGRect(origin: CGPoint(x: x, y: y), size: size))
            x += size.width + spacing
            height = max(height, size.height)
        }
        return frames
    }
}
