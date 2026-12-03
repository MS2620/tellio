import AetherEngine
import SwiftUI

/// Live TV: groups on the left, the picked programme with a muted preview, and the guide (or a
/// list) under it. The rules are the iPhone's, in ios/Sources/App/LiveTV/LiveTVView.swift; keep
/// the two in step.
struct LiveTVPage: View {
    /// From the search field at the top of the window.
    let query: String

    @EnvironmentObject private var settings: AppSettings
    @Environment(\.openSettings) private var openSettings
    @ObservedObject private var parental = ParentalLock.shared
    @ObservedObject private var session = PlayerSession.shared
    @ObservedObject private var multiview = MultiviewStore.shared

    @State private var categories: [XtreamCategory] = []
    @State private var qualityFolders: [String: [ChannelQuality]] = [:]
    @State private var selectedID: String?
    @State private var channels: [XtreamChannel] = []
    @State private var results: [XtreamChannel] = []
    @State private var epg: [Int: [XtreamEPGEntry]] = [:]
    @State private var loading = false
    @State private var error: String?
    @State private var loadedAccountID: String?
    @State private var reload = 0
    @State private var now = Date()
    /// The programme picked in the guide.
    @State private var selection: GuideSelection?

    @State private var pendingGroup: LiveGroup?
    @State private var pin = ""
    @State private var wrongPIN = false
    @State private var renaming: XtreamChannel?
    @State private var newName = ""

    private var prefs: Preferences { settings.prefs }

    private var groups: [LiveGroup] {
        LiveGroups.list(categories: categories, qualityFolders: qualityFolders, prefs: prefs, parental: parental)
    }

    private var selectedGroup: LiveGroup? { groups.first { $0.id == selectedID } }

    private var shownChannels: [XtreamChannel] {
        query.isEmpty ? LiveGroups.sorted(channels, in: selectedGroup, by: prefs.channelSort) : results
    }

    /// Reloads the channels when the group, or anything that changes the list, changes.
    private var channelsKey: String {
        "\(reload)|\(settings.xtream.id)|\(selectedID ?? "")|\(prefs.hiddenChannelIDs.count)|\(prefs.folders.hashValue)"
            + "|\(prefs.favouriteChannelIDs.count)|\(prefs.qualitySortCategoryIDs.sorted())|\(prefs.channelNames.hashValue)"
            + (selectedID == LiveGroup.recentID ? "|\(prefs.recentChannelIDs)" : "")
            + "|\(parental.isUnlocked)"
    }

