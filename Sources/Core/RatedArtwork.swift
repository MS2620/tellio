import SwiftUI

/// Rated artwork from RPDB (ratingposterdb.com): posters and backdrops with ratings drawn on them.
/// Optional, with the user's own RPDB key (Settings › Connections › TMDB). TMDB still provides
/// search, title details and every image RPDB can't: with no key, a switch turned off, or an
/// RPDB image that fails to load (a title it doesn't have, a wrong key, a plan without backdrops).
enum RatedArtwork {
    struct Config: Equatable {
        var key = ""
        var posters = true
        var backdrops = false
        /// Title pages (and their stream pages) too, not just rows and grids.
        var titlePages = false
    }

    private static let lock = NSLock()
    nonisolated(unsafe) private static var current = Config()
    /// RPDB address → the TMDB image to show instead if it fails.
    nonisolated(unsafe) private static var fallbacks: [URL: URL] = [:]
    /// RPDB addresses that already failed, so they go straight to TMDB next time.
    nonisolated(unsafe) private static var failed: Set<URL> = []

    /// Kept in step with AppSettings (the key and the two switches).
    static var config: Config {
        get { lock.withLock { current } }
        set {
            lock.withLock {
                guard newValue != current else { return }
                current = newValue
                failed = []
            }
        }
    }

    /// The rated poster for a title, or the TMDB one when rated posters are off.
    static func poster(kind: MediaType, id: Int, tmdb: URL?) -> URL? {
        rated(kind: kind, id: id, style: "poster-default", tmdb: tmdb) { $0.posters }
    }

    /// The rated backdrop for a title, or the TMDB one when rated backdrops are off.
    static func backdrop(kind: MediaType, id: Int, tmdb: URL?) -> URL? {
        rated(kind: kind, id: id, style: "backdrop-default", tmdb: tmdb) { $0.backdrops }
    }

    /// Whether title pages use rated artwork or keep TMDB's.
    static var onTitlePages: Bool { config.titlePages }

    /// What to load for `url`: its TMDB fallback if this RPDB image already failed.
    static func resolved(_ url: URL?) -> URL? {
        guard let url else { return nil }
        return lock.withLock { failed.contains(url) ? fallbacks[url] : url }
    }

    /// The TMDB image to try after `url` failed, if `url` was an RPDB one.
    static func fallback(after url: URL?) -> URL? {
        guard let url else { return nil }
        return lock.withLock {
            guard let fallback = fallbacks[url] else { return nil }
            failed.insert(url)
            return fallback
        }
    }

    private static func rated(kind: MediaType, id: Int, style: String, tmdb: URL?,
                              enabled: (Config) -> Bool) -> URL? {
        // Only titles TMDB has art for, so "no image" still means the same thing everywhere.
        guard let tmdb else { return nil }
        let config = self.config
        let key = config.key.trimmingCharacters(in: .whitespacesAndNewlines)
        guard enabled(config), !key.isEmpty,
              let safeKey = key.addingPercentEncoding(withAllowedCharacters: .alphanumerics.union(CharacterSet(charactersIn: "-_.~"))),
              let url = URL(string: "https://api.ratingposterdb.com/\(safeKey)/tmdb/\(style)/\(kind == .movie ? "movie" : "series")-\(id).jpg?fallback=true")
        else { return tmdb }
        lock.withLock { fallbacks[url] = tmdb }
        return url
    }
}

/// AsyncImage that falls back to the TMDB image when a rated (RPDB) one fails to load. Any
/// other image behaves exactly like AsyncImage.
struct FallbackAsyncImage: View {
    private let url: URL?
    private let transaction: Transaction
    private let content: (AsyncImagePhase) -> AnyView

    init<Content: View>(url: URL?, transaction: Transaction = Transaction(),
                        @ViewBuilder content: @escaping (AsyncImagePhase) -> Content) {
        self.url = url
        self.transaction = transaction
        self.content = { AnyView(content($0)) }
    }

    init<Content: View, Placeholder: View>(url: URL?, @ViewBuilder content: @escaping (Image) -> Content,
                                           @ViewBuilder placeholder: @escaping () -> Placeholder) {
        self.url = url
        self.transaction = Transaction()
        self.content = { phase in
            if let image = phase.image { AnyView(content(image)) } else { AnyView(placeholder()) }
        }
    }

    var body: some View {
        Loader(url: RatedArtwork.resolved(url), transaction: transaction, content: content)
            .id(url)
    }

    private struct Loader: View {
        let url: URL?
        let transaction: Transaction
        let content: (AsyncImagePhase) -> AnyView
        @State private var replacement: URL?

        var body: some View {
            let showing = replacement ?? url
            AsyncImage(url: showing, transaction: transaction) { phase in
                if case .failure = phase, replacement == nil, let fallback = RatedArtwork.fallback(after: showing) {
                    content(.empty)
                        .onAppear { replacement = fallback }
                } else {
                    content(phase)
                }
            }
        }
    }
}
