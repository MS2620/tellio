import AetherEngine
import Combine
import MediaPlayer
import SwiftUI

/// What to play. The same as the iPhone's, in ios/Sources/App/Player/SystemPlayer.swift.
struct PlaybackRequest: Identifiable {
    /// A new id reloads the stream (Try again keeps the rest).
    var id = UUID()
    var url: URL
    var title: String?
    var subtitle: String? = nil
    var isLive = false
    var httpHeaders: [String: String] = [:]
    /// For live TV: the channel list it was opened from, for the next and previous channel.
    var live: LiveContext? = nil
    /// A film or episode: progress is saved (Continue Watching) and Trakt told what's playing.
    var watch: WatchContext? = nil
    /// Where to start, in seconds, when resuming.
    var startPosition: Double? = nil
}

struct LiveContext {
    var channels: [XtreamChannel]
    var index: Int
    var channel: XtreamChannel { channels[index] }
}

/// Opens the player. It has the iPhone's name, for the screens both apps share.
@MainActor
enum SystemPlayer {
    static func present(_ request: PlaybackRequest) {
        // Many providers allow one stream, so let go of Multiview's and the preview's first.
        let multiview = MultiviewStore.shared.isShowing
        if multiview { MultiviewStore.shared.close() }
        let preview = ChannelPreview.shared.stop()
        guard multiview || preview else {
            PlayerSession.shared.open(request)
            return
        }
        Task {
            try? await Task.sleep(for: .milliseconds(600))
            PlayerSession.shared.open(request)
        }
    }
}

/// The one AetherEngine for the app's lifetime, what it's playing, and the player's window.
/// The controls, the keys and the menu bar all go through this.
@MainActor
final class PlayerSession: NSObject, ObservableObject {
    static let shared = PlayerSession()

    let engine: AetherEngine?
    let initError: String?
    weak var settings: AppSettings?

    @Published private(set) var request: PlaybackRequest?
    @Published private(set) var loadError: String?
    /// The channel's next few programmes.
    @Published private(set) var epg: [XtreamEPGEntry] = []
    /// Subtitles your addons have for this film or episode.
    @Published private(set) var addonSubtitles: [AddonSubtitle] = []
    @Published private(set) var addonSubtitleID: String?

    @Published private(set) var controlsVisible = true
    @Published var showsChannels = false
    @Published var showsStats = false
    @Published private(set) var fillScreen = false
    @Published private(set) var speed: Float = 1
    @Published private(set) var isMuted = false
    @Published private(set) var volume: Double
    @Published private(set) var isMini = false
    @Published private(set) var isFullScreen = false
    /// The player's window has the keyboard, so the menus can use its plain keys.
    @Published private(set) var isKey = false
    @Published private(set) var toast: String?
    /// Dragging the slider keeps the controls up.
    var isScrubbing = false

    private var window: PlayerWindow?
    private var frameBeforeMini: NSRect?
    private var shrinkAfterFullScreen = false
    private var previousIndex: Int?
    private var lastRetune: Date?
    private var lastState: PlaybackState = .idle
    private var awake: NSObjectProtocol?
    private var subscriptions: Set<AnyCancellable> = []
    private var loadTask: Task<Void, Never>?
    private var progressTask: Task<Void, Never>?
    private var guideTask: Task<Void, Never>?
    private var hideTask: Task<Void, Never>?
    private var toastTask: Task<Void, Never>?

    var isLive: Bool { request?.isLive ?? false }
    var channel: XtreamChannel? { request?.live?.channel }
    private var prefs: Preferences { settings?.prefs ?? Preferences() }

    var nowProgramme: XtreamEPGEntry? { NowNext.current(epg, at: Date()) }

    private override init() {
        volume = UserDefaults.standard.object(forKey: "player.volume") as? Double ?? 1
        do {
            let engine = try AetherEngine()
            // Control Centre and the media keys: title, play/pause and skip.
            engine.ownsVideoNowPlayingSession = true
            engine.ownsVideoNowPlayingCommands = true
            engine.ownsSoftwareNowPlaying = true
            engine.ownsAudioNowPlaying = true
            self.engine = engine
            initError = nil
        } catch {
            engine = nil
            initError = error.localizedDescription
        }
        super.init()
        guard let engine else { return }
        engine.$state.receive(on: DispatchQueue.main)
            .sink { [weak self] state in self?.stateChanged(state) }
            .store(in: &subscriptions)
        engine.liveSourceReset.receive(on: DispatchQueue.main)
            .sink { [weak self] _ in self?.retune() }
            .store(in: &subscriptions)
    }

