import SwiftUI

/// The streams panel on the right. The search and the rules for picking are the iPhone's, in
/// ios/Sources/App/Title/StreamsView.swift; keep the two in step.

enum StreamQuality: Int, CaseIterable, Hashable {
    case uhd = 2160, fhd = 1080, hd = 720, sd = 480, unknown = 0

    init(_ resolution: Int) {
        switch resolution {
        case 1440...: self = .uhd
        case 1080..<1440: self = .fhd
        case 720..<1080: self = .hd
        case 1..<720: self = .sd
        default: self = .unknown
        }
    }

    var label: String {
        switch self {
        case .uhd: return "4K"
        case .fhd: return "1080p"
        case .hd: return "720p"
        case .sd: return "SD"
        case .unknown: return String(localized: "Other")
        }
    }

    var badge: String {
        switch self {
        case .uhd: return "4K"
        case .fhd: return "FHD"
        case .hd: return "HD"
        case .sd: return "SD"
        case .unknown: return "WEB"
        }
    }
}

struct StreamsPanel: View {
    @EnvironmentObject private var streams: StreamsModel

    var body: some View {
        if let target = streams.target {
            // A new search for each film or episode.
            StreamsList(target: target).id(target.id)
        } else {
            ContentUnavailableView("No streams", systemImage: "play.rectangle.on.rectangle",
                                   description: Text("Press Play on a film or an episode to see its streams."))
        }
    }
}

/// Asks every addon for streams, then lists them best quality first (or in addon order, per
/// Settings), with quality filters. Clicking one plays it, offering to resume a started title.
private struct StreamsList: View {
    let target: StreamTarget
    @EnvironmentObject private var settings: AppSettings
    @Environment(\.openSettings) private var openSettings
    @ObservedObject private var parental = ParentalLock.shared

    @State private var results: [FoundStream] = []
    @State private var loading = true
    /// Addons yet to answer, while the first results are already shown.
    @State private var addonsRemaining = 0
    @State private var notes: [String] = []
    @State private var filter: StreamQuality?
    @State private var lockedAddons = 0
    @State private var askingPIN = false
    @State private var pin = ""
    @State private var wrongPIN = false
    @State private var resumeChoice: FoundStream?

    /// The addons switched on for this kind of title (movies or series).
    private var searchedAddons: [AddonEntry] {
        settings.addons(for: AddonUse(stremioType: target.type))
    }

    private var resumeEntry: WatchEntry? {
        guard let watch = target.watch, let entry = WatchHistory.shared.entry(for: watch), entry.isResumable else {
            return nil
        }
        return entry
    }

    var body: some View {
        let counts = Dictionary(grouping: results) { StreamQuality($0.stream.resolution) }.mapValues(\.count)
        let shown = filter.map { filter in results.filter { StreamQuality($0.stream.resolution) == filter } } ?? results
        ScrollView {
            LazyVStack(alignment: .leading, spacing: 10) {
                header
                if !results.isEmpty { filters(counts) }
                status
                ForEach(shown) { result in
                    Button { choose(result) } label: {
                        StreamCard(result: result, best: result.id == shown.first?.id)
                    }
                    .buttonStyle(.plain)
                }
            }
            .padding(.horizontal, 16)
            .padding(.bottom, 20)
        }
        .task(id: searchedAddons.map(\.id)) { await search() }
        .confirmationDialog(resumeEntry.map { String(localized: "You stopped at \(PlayerLabels.time($0.position))") } ?? "",
                            isPresented: Binding(get: { resumeChoice != nil }, set: { if !$0 { resumeChoice = nil } }),
                            titleVisibility: .visible, presenting: resumeChoice) { result in
            Button("Resume from \(PlayerLabels.time(resumeEntry?.position ?? 0))") { start(result, at: resumeEntry?.position) }
            Button("Start from the beginning") { start(result, at: nil) }
            Button("Cancel", role: .cancel) {}
        }
        .alert("Enter PIN", isPresented: $askingPIN) {
            SecureField("PIN", text: $pin)
            Button("Unlock", action: unlock)
            Button("Cancel", role: .cancel) { pin = "" }
        } message: {
            Text(wrongPIN ? "That PIN isn't right. Try again." : "Some addons are locked by parental controls.")
        }
    }

