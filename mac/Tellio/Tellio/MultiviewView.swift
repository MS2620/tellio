import AetherEngine
import SwiftUI

/// The channels in Multiview, four at most. Adding one opens its window; closing it stops every
/// stream. It has the iPhone's name, for the screens both apps share.
@MainActor
final class MultiviewStore: NSObject, ObservableObject, NSWindowDelegate {
    static let shared = MultiviewStore()
    static let maxChannels = 4

    @Published private(set) var channels: [XtreamChannel] = []
    /// Opens the channel picker as soon as Multiview appears (started from the player).
    @Published var pickOnOpen = false
    private var window: PlayerWindow?

    var isShowing: Bool { window != nil }
    var isFull: Bool { channels.count >= Self.maxChannels }

    /// Adds a channel and shows Multiview. `after` waits for the player to finish closing.
    func add(_ channel: XtreamChannel, after delay: Duration = .zero, pickNext: Bool = false) {
        if !channels.contains(where: { $0.id == channel.id }), !isFull { channels.append(channel) }
        pickOnOpen = pickNext && !isFull
        guard window == nil else {
            window?.makeKeyAndOrderFront(nil)
            return
        }
        let player = PlayerSession.shared.request != nil
        if player { PlayerSession.shared.close() }
        let preview = ChannelPreview.shared.stop()
        Task {
            try? await Task.sleep(for: max(delay, player || preview ? .milliseconds(600) : .zero))
            present()
        }
    }

    func remove(_ id: Int) {
        channels.removeAll { $0.id == id }
        if channels.isEmpty { close() }
    }

    func close() {
        channels = []
        pickOnOpen = false
        guard let closing = window else { return }
        window = nil
        closing.delegate = nil
        closing.contentView = nil
        closing.close()
        MainWindow.show()
    }

    private func present() {
        guard window == nil, !channels.isEmpty, let settings = PlayerSession.shared.settings else { return }
        let window = PlayerWindow(MultiviewView(store: self).environmentObject(settings))
        window.title = String(localized: "Multiview")
        window.delegate = self
        window.keys = { [weak self] event in
            guard event.keyCode == 53 else { return false }
            // Esc leaves full screen, then Multiview.
            if self?.window?.styleMask.contains(.fullScreen) == true {
                self?.window?.toggleFullScreen(nil)
            } else {
                self?.close()
            }
            return true
        }
        self.window = window
        let full = window.placeOverMain()
        window.makeKeyAndOrderFront(nil)
        if full { window.toggleFullScreen(nil) }
    }

    func windowShouldClose(_ sender: NSWindow) -> Bool {
        close()
        return false
    }
}

/// Up to four live channels at once, each on its own engine. One is heard at a time: click a
/// picture to hear it, double-click to make it fill the window (and again to go back).
struct MultiviewView: View {
    @ObservedObject var store: MultiviewStore
    @EnvironmentObject private var settings: AppSettings

    @State private var engines: [Int: AetherEngine] = [:]
    @State private var audibleID: Int?
    @State private var expandedID: Int?
    @State private var picking = false
    @State private var muted = false
    @State private var volume = 1.0
    @State private var awake: NSObjectProtocol?

    var body: some View {
        VStack(spacing: 0) {
            header
            GeometryReader { proxy in
                if let expandedID, let channel = store.channels.first(where: { $0.id == expandedID }) {
                    tile(channel)
                } else {
                    grid(in: proxy.size)
                }
            }
            .padding(8)
        }
        .background(.black)
        .foregroundStyle(.white)
        .task(id: store.channels.map(\.id)) { await syncEngines() }
        .onChange(of: audibleID) { applyVolume() }
        .onChange(of: muted) { applyVolume() }
        .onChange(of: volume) { applyVolume() }
        .onAppear {
            awake = ProcessInfo.processInfo.beginActivity(options: [.userInitiated, .idleDisplaySleepDisabled],
                                                          reason: "Playing video")
            if store.pickOnOpen {
                store.pickOnOpen = false
                picking = true
            }
        }
        .onDisappear {
            for engine in engines.values { engine.stop() }
            engines = [:]
            if let awake { ProcessInfo.processInfo.endActivity(awake) }
        }
        .sheet(isPresented: $picking) {
            MultiviewChannelPicker(exclude: Set(store.channels.map(\.id))) { channel in
                picking = false
                store.add(channel)
                audibleID = channel.id
            }
            .environmentObject(settings)
        }
    }