    // MARK: - Opening and closing

    /// Opens the window, or swaps the stream in place if it's already open.
    func open(_ new: PlaybackRequest) {
        guard engine != nil else {
            let alert = NSAlert()
            alert.messageText = String(localized: "This stream couldn't be played")
            alert.informativeText = initError ?? ""
            alert.runModal()
            return
        }
        leaveCurrent()
        previousIndex = nil
        request = new
        showWindow()
        start()
    }

    /// Saves progress, tells Trakt, stops the stream (freeing the provider's connection) and closes.
    func close() {
        leaveCurrent()
        for task in [loadTask, progressTask, guideTask, hideTask, toastTask] { task?.cancel() }
        engine?.stop()
        request = nil
        toast = nil
        keepAwake(false)
        isMini = false
        showsChannels = false
        showsStats = false
        if let closing = window {
            window = nil
            closing.delegate = nil
            closing.close()
        }
        isKey = false
        isFullScreen = false
        MainWindow.show()
    }

    /// The film or episode about to be closed or replaced.
    private func leaveCurrent() {
        guard request != nil else { return }
        saveProgress()
        scrobble("stop")
    }

    private func start() {
        guard let request, let engine else { return }
        loadError = nil
        speed = 1
        addonSubtitles = []
        addonSubtitleID = nil
        searchedAddonsFor = nil
        showControls()

        loadTask?.cancel()
        loadTask = Task { await load(request, engine) }

        progressTask?.cancel()
        progressTask = Task { [weak self] in
            while !Task.isCancelled {
                try? await Task.sleep(for: .seconds(15))
                guard !Task.isCancelled else { return }
                self?.saveProgress()
            }
        }

        guideTask?.cancel()
        epg = []
        guideTask = Task { [weak self] in await self?.followGuide() }
    }

    private func load(_ request: PlaybackRequest, _ engine: AetherEngine) async {
        let subtitleLanguages = prefs.autoSubtitles ? [prefs.subtitleLanguage] : []
        let options: LoadOptions
        if request.isLive {
            options = LoadOptions(
                httpHeaders: request.httpHeaders,
                isLive: true,
                dvrWindowSeconds: prefs.timeshiftMinutes > 0 ? Double(prefs.timeshiftMinutes * 60) : nil,
                liveJoinProfile: prefs.channelSwitching == .fast ? .fastZap : .standard,
                // The engine reads HLS itself: Apple's HLS player can play the sound but no
                // picture on some channels (HEVC or interlaced broadcasts).
                nativeRemoteHLS: false,
                preferredAudioLanguages: [prefs.audioLanguage],
                preferredSubtitleLanguages: subtitleLanguages,
                audioShaping: shaping
            )
        } else {
            options = LoadOptions(
                httpHeaders: request.httpHeaders,
                preferredAudioLanguages: [prefs.audioLanguage],
                preferredSubtitleLanguages: subtitleLanguages,
                audioShaping: shaping
            )
        }

        var info: [String: Any] = [
            MPMediaItemPropertyTitle: request.title ?? "Tellio",
            MPNowPlayingInfoPropertyMediaType: NSNumber(value: MPNowPlayingInfoMediaType.video.rawValue),
            MPNowPlayingInfoPropertyIsLiveStream: NSNumber(value: request.isLive),
        ]
        if let line = request.subtitle, !line.isEmpty { info[MPMediaItemPropertyArtist] = line }
        engine.setNowPlayingInfo(info)

        applyVolume()
        do {
            _ = try await engine.load(url: request.url, startPosition: request.startPosition, options: options)
            engine.videoGravity = fillScreen ? .resizeAspectFill : .resizeAspect
            applyVolume()
        } catch is CancellationError {
            // Another channel, or closing the player, replaced this one.
        } catch {
            if self.request?.id == request.id { loadError = error.localizedDescription }
        }
    }

    // MARK: - Playing

    private func stateChanged(_ state: PlaybackState) {
        let old = lastState
        lastState = state
        guard request != nil else { return }
        keepAwake(state == .playing)
        switch state {
        case .playing:
            if old != .playing && old != .seeking { scrobble("start") }
            scheduleHide()
        case .paused:
            scrobble("pause")
            saveProgress()
            showControls()
        case .ended:
            if let watch = request?.watch { WatchHistory.shared.setWatched(true, context: watch) }
            close()
        default:
            break
        }
    }

    func togglePause() {
        engine?.togglePlayPause()
        showControls()
    }

    func restart() {
        guard let engine else { return }
        Task { await engine.seek(to: 0) }
    }

