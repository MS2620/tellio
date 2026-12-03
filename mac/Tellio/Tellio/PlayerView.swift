import AetherEngine
import AVKit
import SwiftUI

/// The player: the picture edge to edge, with one bar of controls that hides with the pointer.
struct PlayerView: View {
    @ObservedObject var session: PlayerSession
    @ObservedObject var engine: AetherEngine
    @ObservedObject private var clock: PlaybackClock
    @EnvironmentObject private var settings: AppSettings
    @State private var scrubbing: Double?

    init(session: PlayerSession, engine: AetherEngine) {
        self.session = session
        self.engine = engine
        _clock = ObservedObject(wrappedValue: engine.clock)
    }

    private var request: PlaybackRequest? { session.request }

    private var errorMessage: String? {
        if let error = session.loadError { return error }
        if case .error(let message) = engine.state { return message }
        return nil
    }

    private var isLoading: Bool {
        errorMessage == nil && (!engine.hasFirstFrameReadyForDisplay || engine.isBuffering)
    }

    private var shown: Bool { session.controlsVisible || errorMessage != nil }

    var body: some View {
        HStack(spacing: 0) {
            picture
            if session.showsChannels, let live = request?.live {
                ChannelColumn(session: session, live: live)
                    .frame(width: 340)
                    .transition(.move(edge: .trailing))
            }
        }
        .background(.black)
        .foregroundStyle(.white)
        .animation(.easeOut(duration: 0.2), value: session.showsChannels)
    }

