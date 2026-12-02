import SwiftUI

/// Home: a big picture at the top, then the rows chosen in Settings, as in the other apps.
struct HomeView: View {
    @EnvironmentObject private var settings: AppSettings
    @State private var hero: TMDBItem?

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 28) {
                if let hero {
                    // The rows slide up over the faded bottom of the picture.
                    Hero(item: hero).padding(.bottom, -200)
                }
                ForEach(settings.visibleHomeRows) { row in
                    if row == .myList {
                        TitleRow(title: row.title, items: settings.prefs.myList.reversed())
                    } else if let section = Catalog.homeSection(row) {
                        CatalogRow(section: section)
                    }
                }
            }
            .padding(.top, hero == nil ? 72 : 0)
            .padding(.bottom, 32)
        }
        .ignoresSafeArea(edges: .top)
        .toolbar(removing: .title)
        .toolbarBackgroundVisibility(.hidden, for: .windowToolbar)
        .overlay {
            if settings.tmdbToken.isEmpty {
                ContentUnavailableView("Add a TMDB token", systemImage: "key",
                                       description: Text("Open Settings (⌘,) and paste your API Read Access Token."))
            }
        }
        .navigationDestination(for: TMDBItem.self) { item in
            // The real film and series page comes next.
            Text(item.displayTitle).font(.largeTitle.bold())
        }
        .task(id: settings.tmdbToken) {
            guard !settings.tmdbToken.isEmpty else { return }
            hero = try? await settings.tmdb.trendingAll().first { $0.backdropPath != nil }
        }
    }
}

/// The picture at the top of Home, with the title over it.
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

/// A row that loads its films and series the first time it appears.
private struct CatalogRow: View {
    let section: CatalogSection
    @EnvironmentObject private var settings: AppSettings
    @State private var items: [TMDBItem] = []

    var body: some View {
        Group {
            if items.isEmpty {
                // Holds the row's place so it can load.
                Color.clear.frame(height: 1)
            } else {
                TitleRow(title: section.id, items: items, wide: section.style == .landscape)
            }
        }
        .task(id: settings.tmdbToken) {
            guard items.isEmpty, !settings.tmdbToken.isEmpty else { return }
            items = (try? await section.fetch(settings.tmdb)) ?? []
        }
    }
}

/// A titled row of films and series that scrolls sideways.
private struct TitleRow: View {
    let title: String
    let items: [TMDBItem]
    var wide = false

    var body: some View {
        if !items.isEmpty {
            VStack(alignment: .leading, spacing: 14) {
                Text(title.localizedUI)
                    .font(.system(size: 20, weight: .heavy))
                    .padding(.leading, 32)
                ScrollView(.horizontal, showsIndicators: false) {
                    LazyHStack(alignment: .top, spacing: 16) {
                        ForEach(items, id: \.uid) { item in
                            NavigationLink(value: item) {
                                if wide {
                                    WideCard(item: item)
                                } else {
                                    PosterTile(item: item)
                                }
                            }
                            .buttonStyle(.plain)
                            .contextMenu { TitleMenu(item: item) }
                        }
                    }
                    .padding(.horizontal, 32)
                }
                .scrollClipDisabled()
            }
        }
    }
}

/// A poster with its title along the bottom.
private struct PosterTile: View {
    let item: TMDBItem

    var body: some View {
        Artwork(url: item.posterURL, title: item.displayTitle)
            .overlay(alignment: .bottomLeading) {
                Text(item.displayTitle)
                    .font(.system(size: 13, weight: .bold))
                    .lineLimit(2)
                    .padding(10)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .background(LinearGradient(colors: [.clear, .black.opacity(0.75)], startPoint: .top, endPoint: .bottom))
            }
            .frame(width: 128, height: 192)
            .clipShape(.rect(cornerRadius: 12))
            .modifier(HoverLift())
    }
}

/// A wide picture with the title and year under it.
private struct WideCard: View {
    let item: TMDBItem

    var body: some View {
        VStack(alignment: .leading, spacing: 9) {
            Artwork(url: item.backdropURL ?? item.posterURL, title: item.displayTitle)
                .frame(width: 260, height: 146)
                .clipShape(.rect(cornerRadius: 12))
                .modifier(HoverLift())
            VStack(alignment: .leading, spacing: 2) {
                Text(item.displayTitle)
                    .font(.system(size: 14, weight: .bold))
                    .lineLimit(1)
                Text([item.kind == .movie ? "Film" : "Series", item.year].compactMap { $0 }.joined(separator: " · "))
                    .font(.system(size: 12))
                    .foregroundStyle(.secondary)
            }
        }
        .frame(width: 260, alignment: .leading)
    }
}

/// Cards lift a little under the pointer.
private struct HoverLift: ViewModifier {
    @State private var hovering = false

    func body(content: Content) -> some View {
        content
            .scaleEffect(hovering ? 1.03 : 1)
            .shadow(color: .black.opacity(hovering ? 0.4 : 0), radius: 15, y: 10)
            .animation(.easeOut(duration: 0.15), value: hovering)
            .onHover { hovering = $0 }
    }
}

#Preview {
    NavigationStack { HomeView() }
        .environmentObject(AppSettings())
        .frame(width: 1220, height: 900)
        .preferredColorScheme(.dark)
}