    func skipBack() { skip(-Double(prefs.seekBackSeconds)) }
    func skipForward() { skip(Double(prefs.seekForwardSeconds)) }

    private func skip(_ seconds: Double) {
        guard let engine else { return }
        guard engine.canSeek else {
            showToast(isLive ? String(localized: "Turn on timeshift in Settings → Live TV to rewind")
                      : String(localized: "This stream can't seek"))
            return
        }
        var target = max(0, engine.clock.currentTime + seconds)
        if !isLive { target = min(target, max(engine.duration - 1, 0)) }
        Task { await engine.seek(to: target) }
        showToast(seconds < 0 ? "−\(Int(-seconds)) s" : "+\(Int(seconds)) s")
        showControls()
    }

    func seek(to seconds: Double) async {
        await engine?.seek(to: seconds)
    }

    func setSpeed(_ new: Float) {
        speed = new
        engine?.setRate(new)
    }

    func toggleFill() {
        fillScreen.toggle()
        engine?.videoGravity = fillScreen ? .resizeAspectFill : .resizeAspect
        showToast(fillScreen ? String(localized: "Fill screen") : String(localized: "Fit to screen"))
    }

    /// Try again and Reload channel. A film carries on from where it was.
    func reload() {
        guard var copy = request, let engine else { return }
        copy.id = UUID()
        if !copy.isLive, engine.duration > 0, engine.clock.currentTime > 0 { copy.startPosition = engine.clock.currentTime }
        request = copy
        start()
    }

    /// The engine asks for a fresh load when a live stream can't be revived on its own.
    private func retune() {
        guard isLive else { return }
        if let lastRetune, Date().timeIntervalSince(lastRetune) < 10 { return }
        lastRetune = Date()
        reload()
    }

    // MARK: - Sound

    func setVolume(_ new: Double) {
        volume = min(max(new, 0), 1)
        isMuted = false
        UserDefaults.standard.set(volume, forKey: "player.volume")
        applyVolume()
    }

    func toggleMute() {
        isMuted.toggle()
        applyVolume()
        showControls()
    }

    private func applyVolume() { engine?.volume = isMuted ? 0 : Float(volume) }

    private var shaping: AudioShaping {
        var shaping = AudioShaping()
        if prefs.dialogueBoost { shaping.dialogueGainDB = 6 }
        if prefs.nightMode { shaping.compressor = .night }
        return shaping
    }

    func toggleDialogueBoost() {
        settings?.prefs.dialogueBoost.toggle()
        engine?.setAudioShaping(shaping)
    }

    func toggleNightMode() {
        settings?.prefs.nightMode.toggle()
        engine?.setAudioShaping(shaping)
    }

    // MARK: - Channels

    func zap(by step: Int) {
        guard let live = request?.live, live.channels.count > 1 else { return }
        zap(to: (live.index + step + live.channels.count) % live.channels.count)
    }

    func zap(to index: Int) {
        guard let settings, let live = request?.live, live.channels.indices.contains(index), index != live.index else { return }
        let channel = live.channels[index]
        guard let url = settings.xtreamClient.liveURL(for: channel, format: settings.prefs.liveFormat) else { return }
        previousIndex = live.index
        // Newest first, 20 at most, for Live TV › Recent.
        var recent = settings.prefs.recentChannelIDs.filter { $0 != channel.id }
        recent.insert(channel.id, at: 0)
        settings.prefs.recentChannelIDs = Array(recent.prefix(20))
        request = PlaybackRequest(url: url, title: channel.name, isLive: true, httpHeaders: request?.httpHeaders ?? [:],
                                  live: LiveContext(channels: live.channels, index: index))
        start()
    }

    /// Back to the channel before this one, and again to return.
    func lastChannel() {
        if let previousIndex { zap(to: previousIndex) }
    }

    func jumpToLive() {
        guard let engine else { return }
        Task { await engine.seekToLiveEdge() }
    }

    func toggleFavourite() {
        guard let settings, let channel else { return }
        if settings.prefs.favouriteChannelIDs.remove(channel.id) != nil {
            showToast(String(localized: "Removed from Favourites"))
        } else {
            settings.prefs.favouriteChannelIDs.insert(channel.id)
            showToast(String(localized: "Added to Favourites"))
        }
        objectWillChange.send()
    }

    func openMultiview() {
        guard let channel else { return }
        close()
        MultiviewStore.shared.add(channel, after: .milliseconds(600), pickNext: true)
    }