    private var picture: some View {
        ZStack {
            AetherPlayerSurface(engine: engine)

            SubtitleOverlay(cues: engine.subtitleCues, time: clock.sourceTime,
                            fontSize: settings.prefs.subtitleSize.points * (session.isMini ? 0.3 : 0.66),
                            bottom: session.isMini ? 14 : shown ? 140 : 48)

            // Drag the picture to move the window; double-click for full screen.
            Color.clear
                .contentShape(.rect)
                .onTapGesture(count: 2) {
                    if session.isMini { session.toggleMini() } else { session.toggleFullScreen() }
                }
                .gesture(WindowDragGesture())

            if isLoading { ProgressView().controlSize(.large) }

            if let errorMessage, !session.isMini { errorCard(errorMessage) }

            Group {
                if session.isMini { miniControls } else { controls }
            }
            .opacity(shown ? 1 : 0)
            .allowsHitTesting(shown)
            .animation(.easeOut(duration: 0.2), value: shown)

            if session.showsStats, !session.isMini {
                StatsPanel(engine: engine, clock: clock, isLive: session.isLive)
                    .padding(.top, 56)
                    .padding(.trailing, 20)
                    .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topTrailing)
            }

            if let toast = session.toast {
                Text(toast)
                    .font(.system(size: 13, weight: .bold))
                    .padding(.horizontal, 16)
                    .padding(.vertical, 10)
                    .background(.black.opacity(0.6), in: .capsule)
                    .allowsHitTesting(false)
            }
        }
        .clipped()
        .onContinuousHover { phase in
            if case .active = phase { session.showControls() }
        }
    }

    // MARK: - Controls

    private var controls: some View {
        VStack(spacing: 0) {
            topBar
            Spacer()
            VStack(spacing: 8) {
                buttons
                if session.isLive { liveLine } else { timeline }
            }
            .padding(.horizontal, 20)
            .padding(.top, 10)
            .padding(.bottom, 14)
            .glassEffect(.regular, in: .rect(cornerRadius: 26))
            .frame(maxWidth: 880)
            .padding(.horizontal, 20)
            .padding(.bottom, 26)
        }
        .background {
            LinearGradient(stops: [.init(color: .black.opacity(0.62), location: 0), .init(color: .clear, location: 0.2),
                                   .init(color: .clear, location: 0.64), .init(color: .black.opacity(0.5), location: 1)],
                           startPoint: .top, endPoint: .bottom)
                .allowsHitTesting(false)
        }
    }

    private var topBar: some View {
        HStack(alignment: .top, spacing: 14) {
            Button("Back", systemImage: "chevron.left") { session.close() }
                .buttonStyle(PlayerButtonStyle(size: 36, glass: true))
                .help("Back")
            VStack(alignment: .leading, spacing: 2) {
                Text(request?.title ?? "")
                    .font(.system(size: 15, weight: .bold))
                if let line = session.isLive ? session.nowProgramme?.title ?? request?.subtitle : request?.subtitle {
                    Text(line)
                        .font(.system(size: 12, weight: .medium))
                        .foregroundStyle(.white.opacity(0.75))
                }
            }
            .lineLimit(1)
            .padding(.top, 2)
            Spacer()
            Text(quality)
                .font(.system(size: 12, weight: .semibold))
                .foregroundStyle(.white.opacity(0.8))
                .padding(.top, 10)
            if session.isLive {
                Button("Multiview", systemImage: "rectangle.split.2x2") { session.openMultiview() }
                    .buttonStyle(PlayerButtonStyle(size: 36, glass: true))
                    .help("Multiview")
            }
        }
        .padding(.top, 8)
        // Clear of the window's own buttons.
        .padding(.leading, session.isFullScreen ? 20 : 99)
        .padding(.trailing, 20)
    }

    /// "2160p · HEVC".
    private var quality: String {
        let height = Int(engine.sourceVideoHeight)
        return [height > 0 ? "\(height)p" : nil, engine.sourceVideoCodecName.map(PlayerLabels.codec)]
            .compactMap { $0 }.joined(separator: " · ")
    }

    private var buttons: some View {
        HStack(spacing: 0) {
            HStack(spacing: 8) {
                Button(session.isMuted ? "Unmute" : "Mute", systemImage: volumeIcon) { session.toggleMute() }
                    .buttonStyle(PlayerButtonStyle())
                    .help("Mute (M)")
                Slider(value: Binding(get: { session.isMuted ? 0 : session.volume }, set: { session.setVolume($0) })) {
                    Text("Volume")
                }
                .labelsHidden()
                .controlSize(.small)
                .tint(.white)
                .frame(width: 104)
            }
            .frame(maxWidth: .infinity, alignment: .leading)

            HStack(spacing: 18) {
                if session.isLive {
                    Button("Previous channel", systemImage: "backward.end.fill") { session.zap(by: -1) }
                        .buttonStyle(PlayerButtonStyle(size: 40))
                        .help("Previous channel (↑)")
                } else {
                    Button("Skip back", systemImage: skipIcon("gobackward", settings.prefs.seekBackSeconds)) { session.skipBack() }
                        .buttonStyle(PlayerButtonStyle(size: 40))
                        .disabled(!engine.canSeek)
                        .help("Skip back (←)")
                }
                Button(engine.state == .paused ? "Play" : "Pause",
                       systemImage: engine.state == .paused ? "play.fill" : "pause.fill") { session.togglePause() }
                    .buttonStyle(PlayerButtonStyle(size: 44, icon: 24))
                if session.isLive {
                    Button("Next channel", systemImage: "forward.end.fill") { session.zap(by: 1) }
                        .buttonStyle(PlayerButtonStyle(size: 40))
                        .help("Next channel (↓)")
                } else {
                    Button("Skip forward", systemImage: skipIcon("goforward", settings.prefs.seekForwardSeconds)) { session.skipForward() }
                        .buttonStyle(PlayerButtonStyle(size: 40))
                        .disabled(!engine.canSeek)
                        .help("Skip forward (→)")
                }
            }

            HStack(spacing: 4) {
                if session.isLive, let channel = session.channel {
                    Button("Channels", systemImage: "list.bullet") { session.showsChannels.toggle() }
                        .help("Channels (C)")
                    let favourite = settings.prefs.favouriteChannelIDs.contains(channel.id)
                    Button(favourite ? "Remove from Favourites" : "Add to Favourites",
                           systemImage: favourite ? "star.fill" : "star") { session.toggleFavourite() }
                        .help(favourite ? "Remove from Favourites" : "Add to Favourites")
                }
                menu("Audio and subtitles", "captions.bubble") {
                    Section("Audio") { AudioMenuItems(engine: engine) }
                    Section("Subtitles") { SubtitleMenuItems(session: session, engine: engine) }
                }
                .onHover { if $0 { session.findAddonSubtitles() } }
                Button("Picture in picture", systemImage: "pip.enter") { session.toggleMini() }
                    .help("Picture in picture")
                AirPlayButton(player: engine.currentAVPlayer)
                    .frame(width: 34, height: 34)
                    .help("AirPlay")
                menu("More", "ellipsis") { more }
                Button("Full screen", systemImage: session.isFullScreen ? "arrow.down.right.and.arrow.up.left"
                       : "arrow.up.left.and.arrow.down.right") { session.toggleFullScreen() }
                    .help("Full screen (F)")
            }
            .buttonStyle(PlayerButtonStyle())
            .frame(maxWidth: .infinity, alignment: .trailing)
        }
    }

    /// The symbols with a number in them stop at 90.
    private func skipIcon(_ name: String, _ seconds: Int) -> String {
        seconds > 90 ? name : "\(name).\(seconds)"
    }

    private var volumeIcon: String {
        if session.isMuted || session.volume == 0 { return "speaker.slash.fill" }
        return session.volume < 0.5 ? "speaker.wave.1.fill" : "speaker.wave.2.fill"
    }

    private func menu<Items: View>(_ title: LocalizedStringKey, _ icon: String, @ViewBuilder items: () -> Items) -> some View {
        Menu(content: items) {
            Label(title, systemImage: icon)
                .labelStyle(.iconOnly)
                .font(.system(size: 15, weight: .semibold))
                .frame(width: 34, height: 34)
                .contentShape(.circle)
        }
        .menuStyle(.button)
        .buttonStyle(.plain)
        .menuIndicator(.hidden)
        .fixedSize()
        .help(title)
    }

    @ViewBuilder
    private var more: some View {
        if session.isLive {
            Button("Last channel") { session.lastChannel() }
            Button("Jump to live") { session.jumpToLive() }
            Button("Reload channel") { session.reload() }
        } else {
            Button("Restart from the beginning") { session.restart() }
            Menu("Speed") { SpeedMenuItems(session: session) }
        }
        Divider()
        PictureMenuItems(session: session)
    }

    private var timeline: some View {
        let time = scrubbing ?? clock.currentTime
        return HStack(spacing: 12) {
            Text(PlayerLabels.time(time)).frame(width: 56, alignment: .leading)
            Slider(value: Binding(get: { time }, set: { scrubbing = $0 }), in: 0...max(engine.duration, 1)) {
                Text("Position")
            } onEditingChanged: { editing in
                session.isScrubbing = editing
                guard !editing, let target = scrubbing else { return }
                Task {
                    await session.seek(to: target)
                    scrubbing = nil
                }
            }
            .labelsHidden()
            .controlSize(.small)
            .tint(.white)
            .disabled(!engine.canSeek || engine.duration <= 0)
            Text("-" + PlayerLabels.time(max(engine.duration - time, 0))).frame(width: 56, alignment: .trailing)
        }
        .font(.system(size: 12, weight: .semibold).monospacedDigit())
        .foregroundStyle(.white.opacity(0.85))
    }

    private var liveLine: some View {
        HStack(spacing: 12) {
            Text("LIVE")
                .font(.system(size: 11, weight: .heavy))
                .foregroundStyle(Theme.ink)
                .padding(.horizontal, 8)
                .padding(.vertical, 3)
                .background(Theme.live, in: .capsule)
            if let programme = session.nowProgramme, let start = programme.start, let end = programme.end {
                Text(DayFormat.time(start))
                ProgressView(value: NowNext.progress(programme, at: Date()))
                    .tint(Theme.live)
                Text(DayFormat.time(end))
            } else {
                Spacer()
            }
            if let live = request?.live {
                Text("\(live.index + 1) of \(live.channels.count)").foregroundStyle(.white.opacity(0.7))
            }
        }
        .font(.system(size: 12, weight: .semibold).monospacedDigit())
        .frame(height: 20)
    }

    private var miniControls: some View {
        ZStack {
            Color.black.opacity(0.3).allowsHitTesting(false)
            Button(engine.state == .paused ? "Play" : "Pause",
                   systemImage: engine.state == .paused ? "play.fill" : "pause.fill") { session.togglePause() }
                .buttonStyle(PlayerButtonStyle(size: 54, icon: 24, glass: true))
            HStack {
                Button("Close", systemImage: "xmark") { session.close() }
                Spacer()
                Button("Back to Tellio", systemImage: "pip.exit") { session.toggleMini() }
            }
            .buttonStyle(PlayerButtonStyle(size: 32, icon: 13, glass: true))
            .padding(12)
            .frame(maxHeight: .infinity, alignment: .top)
        }
    }

    private func errorCard(_ message: String) -> some View {
        VStack(spacing: 12) {
            Image(systemName: "exclamationmark.triangle.fill")
                .font(.system(size: 26))
                .foregroundStyle(Theme.warning)
            Text("This stream couldn't be played").font(.system(size: 16, weight: .heavy))
            Text(message)
                .font(.system(size: 12))
                .foregroundStyle(.white.opacity(0.7))
                .multilineTextAlignment(.center)
                .lineLimit(4)
            HStack(spacing: 10) {
                Button("Close") { session.close() }.buttonStyle(.glass)
                Button { session.reload() } label: { Text("Try again").foregroundStyle(Theme.ink) }
                    .buttonStyle(.glassProminent)
                    .tint(.white)
            }
            .controlSize(.large)
        }
        .padding(24)
        .frame(width: 380)
        .glassEffect(.regular, in: .rect(cornerRadius: 22))
    }
}

