import NaviCore
import NaviDictation
import SwiftUI

@Observable
@MainActor
final class SettingsModel {
    struct Toggle: Identifiable {
        let id: String
        let title: String
        var detail: String?
        let get: @MainActor () -> Bool
        let set: @MainActor (Bool) -> Void
        var isShown: @MainActor () -> Bool = { true }
    }

    struct Choice: Identifiable {
        struct Option: Identifiable {
            let id: String
            let title: String
        }

        let id: String
        let title: String
        let options: [Option]
        let get: @MainActor () -> String
        let set: @MainActor (String) -> Void
        var isShown: @MainActor () -> Bool = { true }
    }

    struct Permission: Identifiable {
        let id: String
        let title: String
        let detail: String
        let isGranted: @MainActor () -> Bool
        let request: @MainActor () -> Void
    }

    var captureKeys: [Toggle] = []
    var afterShot: [Toggle] = []
    var whileCapturing: [Toggle] = []
    var color: [Toggle] = []
    var colorChoices: [Choice] = []
    var pickColorShortcut: @MainActor () -> String = { "" }
    var changePickColorShortcut: @MainActor () -> Void = {}
    var talkToType: [Toggle] = []
    var talkToTypeOptions: [Toggle] = []
    var talkToTypeChoices: [Choice] = []
    var vocabulary: VocabularyStore?
    var refreshTraceDirectory: @MainActor () -> Void = {}
    var hasTraceDirectory: @MainActor () -> Bool = { false }
    var isClearingTraces: @MainActor () -> Bool = { false }
    var traceProblem: @MainActor () -> String? = { nil }
    var revealTraces: @MainActor () -> Void = {}
    var clearTraces: @MainActor () -> Void = {}
    var permissions: [Permission] = []
    var saveFolder: @MainActor () -> URL = { FileManager.default.homeDirectoryForCurrentUser }
    var followsSystemSaveFolder: @MainActor () -> Bool = { true }
    var chooseSaveFolder: @MainActor () -> Void = {}
    var resetSaveFolder: @MainActor () -> Void = {}
    var talkKey: @MainActor () -> String = { "" }
    var changeTalkKey: @MainActor () -> Void = {}
    var historyShortcut: @MainActor () -> String = { "" }
    var changeHistoryShortcut: @MainActor () -> Void = {}
    var clearHistory: @MainActor () -> Void = {}
    var checkForUpdates: @MainActor () -> Void = {}
    var isUpdateWaiting: @MainActor () -> Bool = { false }
    var restartToUpdate: @MainActor () -> Void = {}
    var usageSharing: [Toggle] = []
    var fetchUsage: @MainActor () async throws -> UsageSummary = { throw URLError(.cancelled) }
    var showsUsage = false
    var page: SettingsPage = .capture
    private(set) var revision = 0

    func refresh() { revision += 1 }

    func binding(_ toggle: Toggle) -> Binding<Bool> {
        Binding(
            get: { [self] in _ = revision; return toggle.get() },
            set: { [self] value in toggle.set(value); refresh() }
        )
    }

    func binding(_ choice: Choice) -> Binding<String> {
        Binding(
            get: { [self] in _ = revision; return choice.get() },
            set: { [self] value in choice.set(value); refresh() }
        )
    }

    func shown(_ toggles: [Toggle]) -> [Toggle] {
        _ = revision
        return toggles.filter { $0.isShown() }
    }

    func shown(_ choices: [Choice]) -> [Choice] {
        _ = revision
        return choices.filter { $0.isShown() }
    }

    func isGranted(_ permission: Permission) -> Bool {
        _ = revision
        return permission.isGranted()
    }

    var isMissingPermission: Bool {
        _ = revision
        return permissions.contains { !$0.isGranted() }
    }

    var currentTalkKey: String {
        _ = revision
        return talkKey()
    }

    var currentPickColorShortcut: String {
        _ = revision
        return pickColorShortcut()
    }

