import SwiftUI

/// A film or episode to find streams for. A copy of the iPhone's, in
/// ios/Sources/App/Title/StreamsView.swift; keep the two in step.
struct StreamTarget: Identifiable, Hashable {
    let type: String   // "movie" or "series"
    let id: String     // addon id, e.g. "tt0903747:1:1"
    let title: String
    /// Episode line for the player, e.g. "S1E2 · Pilot".
    var subtitle: String? = nil
    /// "FILM · 2026" or "SEASON 1 · EPISODE 2".
    var kicker: String? = nil
    /// The episode's name.
    var detail: String? = nil
    var posterURL: URL? = nil
    var backdropURL: URL? = nil
    /// Saves progress and offers to resume.
    var watch: WatchContext? = nil

    static func episode(item: TMDBItem, imdbID: String, season: Int, episode: Int, name: String?) -> StreamTarget {
        StreamTarget(type: "series", id: "\(imdbID):\(season):\(episode)", title: item.displayTitle,
                     subtitle: "S\(season)E\(episode) · \(name ?? String(localized: "Episode \(episode)"))",
                     kicker: String(localized: "SEASON \(season) · EPISODE \(episode)"), detail: name,
                     posterURL: item.posterURL, backdropURL: item.backdropURL,
                     watch: WatchContext(item: item, imdbID: imdbID, season: season, episode: episode,
                                         episodeName: name))
    }

    static func movie(item: TMDBItem, imdbID: String) -> StreamTarget {
        StreamTarget(type: "movie", id: imdbID, title: item.displayTitle, subtitle: item.year,
                     kicker: ["FILM", item.year].compactMap { $0 }.joined(separator: " · "), detail: nil,
                     posterURL: item.posterURL, backdropURL: item.backdropURL,
                     watch: WatchContext(item: item, imdbID: imdbID))
    }
}

/// What the streams panel is about, and whether it's open. ContentView keeps one for the window.
final class StreamsModel: ObservableObject {
    @Published var target: StreamTarget?
    @Published var isOpen = false

    func show(_ target: StreamTarget) {
        self.target = target
        isOpen = true
    }

    /// Closes the panel when its film or series is left.
    func close(_ item: TMDBItem) {
        guard target?.watch?.item.uid == item.uid else { return }
        target = nil
        isOpen = false
    }
}