    private var header: some View {
        VStack(alignment: .leading, spacing: 4) {
            if let kicker = target.kicker {
                Text(kicker)
                    .font(.system(size: 11, weight: .heavy))
                    .tracking(0.8)
                    .foregroundStyle(.secondary)
            }
            Text(target.detail?.nonEmpty ?? target.title)
                .font(.system(size: 19, weight: .heavy))
                .lineLimit(2)
            if let entry = resumeEntry {
                Text("\(entry.timeLeftLabel) · resume offered when you pick a stream")
                    .font(.system(size: 12))
                    .foregroundStyle(.secondary)
            }
        }
        .padding(.bottom, 4)
    }

    private func filters(_ counts: [StreamQuality: Int]) -> some View {
        ScrollView(.horizontal, showsIndicators: false) {
            HStack(spacing: 6) {
                chip(String(localized: "All · \(results.count)"), selected: filter == nil) { filter = nil }
                ForEach(StreamQuality.allCases.filter { (counts[$0] ?? 0) > 0 }, id: \.self) { quality in
                    chip("\(quality.label) · \(counts[quality] ?? 0)", selected: filter == quality) { filter = quality }
                }
            }
        }
        .scrollClipDisabled()
    }

    private func chip(_ title: String, selected: Bool, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Text(title)
                .font(.system(size: 12, weight: .bold))
                .padding(.horizontal, 12)
                .frame(height: 28)
                .foregroundStyle(selected ? Theme.ink : .white)
                .background(.white.opacity(selected ? 1 : 0.12), in: .capsule)
                .contentShape(.capsule)
        }
        .buttonStyle(.plain)
    }

    @ViewBuilder
    private var status: some View {
        if loading && results.isEmpty {
            ProgressView("Searching \(searchedAddons.count) addons…")
                .frame(maxWidth: .infinity)
                .padding(.top, 40)
        } else if results.isEmpty {
            Text(settings.addons.isEmpty
                 ? "No addons yet. Add one in Settings › Connections."
                 : searchedAddons.isEmpty
                    ? "None of your addons are switched on for this. Change that in Settings › Connections."
                    : "No playable streams found.")
                .font(.system(size: 13, weight: .semibold))
                .padding(.top, 12)
            if searchedAddons.isEmpty {
                Button("Open Settings") { openSettings() }.buttonStyle(.glass)
            }
        } else {
            Text(verbatim: String(localized: "\(results.count) streams from \(Set(results.map(\.addonName)).count) addons")
                 + (settings.prefs.streamSort == .quality ? " · " + String(localized: "Best first") : ""))
                .font(.system(size: 12))
                .foregroundStyle(.secondary)
            if loading && addonsRemaining > 0 {
                Text("Still searching \(addonsRemaining) addons…").font(.system(size: 12)).foregroundStyle(.secondary)
            }
        }
        ForEach(notes, id: \.self) { note in
            Text(note).font(.system(size: 12)).foregroundStyle(.secondary)
        }
        if lockedAddons > 0 && !loading {
            Button("\(lockedAddons) locked addons · Enter PIN", systemImage: "lock.fill") { askingPIN = true }
                .buttonStyle(.glass)
        }
    }

    // MARK: - Actions

    private func choose(_ result: FoundStream) {
        if resumeEntry != nil {
            resumeChoice = result
        } else {
            start(result, at: nil)
        }
    }

    private func start(_ result: FoundStream, at position: Double?) {
        guard let url = result.stream.playableURL else { return }
        SystemPlayer.present(PlaybackRequest(url: url, title: target.title, subtitle: target.subtitle,
                                             watch: target.watch, startPosition: position))
    }

    private func unlock() {
        if parental.matches(pin) {
            parental.unlock(minutes: settings.prefs.unlockMinutes)
            wrongPIN = false
            Task { await search() }
        } else {
            wrongPIN = true
            // Ask again.
            DispatchQueue.main.async { askingPIN = true }
        }
        pin = ""
    }

    private func search() async {
        loading = true
        notes = []
        let prefs = settings.prefs
        let addons = searchedAddons
        lockedAddons = addons.filter { parental.isLocked(addon: $0, prefs: prefs) }.count
        let asked = addons.filter { URL(string: $0.manifestURL) != nil && !parental.isLocked(addon: $0, prefs: prefs) }
        addonsRemaining = asked.count
        var found: [FoundStream] = []
        var failures: [String] = []
        let type = target.type
        let id = target.id

        await withTaskGroup(of: (String, [StremioStream]?).self) { group in
            for addon in asked {
                guard let url = URL(string: addon.manifestURL) else { continue }
                let name = addon.name
                group.addTask { (name, try? await StremioAddonClient(manifestURL: url).streams(type: type, id: id)) }
            }
            for await (name, streams) in group {
                // Another episode was picked, or the panel was closed.
                guard !Task.isCancelled else { return }
                if let streams {
                    found += streams.map { FoundStream(addonName: name, stream: $0) }
                } else {
                    failures.append(name)
                }
                addonsRemaining -= 1
                // Shown as each addon answers, so a slow one doesn't hold up the rest.
                results = arrange(found.filter { $0.stream.playableURL != nil })
            }
        }
        guard !Task.isCancelled else { return }
        loading = false
        // Only direct links can be played; torrent-only results are left out.
        let skipped = found.filter { $0.stream.playableURL == nil }.count
        if !failures.isEmpty { notes.append(String(localized: "Couldn't reach: \(failures.sorted().joined(separator: ", "))")) }
        if skipped > 0 { notes.append(String(localized: "\(skipped) torrent-only results hidden.")) }
        if prefs.autoPlayFirstStream, let first = results.first { choose(first) }
    }

    /// Applies the resolution limit and sort order from Settings.
    private func arrange(_ streams: [FoundStream]) -> [FoundStream] {
        let prefs = settings.prefs
        var list = streams
        if prefs.maxResolution != .any {
            // Unknown resolution (0) is kept rather than hidden.
            list = list.filter { $0.stream.resolution <= prefs.maxResolution.maxLines }
        }
        guard prefs.streamSort == .quality else { return list }
        // Keeps addon order within the same resolution.
        return list.enumerated().sorted { a, b in
            a.element.stream.resolution != b.element.stream.resolution
                ? a.element.stream.resolution > b.element.stream.resolution
                : a.offset < b.offset
        }.map(\.element)
    }
}

