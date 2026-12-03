import SwiftUI

/// Home: a big picture at the top, then the rows chosen in Settings, as in the other apps.
struct HomeView: View {
    @EnvironmentObject private var settings: AppSettings

    var body: some View {
        HeroPage {
            ContinueWatchingRail()
            ForEach(settings.visibleHomeRows) { row in
                switch row {
                case .myList: MyListRail()
                case .channels: FavouriteChannelsRail()
                case .teams: UpcomingFixturesRail()
                default:
                    if let section = Catalog.homeSection(row) { CatalogRail(section: section) }
                }
            }
        }
        .overlay {
            if settings.tmdbToken.isEmpty {
                ContentUnavailableView("Add a TMDB token", systemImage: "key",
                                       description: Text("Open Settings (⌘,) and paste your API Read Access Token."))
            }
        }
    }
}

/// A big picture of something trending, with rows under it. Home, Movies and Series use it.
struct HeroPage<Rows: View>: View {
    /// Only films or only series. Nil is either.
    var kind: MediaType?
    @ViewBuilder let rows: Rows
    @EnvironmentObject private var settings: AppSettings
    @State private var hero: TMDBItem?

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 28) {
                if let hero {
                    // The rows slide up over the faded bottom of the picture.
                    Hero(item: hero).padding(.bottom, -200)
                }
                rows
            }
            .padding(.top, hero == nil ? 72 : 0)
            .padding(.bottom, 32)
        }
        .ignoresSafeArea(edges: .top)
        .toolbar(removing: .title)
        .toolbarBackgroundVisibility(.hidden, for: .windowToolbar)
        .task(id: settings.tmdbToken) { await loadHero() }
    }

    private func loadHero() async {
        guard !settings.tmdbToken.isEmpty else { return }
        let tmdb = settings.tmdb
        let trending = if let kind { try? await tmdb.trending(kind) } else { try? await tmdb.trendingAll() }
        guard let first = trending?.first(where: { $0.backdropPath != nil }) else { return }
        hero = first
    }
}

/// The picture itself, with the title over it.
private struct Hero: View {
    let item: TMDBItem
    @EnvironmentObject private var settings: AppSettings

    var body: some View {
        ZStack(alignment: .topLeading) {
            Artwork(url: item.backdropURL ?? item.posterURL)
                .frame(height: 600)
                .overlay {
                    LinearGradient(colors: [Theme.base.opacity(0.85), .clear], startPoint: .leading, endPoint: .center)
                }
                .mask {
                    LinearGradient(stops: [.init(color: .black, location: 0.54), .init(color: .clear, location: 1)],
                                   startPoint: .top, endPoint: .bottom)
                }
                // Carries the picture on under the sidebar.
                .backgroundExtensionEffect()

            VStack(alignment: .leading, spacing: 12) {
                Text(item.kind == .movie ? "TRENDING · FILM" : "TRENDING · SERIES")
                    .font(.system(size: 12, weight: .heavy))
                    .tracking(1)
                Text(item.displayTitle)
                    .font(.system(size: 54, weight: .black))
                    .lineLimit(2)
                Text(item.overview ?? "")
                    .font(.system(size: 15))
                    .lineLimit(3)
                    .frame(maxWidth: 500, alignment: .leading)
                HStack(spacing: 10) {
                    NavigationLink(value: item) {
                        Label("Play", systemImage: "play.fill").foregroundStyle(Theme.ink)
                    }
                    .buttonStyle(.glassProminent)
                    .tint(.white)
                    Button("My List", systemImage: settings.isInMyList(item) ? "checkmark" : "plus") {
                        settings.toggleMyList(item)
                    }
                    .buttonStyle(.glass)
                }
                .controlSize(.large)
                .padding(.top, 6)
            }
            .padding(.top, 122)
            .padding(.leading, 32)
            .frame(maxWidth: 620, alignment: .leading)
        }
    }
}

#Preview {
    NavigationStack { HomeView() }
        .environmentObject(AppSettings())
        .environmentObject(StreamsModel())
        .frame(width: 1220, height: 900)
        .preferredColorScheme(.dark)
}