    var currentHistoryShortcut: String {
        _ = revision
        return historyShortcut()
    }

    var saveFolderPath: String {
        _ = revision
        return (saveFolder().path as NSString).abbreviatingWithTildeInPath
    }

    var hasCustomSaveFolder: Bool {
        _ = revision
        return !followsSystemSaveFolder()
    }

    func revealUsage() {
        showsUsage = true
        page = .usage
    }
}

enum SettingsPage: String, CaseIterable, Identifiable {
    case capture, talkToType, vocabulary, history, permissions, about, usage

    var id: String { rawValue }

    var title: String {
        switch self {
        case .capture: "Capture"
        case .talkToType: "Talk to Type"
        case .vocabulary: "Vocabulary"
        case .history: "History"
        case .permissions: "Permissions"
        case .about: "About"
        case .usage: "Usage"
        }
    }

    var symbol: String {
        switch self {
        case .capture: "camera.viewfinder"
        case .talkToType: "mic"
        case .vocabulary: "character.book.closed"
        case .history: "clock.arrow.circlepath"
        case .permissions: "lock.shield"
        case .about: "info.circle"
        case .usage: "chart.bar"
        }
    }
}

enum SettingsMetrics {
    static let size = CGSize(width: 720, height: 500)
    static let sidebarWidth: CGFloat = 210
    static let badgeSize: CGFloat = 7
    static let stateAnimation = Animation.easeOut(duration: 0.15)
    static let clearedFeedback: Duration = .milliseconds(1200)
}

struct SettingsView: View {
    @Bindable var model: SettingsModel

    var body: some View {
        NavigationSplitView {
            List(pages, selection: $model.page) { page in
                SidebarRow(page: page, showsBadge: page == .permissions && model.isMissingPermission)
                    .tag(page)
            }
            .contextMenu {
                Button("Show Usage", action: model.revealUsage)
            }
            .frame(minWidth: SettingsMetrics.sidebarWidth)
            .navigationSplitViewColumnWidth(SettingsMetrics.sidebarWidth)
            .toolbar(removing: .sidebarToggle)
        } detail: {
            detail
                .navigationTitle(model.page.title)
        }
        .frame(minWidth: SettingsMetrics.size.width, minHeight: SettingsMetrics.size.height)
    }

    private var pages: [SettingsPage] {
        SettingsPage.allCases.filter { page in
            switch page {
            case .vocabulary: model.vocabulary != nil
            case .usage: model.showsUsage || model.page == .usage
            default: true
            }
        }
    }

    @ViewBuilder private var detail: some View {
        switch model.page {
        case .capture: CapturePage(model: model)
        case .talkToType: TalkToTypePage(model: model)
        case .vocabulary:
            if let store = model.vocabulary { VocabularyPage(store: store) }
        case .history: HistoryPage(model: model)
        case .permissions: PermissionsPage(model: model)
        case .about: AboutPage(model: model)
        case .usage: UsagePage(model: model)
        }
    }
}

private struct SidebarRow: View {
    let page: SettingsPage
    let showsBadge: Bool

    var body: some View {
        HStack {
            Label(page.title, systemImage: page.symbol)
            Spacer()
            if showsBadge {
                Circle()
                    .fill(.orange)
                    .frame(width: SettingsMetrics.badgeSize, height: SettingsMetrics.badgeSize)
                    .accessibilityLabel("A permission is off")
            }
        }
    }
}

struct SectionTitle: View {
    let text: String

    init(_ text: String) { self.text = text }

    var body: some View {
        Text(text).fontWeight(.medium)
    }
}

struct ToggleRows: View {
    let toggles: [SettingsModel.Toggle]
    let model: SettingsModel

    var body: some View {
        ForEach(toggles) { toggle in
            Toggle(isOn: model.binding(toggle)) {
                Text(toggle.title)
                if let detail = toggle.detail { Text(detail) }
            }
        }
    }
}

private struct CapturePage: View {
    let model: SettingsModel