/// One stream: quality badge, source line, the addon's details as tags, and the addon's name.
private struct StreamCard: View {
    let result: FoundStream
    let best: Bool
    @State private var hovering = false

    private var text: String { [result.stream.title, result.stream.description].compactMap { $0 }.first ?? "" }

    /// The addon's text, one entry per line, without decorative emoji.
    private var lines: [String] {
        text.split(whereSeparator: \.isNewline)
            .map { line in
                String(String.UnicodeScalarView(line.unicodeScalars.filter { scalar in
                    !(scalar.properties.isEmojiPresentation || (scalar.properties.isEmoji && scalar.value > 0x2000))
                        && scalar.value != 0xFE0F
                }))
                .trimmingCharacters(in: .whitespaces)
            }
            .filter { !$0.isEmpty }
    }

    private func tags(_ lines: [String]) -> String {
        guard let first = lines.first else { return "" }
        return first.components(separatedBy: CharacterSet(charactersIn: "·|•"))
            .map { $0.trimmingCharacters(in: .whitespaces) }
            .filter { !$0.isEmpty }
            .prefix(3)
            .map { String($0.prefix(24)) }
            .joined(separator: " · ")
    }

    var body: some View {
        let lines = lines
        let tags = tags(lines)
        HStack(spacing: 12) {
            Text(StreamQuality(result.stream.resolution).badge)
                .font(.system(size: 12, weight: .heavy))
                .frame(width: 46, height: 34)
                .background(best ? Theme.ink.opacity(0.1) : .white.opacity(0.14), in: .rect(cornerRadius: 9))
            VStack(alignment: .leading, spacing: 3) {
                Text(lines.count > 1 ? lines[1] : result.stream.headline)
                    .font(.system(size: 13, weight: .bold))
                    .lineLimit(2)
                if !tags.isEmpty { Text(tags).font(.system(size: 12, weight: .semibold)).lineLimit(1).opacity(0.7) }
                Text(result.addonName).font(.system(size: 12)).lineLimit(1).opacity(0.7)
            }
            Spacer(minLength: 4)
            if best { Image(systemName: "play.fill").font(.system(size: 14, weight: .bold)) }
        }
        .multilineTextAlignment(.leading)
        .foregroundStyle(best ? Theme.ink : .white)
        .padding(12)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(.white.opacity(best ? 1 : hovering ? 0.18 : 0.1), in: .rect(cornerRadius: 14))
        .contentShape(.rect(cornerRadius: 14))
        .onHover { hovering = $0 }
        .help(text)
        .accessibilityElement(children: .combine)
    }
}