    private var header: some View {
        HStack(spacing: 14) {
            Button(expandedID == nil ? "Leave multiview" : "Back to all channels",
                   systemImage: expandedID == nil ? "chevron.left" : "rectangle.grid.2x2") {
                if expandedID == nil { store.close() } else { expandedID = nil }
            }
            .buttonStyle(PlayerButtonStyle(size: 36, glass: true))
            VStack(alignment: .leading, spacing: 2) {
                Text("Multiview").font(.system(size: 15, weight: .bold))
                Text(expandedID == nil ? "Click to hear · Double-click for full screen" : "Double-click to go back")
                    .font(.system(size: 12, weight: .medium))
                    .foregroundStyle(.white.opacity(0.75))
            }
            Spacer()
            Button(muted ? "Unmute" : "Mute", systemImage: muted ? "speaker.slash.fill" : "speaker.wave.2.fill") {
                muted.toggle()
            }
            .buttonStyle(PlayerButtonStyle())
            Slider(value: $volume) { Text("Volume") }
                .labelsHidden()
                .controlSize(.small)
                .tint(.white)
                .frame(width: 104)
        }
        .padding(.leading, 99)
        .padding(.trailing, 20)
        .frame(height: 52)
        .background { Color.clear.contentShape(.rect).gesture(WindowDragGesture()) }
    }

    /// One alone, two side by side, three or four as a 2×2 grid, each 16:9 and as large as fits.
    private func grid(in size: CGSize) -> some View {
        // The spare place offers another channel.
        let count = min(store.channels.count + 1, MultiviewStore.maxChannels)
        let rows = count > 2 ? 2 : 1
        let gap: CGFloat = 8
        let width = max(0, min((size.width - gap) / 2, (size.height - gap * CGFloat(rows - 1)) / CGFloat(rows) * 16 / 9))
        return VStack(spacing: gap) {
            ForEach(0..<rows, id: \.self) { row in
                HStack(spacing: gap) {
                    ForEach(store.channels.dropFirst(row * 2).prefix(2)) { channel in
                        tile(channel).frame(width: width, height: width * 9 / 16)
                    }
                    if !store.isFull, store.channels.count / 2 == row {
                        addTile.frame(width: width, height: width * 9 / 16)
                    }
                }
            }
        }
        .frame(width: size.width, height: size.height)
    }

    private var addTile: some View {
        Button { picking = true } label: {
            Label("Add channel", systemImage: "plus")
                .font(.system(size: 14, weight: .bold))
                .frame(maxWidth: .infinity, maxHeight: .infinity)
                .background(.white.opacity(0.08), in: .rect(cornerRadius: 12))
                .contentShape(.rect)
        }
        .buttonStyle(.plain)
    }

    private func tile(_ channel: XtreamChannel) -> some View {
        MultiviewTile(engine: engines[channel.id], channel: channel, audible: audibleID == channel.id,
                      expanded: expandedID == channel.id,
                      expand: { expand(channel.id) }, remove: { remove(channel.id) })
            .onTapGesture(count: 2) { expand(channel.id) }
            .simultaneousGesture(TapGesture().onEnded { audibleID = channel.id })
    }

    private func expand(_ id: Int) {
        withAnimation(.easeInOut(duration: 0.2)) { expandedID = expandedID == id ? nil : id }
        audibleID = id
    }

    private func remove(_ id: Int) {
        engines[id]?.stop()
        engines[id] = nil
        if expandedID == id { expandedID = nil }
        if audibleID == id { audibleID = store.channels.first { $0.id != id }?.id }
        store.remove(id)
    }

    /// One engine per channel: new channels get one, removed channels lose theirs.
    private func syncEngines() async {
        let wanted = store.channels
        for (id, engine) in engines where !wanted.contains(where: { $0.id == id }) {
            engine.stop()
            engines[id] = nil
        }
        if audibleID == nil || !wanted.contains(where: { $0.id == audibleID }) { audibleID = wanted.first?.id }
        let client = settings.xtreamClient
        for (index, channel) in wanted.enumerated() where engines[channel.id] == nil {
            guard let engine = try? AetherEngine(),
                  let url = client.liveURL(for: channel, format: settings.prefs.liveFormat) else { continue }
            engine.logTag = "multiview-\(index + 1)"
            engine.volume = 0
            engines[channel.id] = engine
            let options = LoadOptions(
                suppressDisplayCriteria: true,
                httpHeaders: client.requestHeaders,
                isLive: true,
                nativeRemoteHLS: false,
                preferredAudioLanguages: [settings.prefs.audioLanguage],
                // Only the first may publish Now Playing.
                sharedOutputRole: engines.count == 1 ? .primary : .secondary
            )
            // On its own, so adding another channel doesn't cut this one short.
            Task {
                _ = try? await engine.load(url: url, options: options)
                applyVolume()
            }
        }
    }

    private func applyVolume() {
        for (id, engine) in engines { engine.volume = id == audibleID && !muted ? Float(volume) : 0 }
    }
}

/// One picture, with the channel's name, and Full screen and Remove under the pointer.
private struct MultiviewTile: View {
    let engine: AetherEngine?
    let channel: XtreamChannel
    let audible: Bool
    let expanded: Bool
    let expand: () -> Void
    let remove: () -> Void
    @State private var hovering = false