/// A round icon button that lights up under the pointer.
struct PlayerButtonStyle: ButtonStyle {
    var size: CGFloat = 34
    var icon: CGFloat = 15
    var glass = false

    func makeBody(configuration: Configuration) -> some View {
        Face(configuration: configuration, size: size, icon: icon, glass: glass)
    }

    private struct Face: View {
        let configuration: Configuration
        let size: CGFloat
        let icon: CGFloat
        let glass: Bool
        @State private var hovering = false
        @Environment(\.isEnabled) private var isEnabled

        var body: some View {
            configuration.label
                .labelStyle(.iconOnly)
                .font(.system(size: max(icon, size > 36 ? 19 : 0), weight: .semibold))
                .frame(width: size, height: size)
                .background(.white.opacity(configuration.isPressed ? 0.25 : hovering && isEnabled ? 0.14 : 0), in: .circle)
                .glassEffect(glass ? .regular : .identity, in: .circle)
                .contentShape(.circle)
                .opacity(isEnabled ? 1 : 0.4)
                .onHover { hovering = $0 }
        }
    }
}

// MARK: - Menus

// Used by the player's buttons and by the menu bar.

struct AudioMenuItems: View {
    @ObservedObject var engine: AetherEngine

    var body: some View {
        ForEach(engine.audioTracks) { track in
            Toggle(PlayerLabels.track(track), isOn: Binding(get: { track.id == engine.activeAudioTrackIndex },
                                                           set: { _ in engine.selectAudioTrack(index: track.id) }))
        }
    }
}

