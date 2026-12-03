import SwiftUI

/// Pictures, rows and cards. These stand in for the iPhone's, ios/Sources/App/Home/Cards.swift,
/// under the same names, so the rows both apps share look right on the Mac.

/// A picture from a URL, with a soft placeholder (and the title) while it loads or if it's missing.
struct Artwork: View {
    let url: URL?
    var title: String? = nil

    var body: some View {
        // Drawn in an overlay, so the picture's own size can't stretch the layout.
        Color.clear
            .overlay {
                AsyncImage(url: url, transaction: Transaction(animation: .easeOut(duration: 0.2))) { phase in
                    if let image = phase.image {
                        image.resizable().scaledToFill()
                    } else {
                        ZStack(alignment: .bottomLeading) {
                            Rectangle().fill(.white.opacity(0.1))
                            if let title {
                                Text(title)
                                    .font(.system(size: 13, weight: .bold))
                                    .lineLimit(3)
                                    .padding(10)
                            }
                        }
                    }
                }
            }
            .clipped()
    }
}

struct RailTitle: View {
    let text: String

    var body: some View {
        Text(text.localizedUI)
            .font(.system(size: 20, weight: .heavy))
            .padding(.horizontal, 32)
            .frame(maxWidth: .infinity, alignment: .leading)
            .accessibilityAddTraits(.isHeader)
    }
}

/// A titled row that scrolls sideways.
struct Rail<Content: View>: View {
    let title: String
    @ViewBuilder let content: Content

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            RailTitle(text: title)
            ScrollView(.horizontal, showsIndicators: false) {
                LazyHStack(alignment: .top, spacing: 16) {
                    content
                }
                .padding(.horizontal, 32)
            }
            .scrollClipDisabled()
        }
    }
}

/// A row of films and series already loaded, like "More like this".
struct TitleRow: View {
    let title: String
    let items: [TMDBItem]

    var body: some View {
        if !items.isEmpty {
            Rail(title: title) {
                ForEach(items, id: \.uid) { item in
                    NavigationLink(value: item) { PosterCard(item: item) }
                        .buttonStyle(.plain)
                        .contextMenu { TitleMenu(item: item) }
                }
            }
        }
    }
}

/// A poster with its title along the bottom.
struct PosterCard: View {
    let item: TMDBItem
    var width: CGFloat = 128

    var body: some View {
        Artwork(url: item.posterURL)
            .overlay(alignment: .bottomLeading) {
                Text(item.displayTitle)
                    .font(.system(size: 13, weight: .bold))
                    .multilineTextAlignment(.leading)
                    .lineLimit(2)
                    .padding(10)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .background(LinearGradient(colors: [.clear, .black.opacity(0.75)], startPoint: .top, endPoint: .bottom))
            }
            .frame(width: width, height: width * 1.5)
            .clipShape(.rect(cornerRadius: 12))
            .overlay(alignment: .topTrailing) { WatchedBadge(item: item) }
            .modifier(HoverLift())
            .accessibilityElement(children: .combine)
    }
}

/// A wide picture with the title and year under it.
struct BackdropCard: View {
    let item: TMDBItem
    var width: CGFloat = 260

    var body: some View {
        VStack(alignment: .leading, spacing: 9) {
            Artwork(url: item.backdropURL ?? item.posterURL, title: item.displayTitle)
                .frame(width: width, height: width * 9 / 16)
                .clipShape(.rect(cornerRadius: 12))
                .overlay(alignment: .topTrailing) { WatchedBadge(item: item) }
                .modifier(HoverLift())
            VStack(alignment: .leading, spacing: 2) {
                Text(item.displayTitle)
                    .font(.system(size: 14, weight: .bold))
                    .lineLimit(1)
                Text([item.kind == .movie ? String(localized: "Film") : String(localized: "Series"), item.year]
                    .compactMap { $0 }.joined(separator: " · "))
                    .font(.system(size: 12))
                    .foregroundStyle(.secondary)
            }
        }
        .frame(width: width, alignment: .leading)
        .accessibilityElement(children: .combine)
    }
}

/// A tick on titles you've watched.
private struct WatchedBadge: View {
    let item: TMDBItem
    @ObservedObject private var history = WatchHistory.shared

    var body: some View {
        if history.isWatched(item) {
            Image(systemName: "checkmark.circle.fill")
                .font(.system(size: 16))
                .symbolRenderingMode(.palette)
                .foregroundStyle(Theme.ink, .white)
                .padding(7)
                .accessibilityLabel("Watched")
        }
    }
}

/// My List and watched, for a title's right-click menu.
struct TitleMenu: View {
    let item: TMDBItem
    @EnvironmentObject private var settings: AppSettings

    var body: some View {
        Button(settings.isInMyList(item) ? "Remove from My List" : "Add to My List",
               systemImage: settings.isInMyList(item) ? "minus.circle" : "plus.circle") {
            settings.toggleMyList(item)
        }
        if item.kind == .movie, let entry = WatchHistory.shared.entry(item: item) {
            Button(entry.watched ? "Mark as unwatched" : "Mark as watched",
                   systemImage: entry.watched ? "eye.slash" : "checkmark.circle") {
                WatchHistory.shared.setWatched(!entry.watched, context: entry.context)
            }
        }
    }
}