    var body: some View {
        ZStack {
            Color.white.opacity(0.06)
            if let engine { TileVideo(engine: engine) } else { ProgressView() }
        }
        .overlay(alignment: .bottomLeading) {
            Label(channel.name, systemImage: audible ? "speaker.wave.2.fill" : "speaker.slash.fill")
                .font(.system(size: 12, weight: .bold))
                .lineLimit(1)
                .padding(.horizontal, 10)
                .frame(height: 26)
                .background(.black.opacity(0.6), in: .capsule)
                .padding(10)
        }
        .overlay(alignment: .topTrailing) {
            HStack(spacing: 6) {
                Button(expanded ? "Back to all channels" : "Full screen",
                       systemImage: expanded ? "arrow.down.right.and.arrow.up.left" : "arrow.up.left.and.arrow.down.right",
                       action: expand)
                Button("Remove", systemImage: "xmark", action: remove)
            }
            .buttonStyle(PlayerButtonStyle(size: 30, icon: 12, glass: true))
            .padding(10)
            .opacity(hovering ? 1 : 0)
        }
        .clipShape(.rect(cornerRadius: 12))
        .overlay {
            RoundedRectangle(cornerRadius: 12).strokeBorder(.white, lineWidth: audible && !expanded ? 3 : 0)
                .allowsHitTesting(false)
        }
        .contentShape(.rect)
        .onHover { hovering = $0 }
        .accessibilityElement(children: .contain)
        .accessibilityLabel(audible ? String(localized: "\(channel.name), playing sound") : channel.name)
    }
}

private struct TileVideo: View {
    @ObservedObject var engine: AetherEngine

    private var error: String? {
        if case .error(let message) = engine.state { return message }
        return nil
    }

    var body: some View {
        ZStack {
            AetherPlayerSurface(engine: engine)
            if let error {
                VStack(spacing: 6) {
                    Image(systemName: "exclamationmark.triangle.fill").font(.system(size: 18))
                    Text("Couldn't play this channel").font(.system(size: 13, weight: .bold))
                    Text(error).lineLimit(2)
                    Text("Your provider may only allow one stream at a time.")
                }
                .font(.system(size: 12))
                .foregroundStyle(.white.opacity(0.85))
                .multilineTextAlignment(.center)
                .padding(12)
            } else if !engine.hasFirstFrameReadyForDisplay || engine.isBuffering {
                ProgressView()
            }
        }
    }
}

/// Pick a channel to add: your favourites and recent channels, or search every group.
private struct MultiviewChannelPicker: View {
    let exclude: Set<Int>
    let pick: (XtreamChannel) -> Void
    @EnvironmentObject private var settings: AppSettings
    @Environment(\.dismiss) private var dismiss
    @State private var text = ""
    @State private var all: [XtreamChannel] = []
    @State private var results: [XtreamChannel] = []
    @State private var loading = true

    private var available: [XtreamChannel] {
        let prefs = settings.prefs
        return all.filter { channel in
            !exclude.contains(channel.id) && settings.isVisible(channel)
                && !ParentalLock.shared.isLocked(categoryID: channel.categoryID ?? "", prefs: prefs)
        }
    }

    var body: some View {
        let available = available
        let favourites = available.filter { settings.prefs.favouriteChannelIDs.contains($0.id) }
        let byID = Dictionary(available.map { ($0.id, $0) }, uniquingKeysWith: { first, _ in first })
        let recent = settings.prefs.recentChannelIDs.compactMap { byID[$0] }
        VStack(spacing: 0) {
            HStack {
                Text("Add channel").font(.system(size: 15, weight: .heavy))
                Spacer()
                Button("Cancel") { dismiss() }.keyboardShortcut(.cancelAction)
            }
            .padding([.horizontal, .top], 16)
            TextField("Search channels", text: $text)
                .textFieldStyle(.roundedBorder)
                .controlSize(.large)
                .padding(16)
            List {
                if loading {
                    ProgressView().frame(maxWidth: .infinity)
                } else if !text.isEmpty {
                    if results.isEmpty { Text("No channels match “\(text)”.").foregroundStyle(.secondary) }
                    rows(results)
                } else {
                    if !favourites.isEmpty { Section("Favourites") { rows(favourites) } }
                    if !recent.isEmpty { Section("Recently watched") { rows(recent) } }
                    if favourites.isEmpty && recent.isEmpty {
                        Text("Search for a channel to add.").foregroundStyle(.secondary)
                    }
                }
            }
        }
        .frame(width: 460, height: 520)
        .task {
            all = (try? await XtreamCache.shared.liveStreams(settings.xtreamClient)) ?? []
            loading = false
        }
        .task(id: text) {
            guard !text.isEmpty else { results = []; return }
            try? await Task.sleep(for: .milliseconds(250))
            guard !Task.isCancelled else { return }
            let found = await ChannelPlayback.search(text, settings: settings, parental: .shared)
            results = found.filter { !exclude.contains($0.id) }
        }
    }

    private func rows(_ channels: [XtreamChannel]) -> some View {
        ForEach(channels) { channel in
            Button { pick(channel) } label: {
                HStack(spacing: 12) {
                    ChannelLogo(channel: channel, width: 48, height: 28)
                    Text(channel.name).lineLimit(1)
                    Spacer()
                    Image(systemName: "plus.circle").foregroundStyle(.secondary)
                }
                .contentShape(.rect)
            }
            .buttonStyle(.plain)
        }
    }
}