    private func followGuide() async {
        guard let channel, let settings, settings.prefs.showEPG else { return }
        while !Task.isCancelled {
            if let entries = try? await settings.xtreamClient.shortEPG(streamID: channel.id, limit: 4), !Task.isCancelled {
                epg = entries
            }
            try? await Task.sleep(for: .seconds(60))
        }
    }

    // MARK: - Subtitles

    private var searchedAddonsFor: UUID?

    /// Asks your addons for subtitles, the first time the pointer reaches the captions button.
    func findAddonSubtitles() {
        guard let request, let settings, let watch = request.watch, searchedAddonsFor != request.id,
              !settings.enabledAddons.isEmpty else { return }
        searchedAddonsFor = request.id
        let addons = settings.enabledAddons
        let language = prefs.subtitleLanguage
        Task {
            let found = await StremioAddonClient.subtitles(from: addons, type: watch.stremioType, id: watch.stremioID,
                                                           preferredLanguage: language)
            if self.request?.id == request.id { addonSubtitles = found }
        }
    }

    func pickSubtitle(_ track: Int?) {
        addonSubtitleID = nil
        if let track { engine?.selectSubtitleTrack(index: track) } else { engine?.clearSubtitle() }
    }

    func pickSubtitle(_ subtitle: AddonSubtitle) {
        addonSubtitleID = subtitle.id
        engine?.selectSidecarSubtitle(url: subtitle.url)
    }

    // MARK: - Progress

    private func saveProgress() {
        guard let engine, let watch = request?.watch, !isLive, engine.duration > 0,
              engine.hasFirstFrameReadyForDisplay, engine.clock.currentTime > 0 else { return }
        WatchHistory.shared.record(watch, position: engine.clock.currentTime, duration: engine.duration)
    }

    private func scrobble(_ action: String) {
        guard let engine, let watch = request?.watch, !isLive, engine.duration > 0 else { return }
        TraktSync.shared.scrobble(action, context: watch, progress: engine.clock.currentTime / engine.duration * 100)
    }

    /// Keeps the display on while something plays.
    private func keepAwake(_ on: Bool) {
        if on, awake == nil {
            awake = ProcessInfo.processInfo.beginActivity(options: [.userInitiated, .idleDisplaySleepDisabled],
                                                          reason: "Playing video")
        } else if !on, let token = awake {
            ProcessInfo.processInfo.endActivity(token)
            awake = nil
        }
    }

    // MARK: - Controls

    func showControls() {
        if !controlsVisible {
            controlsVisible = true
            window?.showButtons(!isMini)
        }
        scheduleHide()
    }

    private func scheduleHide() {
        hideTask?.cancel()
        hideTask = Task {
            try? await Task.sleep(for: .seconds(3))
            guard !Task.isCancelled, engine?.state == .playing, !isScrubbing else { return }
            controlsVisible = false
            window?.showButtons(false)
            if isKey { NSCursor.setHiddenUntilMouseMoves(true) }
        }
    }

    private func showToast(_ text: String) {
        toast = text
        toastTask?.cancel()
        toastTask = Task {
            try? await Task.sleep(for: .seconds(1.4))
            if !Task.isCancelled { toast = nil }
        }
    }

    /// The keys that work while the player has the keyboard. Anything with ⌘, ⌃ or ⌥ is left
    /// to the menus.
    func handle(_ event: NSEvent) -> Bool {
        guard event.modifierFlags.isDisjoint(with: [.command, .control, .option]) else { return false }
        switch event.keyCode {
        case 49: togglePause()
        case 123: skipBack()
        case 124: skipForward()
        case 125: zap(by: 1)
        case 126: zap(by: -1)
        case 53: escape()
        default:
            switch event.charactersIgnoringModifiers?.lowercased() {
            case "m": toggleMute()
            case "f": toggleFullScreen()
            case "l" where isLive: lastChannel()
            case "c" where isLive: showsChannels.toggle()
            default: return false
            }
        }
        return true
    }

    /// Esc closes the channel list, then leaves full screen, then goes back.
    private func escape() {
        if showsChannels {
            showsChannels = false
        } else if isFullScreen {
            toggleFullScreen()
        } else if isMini {
            toggleMini()
        } else {
            close()
        }
    }
}

// MARK: - The window