struct SubtitleMenuItems: View {
    @ObservedObject var session: PlayerSession
    @ObservedObject var engine: AetherEngine

    var body: some View {
        Toggle("Off", isOn: Binding(get: { engine.activeSubtitleTrackIndex == nil && session.addonSubtitleID == nil },
                                    set: { _ in session.pickSubtitle(nil) }))
        ForEach(engine.subtitleTracks) { track in
            Toggle(PlayerLabels.track(track),
                   isOn: Binding(get: { track.id == engine.activeSubtitleTrackIndex && session.addonSubtitleID == nil },
                                 set: { _ in session.pickSubtitle(track.id) }))
        }
        if !session.addonSubtitles.isEmpty {
            Section("From addons") {
                ForEach(session.addonSubtitles) { subtitle in
                    Toggle("\(subtitle.languageName) · \(subtitle.addonName)",
                           isOn: Binding(get: { session.addonSubtitleID == subtitle.id },
                                         set: { _ in session.pickSubtitle(subtitle) }))
                }
            }
        }
    }
}

struct SpeedMenuItems: View {
    @ObservedObject var session: PlayerSession

    var body: some View {
        ForEach([0.75, 1, 1.25, 1.5, 2] as [Float], id: \.self) { speed in
            Toggle(speed == 1 ? String(localized: "Normal") : "\(speed.formatted())×",
                   isOn: Binding(get: { session.speed == speed }, set: { _ in session.setSpeed(speed) }))
        }
    }
}