    var body: some View {
        Form {
            Section { ToggleRows(toggles: model.shown(model.captureKeys), model: model) } header: { SectionTitle("Keys") }
            Section {
                ToggleRows(toggles: model.shown(model.afterShot), model: model)
                LabeledContent("Save To") {
                    HStack(spacing: 8) {
                        Text(model.saveFolderPath)
                            .foregroundStyle(.secondary)
                            .lineLimit(1)
                            .truncationMode(.middle)
                            .help(model.saveFolderPath)
                        if model.hasCustomSaveFolder {
                            Button("Use macOS Folder", action: model.resetSaveFolder)
                        }
                        Button("Change…", action: model.chooseSaveFolder)
                    }
                }
            } header: {
                SectionTitle("After a shot")
            }
            Section {
                ToggleRows(toggles: model.shown(model.whileCapturing), model: model)
            } header: {
                SectionTitle("While capturing")
            }
            Section {
                LabeledContent("Pick Color") {
                    HStack(spacing: 8) {
                        Text(model.currentPickColorShortcut).foregroundStyle(.secondary)
                        Button("Change…", action: model.changePickColorShortcut)
                    }
                }
                ForEach(model.shown(model.colorChoices)) { choice in
                    Picker(choice.title, selection: model.binding(choice)) {
                        ForEach(choice.options) { Text($0.title).tag($0.id) }
                    }
                }
                ToggleRows(toggles: model.shown(model.color), model: model)
            } header: {
                SectionTitle("Color")
            }
        }
        .formStyle(.grouped)
    }
}

private struct TalkToTypePage: View {
    let model: SettingsModel
    @State private var confirmsTraceClear = false

    var body: some View {
        Form {
            Section {
                ToggleRows(toggles: model.shown(model.talkToType), model: model)
                LabeledContent("Talk Key") {
                    HStack(spacing: 8) {
                        Text(model.currentTalkKey).foregroundStyle(.secondary)
                        Button("Change…", action: model.changeTalkKey)
                    }
                }
            }
            let options = model.shown(model.talkToTypeOptions)
            let choices = model.shown(model.talkToTypeChoices)
            if !options.isEmpty || !choices.isEmpty {
                Section {
                    ToggleRows(toggles: options, model: model)
                    ForEach(choices) { choice in
                        Picker(choice.title, selection: model.binding(choice)) {
                            ForEach(choice.options) { Text($0.title).tag($0.id) }
                        }
                    }
                } header: {
                    SectionTitle("Options")
                }
            }
            if model.hasTraceDirectory() || model.isClearingTraces() || model.traceProblem() != nil {
                Section {
                    if model.hasTraceDirectory() {
                        Button("Reveal in Finder", action: model.revealTraces)
                        Button("Clear All Dictation Traces…", role: .destructive) { confirmsTraceClear = true }
                            .disabled(model.isClearingTraces())
                    }
                    if model.isClearingTraces() {
                        ProgressView("Clearing dictation traces…")
                    }
                    if let problem = model.traceProblem() {
                        Text(problem).foregroundStyle(.secondary)
                    }
                } header: {
                    SectionTitle("Dictation Traces")
                }
            }
        }
        .formStyle(.grouped)
        .onAppear(perform: model.refreshTraceDirectory)
        .confirmationDialog("Clear all dictation traces?", isPresented: $confirmsTraceClear) {
            Button("Clear All Dictation Traces", role: .destructive, action: model.clearTraces)
        } message: {
            Text("This permanently deletes saved dictation audio and traces, including flagged traces. History, promoted cases, and audit reports stay.")
        }
        .animation(SettingsMetrics.stateAnimation, value: model.revision)
    }
}

private struct HistoryPage: View {
    let model: SettingsModel
    @State private var showsCleared = false