    var body: some View {
        Group {
            if !settings.xtream.isConfigured {
                ContentUnavailableView {
                    Label("No IPTV account", systemImage: "tv")
                } description: {
                    Text("Add one in Settings › Connections, or bring your Apple TV setup across from Settings.")
                } actions: {
                    Button("Open Settings") { openSettings() }.buttonStyle(.glass)
                }
            } else if let error, categories.isEmpty {
                ContentUnavailableView {
                    Label("Can't load channels", systemImage: "exclamationmark.triangle")
                } description: {
                    Text(error)
                } actions: {
                    Button("Try again") { reload += 1 }.buttonStyle(.glass)
                }
            } else {
                HStack(spacing: 0) {
                    groupColumn.frame(width: 226)
                    guideColumn
                }
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .navigationTitle("Live TV")
        .toolbar(removing: .title)
        .task(id: "\(settings.xtream.id)|\(reload)|\(prefs.qualitySortCategoryIDs.sorted())") { await loadGroups() }
        .task(id: channelsKey) { await loadChannels() }
        .task(id: query) { await search() }
        .task {
            while !Task.isCancelled {
                try? await Task.sleep(for: .seconds(30))
                now = Date()
            }
        }
        .alert("Enter PIN", isPresented: Binding(get: { pendingGroup != nil }, set: { if !$0 { pendingGroup = nil } })) {
            SecureField("PIN", text: $pin)
            Button("Unlock") { unlock() }
            Button("Cancel", role: .cancel) { pin = "" }
        } message: {
            Text(wrongPIN ? "That PIN isn't right. Try again." : "\(pendingGroup?.name ?? String(localized: "This group")) is locked.")
        }
        .alert("Rename channel", isPresented: Binding(get: { renaming != nil }, set: { if !$0 { renaming = nil } })) {
            TextField("Name", text: $newName)
            Button("Save") { rename() }
            if let renaming, settings.prefs.channelNames[renaming.id] != nil {
                Button("Use the provider's name") { settings.prefs.channelNames[renaming.id] = nil }
            }
            Button("Cancel", role: .cancel) {}
        } message: {
            Text("Your name is used everywhere and saved for this IPTV account.")
        }
    }

    // MARK: - Groups

    private var groupColumn: some View {
        VStack(alignment: .leading, spacing: 0) {
            if settings.xtreamAccounts.count > 1 {
                Menu(settings.xtream.displayName) { AccountMenuItems(settings: settings) }
                    .menuStyle(.button)
                    .buttonStyle(.plain)
                    .font(.system(size: 12, weight: .bold))
                    .foregroundStyle(.secondary)
                    .help("Switch account")
                    .padding(.horizontal, 12)
                    .frame(height: 40)
            } else {
                Text(settings.xtream.displayName)
                    .font(.system(size: 12, weight: .bold))
                    .foregroundStyle(.secondary)
                    .lineLimit(1)
                    .padding(.horizontal, 12)
                    .frame(height: 40)
            }
            ScrollView {
                LazyVStack(spacing: 2) {
                    ForEach(groups) { group in
                        let selected = group.id == selectedID
                        Button { select(group) } label: {
                            Label(group.name, systemImage: group.locked ? "lock.fill" : group.icon)
                                .font(.system(size: 13, weight: .semibold))
                                .lineLimit(1)
                                .padding(.horizontal, 10)
                                .frame(maxWidth: .infinity, minHeight: 32, alignment: .leading)
                                .foregroundStyle(selected ? Theme.ink : .primary)
                                .background(.white.opacity(selected ? 1 : 0), in: .rect(cornerRadius: 9))
                                .contentShape(.rect)
                        }
                        .buttonStyle(.plain)
                        .help(group.name)
                        .accessibilityAddTraits(selected ? .isSelected : [])
                    }
                }
                .padding(.bottom, 16)
            }
        }
        .padding(.horizontal, 10)
        .overlay(alignment: .trailing) { Divider().overlay(.white.opacity(0.08)).ignoresSafeArea(edges: .top) }
    }

    // MARK: - Guide

    private var guideColumn: some View {
        let shown = shownChannels
        return VStack(alignment: .leading, spacing: 12) {
            header(count: shown.count)
            if query.isEmpty, let picked = selection ?? first(of: shown) {
                HStack(spacing: 14) {
                    if prefs.guidePreview { PreviewPicture(channel: picked.channel) { play(picked.channel) } }
                    ProgrammeCard(selection: picked, now: now) { play(picked.channel) }
                }
                .frame(height: 208)
                .task(id: "\(picked.channel.id)|\(session.request == nil)|\(multiview.channels.isEmpty)|\(prefs.guidePreview)") {
                    guard prefs.guidePreview, session.request == nil, multiview.channels.isEmpty else { return }
                    await ChannelPreview.shared.show(picked.channel, settings: settings)
                }
                .onDisappear { ChannelPreview.shared.stop() }
            }
            if shown.isEmpty {
                emptyState.padding(.top, 20)
                Spacer()
            } else if prefs.liveLayout == .guide, query.isEmpty {
                GuideGrid(channels: shown, epg: epg, now: now, showsGuide: prefs.showEPG,
                          showsNumbers: prefs.showChannelNumbers, scale: 6.8, selection: $selection,
                          isReminded: { ReminderStore.shared.isSet(channelID: $0, start: $1) },
                          menu: { channelMenu($0) })
            } else {
                list(shown)
            }
        }
        .padding(.horizontal, 20)
    }

    private func header(count: Int) -> some View {
        HStack(spacing: 12) {
            VStack(alignment: .leading, spacing: 1) {
                Text(query.isEmpty ? selectedGroup?.name ?? String(localized: "Live TV") : query)
                    .font(.system(size: 17, weight: .heavy))
                    .lineLimit(1)
                Text(query.isEmpty ? String(localized: "\(count) channels") : String(localized: "\(count) channels found"))
                    .font(.system(size: 12))
                    .foregroundStyle(.secondary)
            }
            if loading { ProgressView().controlSize(.small) }
            Spacer()
            Picker("Layout", selection: $settings.prefs.liveLayout) {
                ForEach(LiveLayout.allCases, id: \.self) { Text($0.label).tag($0) }
            }
            .pickerStyle(.segmented)
            .labelsHidden()
            .fixedSize()
            Button("Multiview", systemImage: "rectangle.split.2x2") {
                if let channel = selection?.channel ?? shownChannels.first { multiview.add(channel, pickNext: true) }
            }
            .buttonStyle(.glass)
            .disabled(shownChannels.isEmpty)
        }
        .frame(height: 52)
    }

    private func list(_ shown: [XtreamChannel]) -> some View {
        ScrollView {
            LazyVStack(spacing: 2) {
                ForEach(shown) { channel in
                    Button { play(channel) } label: {
                        ChannelRow(channel: channel,
                                   number: prefs.showChannelNumbers ? channel.number : nil,
                                   favourite: prefs.favouriteChannelIDs.contains(channel.id),
                                   folderName: selectedGroup?.isMixed == true || !query.isEmpty ? channel.folderName : nil,
                                   entries: epg[channel.id], now: now, showsGuide: prefs.showEPG)
                    }
                    .buttonStyle(.plain)
                    .contextMenu { channelMenu(channel) }
                }
            }
            .padding(.bottom, 20)
        }
    }

    /// The details are never empty: the first channel's programme on now.
    private func first(of shown: [XtreamChannel]) -> GuideSelection? {
        shown.first.map { GuideSelection(channel: $0, entry: NowNext.current(epg[$0.id], at: now)) }
    }

    @ViewBuilder
    private var emptyState: some View {
        if !query.isEmpty {
            Text(loading ? "Searching…" : "No channels match \u{201C}\(query)\u{201D}.").foregroundStyle(.secondary)
        } else if let group = selectedGroup, group.locked, !parental.isUnlocked {
            VStack(alignment: .leading, spacing: 10) {
                Text("\(group.name) is locked.").foregroundStyle(.secondary)
                Button("Enter PIN") { pendingGroup = group }.buttonStyle(.glass)
            }
        } else if !loading {
            Text(selectedGroup?.isFavourites == true ? "Right-click a channel and choose Add to Favourites."
                 : "No channels in this group.")
                .foregroundStyle(.secondary)
        }
    }

    @ViewBuilder
    private func channelMenu(_ channel: XtreamChannel) -> some View {
        let favourite = prefs.favouriteChannelIDs.contains(channel.id)
        Button(favourite ? "Remove from Favourites" : "Add to Favourites", systemImage: favourite ? "star.slash" : "star") {
            if favourite {
                settings.prefs.favouriteChannelIDs.remove(channel.id)
            } else {
                settings.prefs.favouriteChannelIDs.insert(channel.id)
            }
        }
        ForEach(prefs.folders) { folder in
            let inFolder = folder.channelIDs.contains(channel.id)
            Button(inFolder ? "Remove from \(folder.name)" : "Add to \(folder.name)",
                   systemImage: inFolder ? "minus.circle" : "plus.circle") {
                toggle(channel.id, inFolder: folder.id)
            }
        }
        Button("Add to Multiview", systemImage: "rectangle.split.2x2") { multiview.add(channel, pickNext: true) }
        Button("Rename…", systemImage: "pencil") {
            newName = channel.name
            renaming = channel
        }
        Divider()
        Button("Hide channel", systemImage: "eye.slash", role: .destructive) {
            settings.prefs.hiddenChannelIDs.insert(channel.id)
        }
    }

    // MARK: - Actions

    private func select(_ group: LiveGroup) {
        if group.locked && !parental.isUnlocked {
            pin = ""
            wrongPIN = false
            pendingGroup = group
            return
        }
        guard group.id != selectedID else { return }
        selection = nil
        selectedID = group.id
        if prefs.rememberLastCategory { settings.prefs.lastCategoryID = group.id }
    }

    private func unlock() {
        guard let group = pendingGroup else { return }
        if parental.matches(pin) {
            parental.unlock(minutes: prefs.unlockMinutes)
            pendingGroup = nil
            selectedID = group.id
        } else {
            wrongPIN = true
            // Ask again.
            DispatchQueue.main.async { pendingGroup = group }
        }
        pin = ""
    }

    private func rename() {
        guard let channel = renaming else { return }
        let name = newName.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !name.isEmpty, name != channel.name else { return }
        settings.prefs.channelNames[channel.id] = name == channel.providerName ? nil : name
    }

    private func toggle(_ channelID: Int, inFolder folderID: String) {
        guard let index = settings.prefs.folders.firstIndex(where: { $0.id == folderID }) else { return }
        var folder = settings.prefs.folders[index]
        if let position = folder.channelIDs.firstIndex(of: channelID) {
            folder.channelIDs.remove(at: position)
        } else {
            folder.channelIDs.append(channelID)
        }
        settings.prefs.folders[index] = folder
    }

    private func play(_ channel: XtreamChannel) {
        ChannelPlayback.play(channel, in: shownChannels, settings: settings,
                             nowPlaying: NowNext.current(epg[channel.id], at: Date())?.title)
    }

    // MARK: - Loading

    private func loadGroups() async {
        guard settings.xtream.isConfigured else { return }
        if loadedAccountID != settings.xtream.id {
            // Another account has different groups and channels, so start fresh.
            loadedAccountID = settings.xtream.id
            selectedID = nil
            selection = nil
            categories = []
            channels = []
            epg = [:]
        }
        do {
            categories = try await XtreamCache.shared.liveCategories(settings.xtreamClient)
            error = nil
            qualityFolders = await LiveGroups.qualityFolders(settings: settings)
            chooseGroupIfNeeded()
        } catch {
            self.error = error.localizedDescription
        }
    }

    /// Keeps the selection if it still exists, otherwise opens the last or first unlocked group.
    private func chooseGroupIfNeeded() {
        let list = groups
        if let selectedID, list.contains(where: { $0.id == selectedID }) { return }
        if prefs.rememberLastCategory, let last = prefs.lastCategoryID,
           let group = list.first(where: { $0.id == last }), !group.locked || parental.isUnlocked {
            selectedID = last
        } else {
            selectedID = list.first { !$0.isRecent && (!$0.locked || parental.isUnlocked) }?.id ?? list.first?.id
        }
    }

    private func loadChannels() async {
        guard let group = selectedGroup, !(group.locked && !parental.isUnlocked) else {
            channels = []
            return
        }
        loading = true
        let loaded = await LiveGroups.channels(in: group, settings: settings, parental: parental)
        guard !Task.isCancelled else { return }
        channels = loaded
        loading = false
        await loadGuide(for: LiveGroups.sorted(loaded, in: group, by: prefs.channelSort))
    }

    private func search() async {
        let text = query.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !text.isEmpty else {
            results = []
            return
        }
        try? await Task.sleep(for: .milliseconds(250))
        guard !Task.isCancelled else { return }
        loading = true
        defer { loading = false }
        let found = await ChannelPlayback.search(text, settings: settings, parental: parental)
        guard !Task.isCancelled else { return }
        results = found
        await loadGuide(for: found)
    }

    /// Downloads listings for the first few hundred channels that don't have them yet.
    private func loadGuide(for list: [XtreamChannel]) async {
        guard prefs.showEPG else { return }
        let pending = list.prefix(300).map(\.id).filter { epg[$0] == nil }
        await NowNext.load(pending, client: settings.xtreamClient) { batch in
            epg.merge(batch) { _, new in new }
        }
    }
}

/// Every IPTV account, with a tick by the one in use. Also in the Channel menu.
struct AccountMenuItems: View {
    @ObservedObject var settings: AppSettings

    var body: some View {
        ForEach(settings.xtreamAccounts) { account in
            Toggle(account.displayName, isOn: Binding(get: { account.id == settings.xtream.id },
                                                      set: { _ in settings.switchAccount(to: account.id) }))
        }
    }
}

// MARK: - Preview

/// The muted picture beside the programme's details. It stops before the player or Multiview
/// opens, because many providers allow one stream.
@MainActor
final class ChannelPreview: ObservableObject {
    static let shared = ChannelPreview()

    @Published private(set) var engine: AetherEngine?
    private var channelID: Int?

    func show(_ channel: XtreamChannel, settings: AppSettings) async {
        guard channel.id != channelID else { return }
        // Moving quickly through the guide doesn't open every channel on the way.
        try? await Task.sleep(for: .milliseconds(700))
        guard !Task.isCancelled,
              let url = settings.xtreamClient.liveURL(for: channel, format: settings.prefs.liveFormat) else { return }
        if engine == nil {
            engine = try? AetherEngine()
            engine?.logTag = "preview"
        }
        channelID = channel.id
        engine?.volume = 0
        let options = LoadOptions(
            suppressDisplayCriteria: true,
            httpHeaders: settings.xtreamClient.requestHeaders,
            isLive: true,
            nativeRemoteHLS: false,
            sharedOutputRole: .secondary
        )
        do {
            _ = try await engine?.load(url: url, options: options)
        } catch {
            // Cut short, or it failed: let go of it, so picking it again tries again.
            if channelID == channel.id { stop() }
        }
    }

    /// Returns whether a stream was open.
    @discardableResult
    func stop() -> Bool {
        guard channelID != nil else { return false }
        channelID = nil
        engine?.stop()
        return true
    }
}

private struct PreviewPicture: View {
    let channel: XtreamChannel
    let watch: () -> Void
    @ObservedObject private var preview = ChannelPreview.shared

    var body: some View {
        ZStack {
            Color.black.opacity(0.5)
            ChannelLogo(channel: channel, width: 84, height: 54)
            if let engine = preview.engine { PreviewVideo(engine: engine) }
        }
        .overlay(alignment: .bottomLeading) {
            Text("PREVIEW · \(channel.name.uppercased()) · MUTED")
                .font(.system(size: 11, weight: .heavy))
                .lineLimit(1)
                .padding(.horizontal, 10)
                .frame(height: 24)
                .background(.black.opacity(0.6), in: .capsule)
                .padding(10)
        }
        .frame(width: 370, height: 208)
        .clipShape(.rect(cornerRadius: 14))
        .contentShape(.rect)
        .onTapGesture(perform: watch)
        .help("Watch channel")
    }
}

private struct PreviewVideo: View {
    @ObservedObject var engine: AetherEngine

    var body: some View {
        AetherPlayerSurface(engine: engine)
            .opacity(engine.hasFirstFrameReadyForDisplay ? 1 : 0)
            .allowsHitTesting(false)
    }
}