extension PlayerSession: NSWindowDelegate {
    private func showWindow() {
        if let window {
            // Another channel stays in the mini player; a film is brought back to full size.
            if isMini, !isLive { toggleMini() }
            if !isMini { window.makeKeyAndOrderFront(nil) }
            return
        }
        guard let engine, let settings else { return }
        let window = PlayerWindow(PlayerView(session: self, engine: engine).environmentObject(settings))
        window.title = request?.title ?? "Tellio"
        window.delegate = self
        window.keys = { [weak self] in self?.handle($0) ?? false }
        self.window = window
        let full = window.placeOverMain()
        window.makeKeyAndOrderFront(nil)
        if isLive, UserDefaults.standard.bool(forKey: "player.liveOpensMini") {
            setMini(true)
        } else if full {
            window.toggleFullScreen(nil)
        }
    }

    func toggleFullScreen() {
        if isMini { setMini(false) }
        window?.toggleFullScreen(nil)
    }

    /// Picture in picture: the same window, small and on top of everything.
    func toggleMini() {
        if !isMini, isFullScreen {
            shrinkAfterFullScreen = true
            window?.toggleFullScreen(nil)
        } else {
            setMini(!isMini)
        }
    }

    private func setMini(_ mini: Bool) {
        guard let window, mini != isMini else { return }
        isMini = mini
        showsChannels = false
        showsStats = false
        if mini {
            frameBeforeMini = window.frame
            let screen = (window.screen ?? NSScreen.main)?.visibleFrame ?? window.frame
            window.minSize = NSSize(width: 320, height: 180)
            window.contentAspectRatio = NSSize(width: 16, height: 9)
            window.level = .floating
            window.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary]
            window.setFrame(NSRect(x: screen.maxX - 500, y: screen.minY + 20, width: 480, height: 270),
                            display: true, animate: true)
            MainWindow.show()
        } else {
            window.level = .normal
            window.collectionBehavior = .fullScreenPrimary
            // Lifts the 16:9 limit.
            window.contentResizeIncrements = NSSize(width: 1, height: 1)
            window.minSize = PlayerWindow.smallest
            window.setFrame(frameBeforeMini ?? window.frame, display: true, animate: true)
            window.makeKeyAndOrderFront(nil)
        }
        window.showButtons(!mini)
        showControls()
    }

    func windowShouldClose(_ sender: NSWindow) -> Bool {
        close()
        return false
    }

    func windowDidBecomeKey(_ notification: Notification) { isKey = true }
    func windowDidResignKey(_ notification: Notification) { isKey = false }
    func windowDidEnterFullScreen(_ notification: Notification) { isFullScreen = true }

    func windowDidExitFullScreen(_ notification: Notification) {
        isFullScreen = false
        if shrinkAfterFullScreen {
            shrinkAfterFullScreen = false
            setMini(true)
        }
    }
}

/// The player's and Multiview's window: the picture edge to edge, with the window's buttons over it.
final class PlayerWindow: NSWindow {
    static let smallest = NSSize(width: 760, height: 428)

    /// Keys the window deals with before anything in it.
    var keys: ((NSEvent) -> Bool)?

    init(_ content: some View) {
        super.init(contentRect: NSRect(x: 0, y: 0, width: 1280, height: 720),
                   styleMask: [.titled, .closable, .miniaturizable, .resizable, .fullSizeContentView],
                   backing: .buffered, defer: false)
        titleVisibility = .hidden
        titlebarAppearsTransparent = true
        backgroundColor = .black
        isReleasedWhenClosed = false
        collectionBehavior = .fullScreenPrimary
        tabbingMode = .disallowed
        appearance = NSAppearance(named: .darkAqua)
        minSize = Self.smallest
        let view = NSHostingView(rootView: content.ignoresSafeArea().preferredColorScheme(.dark))
        // The window decides its own size.
        view.sizingOptions = []
        contentView = view
    }

    /// Over the main window. Says whether that one is full screen, so this can be too.
    func placeOverMain() -> Bool {
        guard let main = MainWindow.window, !main.styleMask.contains(.fullScreen) else {
            center()
            return MainWindow.window != nil
        }
        setFrame(main.frame, display: false)
        return false
    }

    func showButtons(_ show: Bool) {
        for type in [NSWindow.ButtonType.closeButton, .miniaturizeButton, .zoomButton] {
            standardWindowButton(type)?.animator().alphaValue = show ? 1 : 0
        }
    }

    override func sendEvent(_ event: NSEvent) {
        // Text fields, like Multiview's search, still get their keys.
        if event.type == .keyDown, !(firstResponder is NSTextView), keys?(event) == true { return }
        super.sendEvent(event)
    }
}

/// Tellio's main window, which SwiftUI makes.
@MainActor
enum MainWindow {
    static var window: NSWindow? {
        NSApp.windows.first { $0.identifier?.rawValue.hasPrefix("main") == true }
    }

    static func show() { window?.makeKeyAndOrderFront(nil) }
}