struct PictureMenuItems: View {
    @ObservedObject var session: PlayerSession

    var body: some View {
        Toggle("Dialogue boost", isOn: Binding(get: { session.settings?.prefs.dialogueBoost ?? false },
                                               set: { _ in session.toggleDialogueBoost() }))
        Toggle("Night mode", isOn: Binding(get: { session.settings?.prefs.nightMode ?? false },
                                           set: { _ in session.toggleNightMode() }))
        Toggle("Fill screen", isOn: Binding(get: { session.fillScreen }, set: { _ in session.toggleFill() }))
        Toggle("Playback stats", isOn: $session.showsStats)
            .keyboardShortcut("i")
    }
}

// MARK: - Over the picture

/// The channels either side of this one, with what's on.
private struct ChannelColumn: View {
    @ObservedObject var session: PlayerSession
    let live: LiveContext
    @EnvironmentObject private var settings: AppSettings
    @State private var epg: [Int: [XtreamEPGEntry]] = [:]

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack(alignment: .top) {
                VStack(alignment: .leading, spacing: 2) {
                    Text("Channels").font(.system(size: 17, weight: .heavy))
                    Text([live.channel.folderName, String(localized: "\(live.channels.count) channels")]
                        .compactMap { $0 }.joined(separator: " · "))
                        .font(.system(size: 12))
                        .foregroundStyle(.secondary)
                        .lineLimit(1)
                }
                Spacer()
                Button("Close", systemImage: "xmark") { session.showsChannels = false }
                    .buttonStyle(PlayerButtonStyle(size: 30, icon: 12))
            }
            .padding(16)

            ScrollViewReader { proxy in
                ScrollView {
                    LazyVStack(spacing: 2) {
                        ForEach(Array(live.channels.enumerated()), id: \.offset) { index, channel in
                            Button { session.zap(to: index) } label: {
                                HStack(spacing: 12) {
                                    ChannelLogo(channel: channel, width: 48, height: 30)
                                    VStack(alignment: .leading, spacing: 2) {
                                        Text(channel.name).font(.system(size: 13, weight: .bold))
                                        Text(NowNext.current(epg[channel.id], at: Date())?.title ?? " ")
                                            .font(.system(size: 12))
                                            .foregroundStyle(.secondary)
                                    }
                                    .lineLimit(1)
                                    Spacer(minLength: 0)
                                }
                                .padding(.horizontal, 10)
                                .padding(.vertical, 7)
                                .background(.white.opacity(index == live.index ? 0.18 : 0), in: .rect(cornerRadius: 10))
                                .contentShape(.rect)
                            }
                            .buttonStyle(.plain)
                            .id(index)
                        }
                    }
                    .padding(.horizontal, 8)
                    .padding(.bottom, 16)
                }
                .onAppear { proxy.scrollTo(live.index, anchor: .center) }
            }
        }
        .background(Theme.base)
        .task(id: live.index) {
            guard settings.prefs.showEPG else { return }
            // The channels near this one; the rest load as you move along.
            let near = live.channels.indices.filter { abs($0 - live.index) <= 30 }.map { live.channels[$0].id }
            await NowNext.load(near.filter { epg[$0] == nil }, client: settings.xtreamClient) { batch in
                epg.merge(batch) { _, new in new }
            }
        }
    }
}