    var body: some View {
        Form {
            Section {
                LabeledContent("Open History") {
                    HStack(spacing: 8) {
                        Text(model.currentHistoryShortcut).foregroundStyle(.secondary)
                        Button("Change…", action: model.changeHistoryShortcut)
                    }
                }
                LabeledContent {
                    if showsCleared {
                        Label("Cleared", systemImage: "checkmark")
                            .foregroundStyle(.secondary)
                            .transition(.opacity)
                    } else {
                        Button("Clear", action: clear).transition(.opacity)
                    }
                } label: {
                    Text("Clear History")
                    Text("Pinned items stay")
                }
                .animation(SettingsMetrics.stateAnimation, value: showsCleared)
            }
        }
        .formStyle(.grouped)
    }

    private func clear() {
        model.clearHistory()
        showsCleared = true
        Task { @MainActor in
            try? await Task.sleep(for: SettingsMetrics.clearedFeedback)
            showsCleared = false
        }
    }
}

private struct PermissionsPage: View {
    let model: SettingsModel

    var body: some View {
        Form {
            Section {
                ForEach(model.permissions) { permission in
                    let granted = model.isGranted(permission)
                    LabeledContent {
                        if granted {
                            Image(systemName: "checkmark.circle.fill")
                                .foregroundStyle(.green)
                                .accessibilityLabel("On")
                        } else {
                            Button("Turn On…", action: permission.request)
                        }
                    } label: {
                        Text(permission.title)
                        Text(permission.detail)
                    }
                    .animation(SettingsMetrics.stateAnimation, value: granted)
                }
            }
        }
        .formStyle(.grouped)
    }
}

private struct AboutPage: View {
    let model: SettingsModel

    private var isUpdateWaiting: Bool {
        _ = model.revision
        return model.isUpdateWaiting()
    }

    var body: some View {
        Form {
            Section {
                LabeledContent("Version", value: Self.version)
                LabeledContent("Updates") {
                    if isUpdateWaiting {
                        Button("Restart to Update", action: model.restartToUpdate)
                    } else {
                        Button("Check Now", action: model.checkForUpdates)
                    }
                }
            }
            Section {
                ToggleRows(toggles: model.shown(model.usageSharing), model: model)
            } header: {
                SectionTitle("Usage")
            }
        }
        .formStyle(.grouped)
    }

    private static var version: String {
        let info = Bundle.main.infoDictionary
        let short = info?["CFBundleShortVersionString"] as? String ?? ""
        let build = info?["CFBundleVersion"] as? String ?? ""
        return build.isEmpty ? short : "\(short) (\(build))"
    }
}

private struct UsagePage: View {
    private enum Load {
        case loading
        case loaded(UsageSummary)
        case failed
    }

    let model: SettingsModel
    @State private var load = Load.loading

    var body: some View {
        Form {
            switch load {
            case .loading:
                Section {
                    HStack(spacing: 8) {
                        ProgressView().controlSize(.small)
                        Text("Loading…").foregroundStyle(.secondary)
                    }
                }
            case .failed:
                Section {
                    LabeledContent {
                        Button("Try Again") { Task { await refresh() } }
                    } label: {
                        Text("Couldn't load usage")
                        Text("Check your connection")
                    }
                }
            case let .loaded(summary):
                Section {
                    if summary.features.isEmpty {
                        Text("No usage in the last 30 days").foregroundStyle(.secondary)
                    }
                    ForEach(summary.features) { feature in
                        LabeledContent(feature.title) {
                            Text(feature.count, format: .number).monospacedDigit()
                        }
                    }
                } header: {
                    HStack {
                        SectionTitle(summary.headline)
                        Spacer()
                        Button("Refresh") { Task { await refresh() } }
                            .controlSize(.small)
                    }
                } footer: {
                    Text("Totals for everyone over the last 30 days").foregroundStyle(.secondary)
                }
            }
        }
        .formStyle(.grouped)
        .task { await refresh() }
    }

    private func refresh() async {
        if case .failed = load { load = .loading }
        do {
            load = .loaded(try await model.fetchUsage())
        } catch {
            load = .failed
        }
    }
}