/// Facts about the stream (⌘I).
private struct StatsPanel: View {
    @ObservedObject var engine: AetherEngine
    @ObservedObject var clock: PlaybackClock
    let isLive: Bool

    private var source: String {
        let width = Int(engine.sourceVideoWidth), height = Int(engine.sourceVideoHeight)
        let size = width > 0 && height > 0 ? "\(width) × \(height)" : String(localized: "Unknown size")
        return [size, engine.sourceVideoCodecName.map(PlayerLabels.codec)].compactMap { $0 }.joined(separator: " · ")
    }

    private var audio: String {
        let track = engine.audioTracks.first { $0.id == engine.activeAudioTrackIndex } ?? engine.audioTracks.first
        return track.map { "\(PlayerLabels.track($0)) · \(PlayerLabels.sound($0))" } ?? String(localized: "None")
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            Text("Playback stats").font(.system(size: 14, weight: .heavy))
            Grid(alignment: .leading, horizontalSpacing: 18, verticalSpacing: 5) {
                row("Source", source)
                if let rate = engine.sourceVideoFrameRate, rate > 0 {
                    let label = String(format: "%g fps", (rate * 100).rounded() / 100)
                    row("Frame rate", engine.sourceVideoScan.isInterlaced ? String(localized: "\(label) · interlaced") : label)
                }
                row("Picture", PlayerLabels.format(engine.videoFormat))
                if engine.sourceVideoBitrate > 0 {
                    row("Bitrate", String(format: "%.1f Mb/s", Double(engine.sourceVideoBitrate) / 1_000_000))
                }
                row("Track", audio)
                row("Delivery", PlayerLabels.delivery(engine.audioDelivery))
                row("Route", PlayerLabels.route(engine.videoRoute, live: isLive))
                if let decoder = engine.activeVideoDecoder { row("Decoder", decoder) }
                if isLive { row("Behind live", "\(Int(clock.behindLiveSeconds.rounded())) s") }
            }
            .font(.system(size: 12))
        }
        .padding(16)
        .frame(maxWidth: 420, alignment: .leading)
        .fixedSize(horizontal: true, vertical: true)
        .glassEffect(.regular, in: .rect(cornerRadius: 16))
        .allowsHitTesting(false)
    }

    private func row(_ title: LocalizedStringKey, _ value: String) -> some View {
        GridRow {
            Text(title).foregroundStyle(.secondary)
            Text(value).fontWeight(.semibold).lineLimit(1)
        }
    }
}

/// The engine's subtitles (text, and pictures such as PGS) over the video. Keep it in step with
/// the iPhone's, in ios/Sources/App/Player/PlayerSession.swift.
struct SubtitleOverlay: View {
    let cues: [SubtitleCue]
    let time: Double
    var fontSize: CGFloat = 29
    var bottom: CGFloat = 48

    var body: some View {
        let active = cues.filter { $0.startTime <= time && time < $0.endTime }
        let text = active.compactMap(\.text).joined(separator: "\n")

        GeometryReader { geo in
            ForEach(active) { cue in
                if case .image(let image) = cue.body {
                    // Position is [0, 1] against the video frame.
                    Image(decorative: image.cgImage, scale: 1)
                        .resizable()
                        .frame(width: image.position.width * geo.size.width,
                               height: image.position.height * geo.size.height)
                        .position(x: image.position.midX * geo.size.width, y: image.position.midY * geo.size.height)
                }
            }
            if !text.isEmpty {
                Text(text)
                    .font(.system(size: fontSize, weight: .bold))
                    .multilineTextAlignment(.center)
                    .shadow(color: .black, radius: 3)
                    .shadow(color: .black, radius: 1)
                    .padding(.horizontal, 40)
                    .padding(.bottom, bottom)
                    .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .bottom)
                    .animation(.easeOut(duration: 0.2), value: bottom)
            }
        }
        .allowsHitTesting(false)
    }
}

struct AirPlayButton: NSViewRepresentable {
    let player: AVPlayer?

    func makeNSView(context: Context) -> AVRoutePickerView {
        let view = AVRoutePickerView()
        view.isRoutePickerButtonBordered = false
        view.setRoutePickerButtonColor(.white, for: .normal)
        return view
    }

    func updateNSView(_ view: AVRoutePickerView, context: Context) { view.player = player }
}

// MARK: - Words

/// Keep these in step with the Apple TV's, in Sources/Views/PlayerView.swift.
enum PlayerLabels {
    /// "1:04:12" or "21:14".
    static func time(_ seconds: Double) -> String {
        guard seconds.isFinite else { return "0:00" }
        let total = max(Int(seconds), 0)
        let h = total / 3600, m = total % 3600 / 60, s = total % 60
        return h > 0 ? String(format: "%d:%02d:%02d", h, m, s) : String(format: "%d:%02d", m, s)
    }

    /// The track's own name, or its language.
    static func track(_ track: TrackInfo) -> String {
        let name = track.name.trimmingCharacters(in: .whitespaces)
        if !name.isEmpty { return name }
        if let code = track.language, !code.isEmpty { return LanguageOptions.languageName(code) }
        return String(localized: "Track \(track.id + 1)")
    }

    static func sound(_ track: TrackInfo) -> String {
        if track.isAtmos { return "Dolby Atmos" }
        if track.isDTSX { return "DTS:X" }
        let codec: String
        switch track.codec.lowercased() {
        case "eac3": codec = "Dolby Digital+"
        case "ac3": codec = "Dolby Digital"
        case "truehd": codec = "Dolby TrueHD"
        default: codec = track.codec.uppercased()
        }
        switch track.channels {
        case 8: return "\(codec) 7.1"
        case 6: return "\(codec) 5.1"
        case 2: return String(localized: "\(codec) Stereo")
        case 1: return String(localized: "\(codec) Mono")
        default: return codec
        }
    }

    static func codec(_ codec: String) -> String {
        switch codec.lowercased() {
        case "h264": return "H.264"
        case "hevc": return "HEVC"
        case "mpeg2video": return "MPEG-2"
        case "vc1": return "VC-1"
        default: return codec.uppercased()
        }
    }

    static func format(_ format: VideoFormat) -> String {
        switch format {
        case .sdr: return "SDR"
        case .hdr10: return "HDR10"
        case .hdr10Plus: return "HDR10+"
        case .dolbyVision: return "Dolby Vision"
        case .hlg: return "HLG"
        @unknown default: return String(localized: "Video")
        }
    }

    static func delivery(_ delivery: AudioDelivery) -> String {
        switch delivery {
        case .none: return "—"
        case .noAudioInSource: return String(localized: "No sound in this video")
        case .streamCopy: return String(localized: "Passed through unchanged")
        case .bridged: return String(localized: "Converted for this Mac")
        case .decoded: return String(localized: "Decoded on this Mac")
        case .droppedNoPipeline: return String(localized: "Sound format not supported")
        case .playerManaged: return String(localized: "Apple's player")
        @unknown default: return "—"
        }
    }

    static func route(_ route: VideoRoute, live: Bool) -> String {
        switch route {
        case .none: return "—"
        case .remoteBypass: return String(localized: "Apple's player (direct)")
        case .loopback: return String(localized: "Apple's player via the engine")
        case .software: return live ? String(localized: "Engine live pipeline") : String(localized: "Engine software pipeline")
        case .audio: return String(localized: "Audio only")
        @unknown default: return "—"
        }
    }
}

