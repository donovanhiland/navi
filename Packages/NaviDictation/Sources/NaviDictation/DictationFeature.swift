import AppKit
import NaviCore
import Observation
import os

@MainActor
public final class DictationFeature {
    private static let saveTracesKey = "dictation.saveTraces"
    private static let acceptedTraceKey = "dictation.latestAcceptedTrace"
    private static let enabledKey = "dictation.enabled"
    private static let keepReadyKey = "dictation.keepMicrophoneReady"
    private static let headphoneSoundKey = "dictation.keepHeadphoneSound"
    private static let tapTogglesKey = "dictation.tapToToggle"
    private static let liveTextKey = "dictation.liveText"
    private static let pillGlowKey = "dictation.pillGlow"
    private static let learnWordsKey = "dictation.learnWords"
    private static let numbersKey = "dictation.numbersAsDigits"
    private static let listsKey = "dictation.formatLists"
    private static let punctuationKey = "dictation.spokenPunctuation"
    private static let learnDelay: Duration = .seconds(5)
    nonisolated private static let logger = Logger(subsystem: "com.donovanhiland.navi", category: "Dictation")

    private let inbox: Inbox
    private let triggerStore = DictationTriggerStore(defaults: .standard)
    private var isSuspended = false
    private let pill = DictationPill()
    private let pasteFailed = PasteFailedCard()
    private let microphone = Microphone()
    private var monitor: FnKeyMonitor?
    private var session: Session?
    private var jobs: [UUID: Task<Void, Never>] = [:]
    private var lastJob: Task<Void, Never>?
    private var isProcessing: Bool { !jobs.isEmpty }
    private var pastingLast = 0
    private var isStarted = false
    private var levelTimer: Timer?
    private var learnTask: Task<Void, Never>?
    private var traceStore: DictationTraceStore?
    private var traceGeneration: DictationTraceGeneration?
    private let traceUI = TraceUI()
    private var latestAccepted: (date: Date, id: UUID)?
    private var screenObserver: (any NSObjectProtocol)?

    public let vocabulary = VocabularyStore()

    public var onProblem: (@MainActor (String) -> Void)?

    public var isEnabled: Bool {
        get { UserDefaults.standard.object(forKey: Self.enabledKey) as? Bool ?? true }
        set {
            UserDefaults.standard.set(newValue, forKey: Self.enabledKey)
            if isStarted, !isSuspended { newValue ? attachMonitor() : detachMonitor() }
            updateMicrophone()
        }
    }

    @Observable @MainActor
    fileprivate final class TraceUI {
        var snapshot = DictationTraceStore.Snapshot()
        var enabled = false
        var problem: String?
        var clearing = false
    }

    private static var traceDirectory: URL {
        Inbox.defaultDirectory.appending(path: "DictationTraces", directoryHint: .isDirectory)
    }

    public var savesTraces: Bool {
        get { UserDefaults.standard.bool(forKey: Self.saveTracesKey) }
        set {
            UserDefaults.standard.set(newValue, forKey: Self.saveTracesKey)
            if newValue { startTraces() }
            else {
                traceGeneration?.invalidate()
                traceGeneration = nil
                traceUI.enabled = false
                traceUI.problem = nil
            }
        }
    }

    public var hasTraceDirectory: Bool { traceUI.snapshot.exists }
    public var traceProblem: String? { traceUI.problem }
    public var isClearingTraces: Bool { traceUI.clearing }

    private func storeForTraces() -> DictationTraceStore {
        if let traceStore { return traceStore }
        let store = DictationTraceStore(root: Self.traceDirectory)
        traceStore = store
        return store
    }

    private func startTraces() {
        guard savesTraces, traceGeneration == nil else { return }
        let generation = DictationTraceGeneration()
        traceGeneration = generation
        traceUI.enabled = true
        storeForTraces().start(generation: generation, completion: traceCompletion(generation))
    }

    private func traceCompletion(
        _ generation: DictationTraceGeneration? = nil, reportFailure: Bool = false
    ) -> DictationTraceStore.Completion {
        { [weak self] snapshot, error in
            DispatchQueue.main.async {
                guard let self, generation?.isValid ?? true else { return }
                self.traceUI.snapshot = snapshot
                if generation != nil { self.traceUI.problem = error?.message }
                if reportFailure, let error { self.onProblem?(error.message) }
            }
        }
    }

    public func refreshTraceDirectory() {
        if let traceStore {
            traceStore.reveal(completion: traceCompletion())
        } else {
            var directory: ObjCBool = false
            let path = Self.traceDirectory
            let exists = FileManager.default.fileExists(atPath: path.path, isDirectory: &directory)
            traceUI.snapshot.exists = exists && directory.boolValue
                && (try? path.resourceValues(forKeys: [.isSymbolicLinkKey]).isSymbolicLink) == false
        }
    }

    public func revealTraces() {
        storeForTraces().reveal { [weak self] snapshot, error in
            DispatchQueue.main.async {
                guard let self else { return }
                self.traceUI.snapshot = snapshot
                if let error { self.traceUI.problem = error.message }
                if snapshot.exists { NSWorkspace.shared.activateFileViewerSelecting([Self.traceDirectory]) }
            }
        }
    }

    public func clearTraces() {
        guard !traceUI.clearing else { return }
        traceGeneration?.invalidate()
        traceGeneration = nil
        traceUI.snapshot = .init()
        traceUI.clearing = true
        storeForTraces().clear { [weak self] snapshot, error in
            DispatchQueue.main.async {
                guard let self else { return }
                self.traceUI.clearing = false
                self.traceUI.snapshot = snapshot
                self.traceUI.problem = error?.message
            }
        }
        startTraces()
    }

    public struct TraceFlag: Sendable {
        public let id: UUID
        public let isFlagged: Bool
    }

    public func traceFlag(for historyID: UUID) -> TraceFlag? {
        guard traceUI.enabled, let entry = traceUI.snapshot.history[historyID] else { return nil }
        return TraceFlag(id: entry.id, isFlagged: entry.flagged)
    }

    public var lastTraceToFlag: UUID? {
        guard traceUI.enabled else { return nil }
        let acceptedID = latestAccepted?.id
            ?? UserDefaults.standard.string(forKey: Self.acceptedTraceKey).flatMap(UUID.init(uuidString:))
        return traceUI.snapshot.flagCandidate(acceptedID: acceptedID)
    }

    public func setTraceFlag(
        _ flag: Bool, id: UUID, historyID: UUID? = nil, offerNote: @escaping @MainActor @Sendable () -> Void = {}
    ) {
        guard let generation = traceGeneration, let store = traceStore else { return }
        if let historyID {
            guard let current = traceFlag(for: historyID), current.id == id else {
                onProblem?(DictationTraceStore.SaveError.missing.message)
                return
            }
            guard current.isFlagged != flag else { return }
        } else {
            guard flag, lastTraceToFlag == id else {
                onProblem?(DictationTraceStore.SaveError.missing.message)
                return
            }
        }
        store.edit(flag ? .flag : .unflag, id: id, historyID: historyID, generation: generation) { [weak self] snapshot, error in
            DispatchQueue.main.async {
                guard let self, generation.isValid else { return }
                self.traceUI.snapshot = snapshot
                self.traceUI.problem = error?.message
                if let error {
                    if error != .unknownFiles { self.onProblem?(error.message); return }
                }
                if flag, snapshot.entries[id]?.flagged == true { offerNote() }
            }
        }
    }

    public func saveTraceNote(_ note: String, id: UUID) {
        guard let generation = traceGeneration, let store = traceStore else {
            onProblem?("Turn on Save Dictation Traces to add the note.")
            return
        }
        store.edit(.note(note), id: id, historyID: nil, generation: generation,
                   completion: traceCompletion(generation, reportFailure: true))
    }

    public var keepsMicrophoneReady: Bool {
        get { UserDefaults.standard.object(forKey: Self.keepReadyKey) as? Bool ?? false }
        set {
            UserDefaults.standard.set(newValue, forKey: Self.keepReadyKey)
            updateMicrophone()
        }
    }

    public var keepsHeadphoneSound: Bool {
        get { UserDefaults.standard.object(forKey: Self.headphoneSoundKey) as? Bool ?? true }
        set {
            UserDefaults.standard.set(newValue, forKey: Self.headphoneSoundKey)
            microphone.keepsHeadphoneSound = newValue
        }
    }

    public var tapToggles: Bool {
        get { UserDefaults.standard.object(forKey: Self.tapTogglesKey) as? Bool ?? false }
        set {
            UserDefaults.standard.set(newValue, forKey: Self.tapTogglesKey)
            monitor?.tapToggles = newValue
        }
    }

    public private(set) lazy var trigger: DictationTrigger = triggerStore.load()

    public func setTrigger(_ newValue: DictationTrigger) {
        guard newValue != trigger else { return }
        trigger = newValue
        triggerStore.save(newValue)
        Self.logger.info("Talk to Type key is now \(newValue.name, privacy: .public)")
        guard monitor != nil else { return }
        detachMonitor()
        attachMonitor()
    }

    public var needsFnKey: Bool { isEnabled && trigger.usesFnKey }

    public func suspendTrigger() {
        isSuspended = true
        detachMonitor()
    }

    public func resumeTrigger() {
        isSuspended = false
        if isStarted, isEnabled { attachMonitor() }
    }

    public var showsLiveText: Bool {
        get { UserDefaults.standard.object(forKey: Self.liveTextKey) as? Bool ?? true }
        set { UserDefaults.standard.set(newValue, forKey: Self.liveTextKey) }
    }

    public var pillGlow: PillGlowStyle {
        get { UserDefaults.standard.string(forKey: Self.pillGlowKey).flatMap(PillGlowStyle.init(rawValue:)) ?? .standard }
        set { UserDefaults.standard.set(newValue.rawValue, forKey: Self.pillGlowKey) }
    }

    public var learnsWords: Bool {
        get { UserDefaults.standard.object(forKey: Self.learnWordsKey) as? Bool ?? true }
        set {
            UserDefaults.standard.set(newValue, forKey: Self.learnWordsKey)
            if newValue { learnSoon() } else { learnTask?.cancel() }
        }
    }

    public var writesNumbersAsDigits: Bool {
        get { UserDefaults.standard.object(forKey: Self.numbersKey) as? Bool ?? true }
        set { UserDefaults.standard.set(newValue, forKey: Self.numbersKey) }
    }

    public var formatsLists: Bool {
        get { UserDefaults.standard.object(forKey: Self.listsKey) as? Bool ?? true }
        set { UserDefaults.standard.set(newValue, forKey: Self.listsKey) }
    }

    public var writesSpokenPunctuation: Bool {
        get { UserDefaults.standard.object(forKey: Self.punctuationKey) as? Bool ?? true }
        set { UserDefaults.standard.set(newValue, forKey: Self.punctuationKey) }
    }

    var formatting: DictationFormatting {
        DictationFormatting(
            numbers: writesNumbersAsDigits,
            lists: formatsLists,
            punctuation: writesSpokenPunctuation,
            protectedTerms: (vocabulary.added + vocabulary.learned).map(\.text)
        )
    }

    public var isBusy: Bool { session != nil || isProcessing || pastingLast > 0 || TextInserter.isBusy }

    public var isSavingTrace: Bool { traceStore?.isSaving == true || traceUI.clearing }

    public var showsPasteCard: Bool { pasteFailed.isVisible }

    public static var isLoadingModel: Bool { SpeechEngines.isLoadingModel }

    public static var isAskingPermission: Bool { DictationPermissions.isAsking }

    public var hasChosen: Bool { UserDefaults.standard.object(forKey: Self.enabledKey) != nil }

    public init(inbox: Inbox) {
        self.inbox = inbox
        microphone.keepsHeadphoneSound = keepsHeadphoneSound
        microphone.onCaptureLost { [weak self] ids in
            Task { @MainActor in self?.captureLost(ids) }
        }
    }

    private func watchLid() {
        guard screenObserver == nil else { return }
        let microphone = microphone
        screenObserver = NotificationCenter.default.addObserver(
            forName: NSApplication.didChangeScreenParametersNotification, object: nil, queue: nil
        ) { _ in microphone.checkInput() }
    }

    private func captureLost(_ ids: [UUID]) {
        var lost = false
        for id in ids {
            if session?.id == id {
                cancelSession()
                monitor?.reset()
                lost = true
            }
            if let job = jobs[id] {
                job.cancel()
                lost = true
            }
        }
        guard lost else { return }
        onProblem?("The microphone stopped, so nothing was typed. Try again.")
    }

    public func start() {
        isStarted = true
        startTraces()
        watchLid()
        SpeechEngines.warmUpParakeet()
        TextCleaner.prewarm()
        Task { [vocabulary] in
            await vocabulary.dropJunk()
            vocabulary.applyToEngine()
        }
        watchHistory()
        if isEnabled { attachMonitor() }
        updateMicrophone()
    }

    private func watchHistory() {
        guard isStarted else { return }
        withObservationTracking {
            _ = inbox.items
        } onChange: { [weak self] in
            Task { @MainActor in self?.watchHistory() }
        }
        learnSoon()
    }

    private func learnSoon() {
        guard isStarted, learnsWords else { return }
        learnTask?.cancel()
        learnTask = Task { [weak self] in
            try? await Task.sleep(for: Self.learnDelay)
            guard !Task.isCancelled, let self, self.learnsWords else { return }
            let texts = self.inbox.items.filter { $0.kind == .text }.compactMap(\.text)
            await self.vocabulary.learn(from: texts)
        }
    }

    public func stop() {
        isStarted = false
        screenObserver.map(NotificationCenter.default.removeObserver)
        screenObserver = nil
        learnTask?.cancel()
        learnTask = nil
        detachMonitor()
        microphone.close()
    }

    private func updateMicrophone() {
        let microphone = microphone
        let usable = isStarted && isEnabled && DictationPermissions.microphone == .granted
        guard session == nil, !isProcessing else { return }
        guard usable else {
            microphone.close()
            return
        }
        if keepsMicrophoneReady {
            guard !microphone.isRunning else { return }
            Task.detached(priority: .userInitiated) {
                do { try microphone.open() } catch {
                    Self.logger.error("Could not keep the microphone ready: \(error.localizedDescription)")
                }
            }
        } else {
            microphone.pause()
            Task.detached(priority: .utility) {
                do { try microphone.prepare() } catch {
                    Self.logger.error("Could not set up the microphone: \(error.localizedDescription)")
                }
            }
        }
    }

    public func pasteLastDictation() {
        guard session == nil, !isProcessing else { return }
        let last = inbox.items.filter { $0.kind == .dictation }.max { $0.createdAt < $1.createdAt }
        guard let text = last?.text else {
            onProblem?("No dictation yet.")
            return
        }
        pastingLast += 1
        Task {
            await paste(text)
            pastingLast -= 1
        }
    }

    @discardableResult
    private func paste(_ text: String) async -> Bool {
        guard TextInserter.hasAccessibility else {
            TextInserter.requestAccessibility()
            pasteFailed.show(text, reason: .needsAccessibility)
            return true
        }
        let target = await PasteTarget.current()
        guard !Task.isCancelled else { return false }
        if target == .nowhere {
            Self.logger.info("Nothing to type into, showing Copy")
            pasteFailed.show(text, reason: .nowhereToPaste)
            return true
        }
        return await TextInserter.insert(text)
    }

    public func borrowFnKey() { SystemFnKey.takeOver() }

    public func giveBackFnKey() { SystemFnKey.giveBack() }

    public var isFnKeyBorrowed: Bool { SystemFnKey.isTakenOver }

    public static var hasPermissions: Bool { DictationPermissions.allGranted }

    public static func requestPermissions() async -> Bool { await DictationPermissions.requestAll() }

    private func attachMonitor() {
        guard !isSuspended else { return }
        if monitor == nil {
            monitor = FnKeyMonitor(
                onAction: { [weak self] action in self?.handle(action) },
                onIdleEscape: { [weak self] in
                    self?.pasteFailed.hide()
                    self?.cancelProcessing(reason: "Esc")
                }
            )
        }
        let trigger = trigger
        monitor?.tapToggles = tapToggles
        monitor?.trigger = trigger
        if monitor?.start() == false {
            Self.logger.error("Could not register \(trigger.name, privacy: .public) for Talk to Type")
            onProblem?("Navi could not use \(trigger.name) for Talk to Type. Another app may own it.")
        }
    }

    private func detachMonitor() {
        monitor?.stop()
        monitor = nil
        cancelProcessing(reason: "Talk to Type turned off")
        cancelSession()
    }

    private func handle(_ action: FnGesture.Action) {
        switch action {
        case .begin: begin()
        case .lock: lock()
        case .commit: commit()
        case .cancel: cancelSession()
        }
    }

    private struct Heard: Sendable {
        let text: String
        let engine: String
        var model: String?
        var locale: String?
        var completedAt: ContinuousClock.Instant?
    }

    private struct Session {
        let id: UUID
        let transcription: Task<Heard, any Error>
        let pressedAt: ContinuousClock.Instant
        let capturedAt: Date
        let trace: DictationTraceRecorder?
        let sourceApp: String?
        let sourceBundleID: String?
    }

    private func begin() {
        let pressedAt = ContinuousClock.now
        let capturedAt = Date.now
        guard session == nil else {
            monitor?.reset()
            return
        }
        guard DictationPermissions.microphone == .granted, DictationPermissions.speechRecognition != .denied else {
            askForPermissions()
            return
        }
        guard DictationPermissions.speechRecognition == .granted else {
            askForPermissions()
            return
        }

        pasteFailed.hide()
        pill.model.glowStyle = pillGlow
        pill.model.showsWords = showsLiveText
        pill.show()
        startLevelTimer()
        TextCleaner.prewarm()

        let id = UUID()
        let (stream, continuation) = AsyncStream<AudioChunk>.makeStream()
        var onPartial: PartialHandler?
        if showsLiveText {
            onPartial = { [weak self] text in
                Task { @MainActor in self?.showLiveText(text, for: id) }
            }
        }
        let formatting = formatting
        let app = NSWorkspace.shared.frontmostApplication
        let trace = traceGeneration.map {
            DictationTraceRecorder(
                id: id, pressed: pressedAt, capturedAt: capturedAt, generation: $0,
                sourceApp: .init(name: app?.localizedName, bundleID: app?.bundleIdentifier), formatting: formatting
            )
        }
        let transcription = Task.detached { [trace] () -> Heard in
            let engine = await SpeechEngines.best()
            let name = String(describing: type(of: engine))
            if engine is ParakeetEngine {
                let text = try await LiveDictation(onPartial: onPartial, formatting: formatting, trace: trace).transcribe(audio: stream)
                return Heard(text: text, engine: name, model: trace == nil ? nil : String(describing: ParakeetModel.version),
                             completedAt: trace == nil ? nil : .now)
            }
            let cleaner = TextCleaner(formatting: formatting)
            guard let trace else {
                let raw = try await engine.transcribe(audio: stream, onPartial: onPartial)
                return Heard(text: await cleaner.clean(raw), engine: name)
            }
            let start = ContinuousClock.now
            let passID = trace.beginPass()
            let raw = try await engine.transcribe(audio: stream, onPartial: onPartial, observeAudio: trace.observeAudio())
            let recognized = ContinuousClock.now
            let text = await cleaner.clean(raw) { sentences, decisions, joined in
                guard let passID else { return }
                trace.sink(for: passID)?(.init(raw: raw, text: raw, tokens: [], terms: nil, result: .skipped))
                trace.finishPass(passID, trigger: .whole, range: 0..<0, started: start, ended: recognized,
                                 status: .applied, repaired: sentences)
                let selected = sentences.indices.map { TraceSentence(passID: passID, index: $0, selection: .whole) }
                trace.select(selected, decisions: decisions, joined: joined, reused: nil)
            }
            return Heard(text: text, engine: name, locale: engine.traceLocale, completedAt: .now)
        }
        let session = Session(
            id: id, transcription: transcription, pressedAt: pressedAt, capturedAt: capturedAt, trace: trace,
            sourceApp: app?.localizedName, sourceBundleID: app?.bundleIdentifier
        )
        self.session = session

        let microphone = microphone
        if microphone.isRunning {
            microphone.beginCapture(id: id, into: continuation, includePreRoll: true)
            return
        }
        Task.detached(priority: .userInitiated) { [weak self] in
            do {
                try microphone.open()
            } catch {
                await MainActor.run {
                    Self.logger.error("Could not start the microphone: \(error.localizedDescription)")
                    continuation.finish()
                    guard let self, self.session?.id == session.id else { return }
                    self.cancelSession()
                    self.monitor?.reset()
                    self.onProblem?("Navi could not start the microphone.")
                }
                return
            }
            await MainActor.run {
                guard let self, self.session?.id == session.id else {
                    continuation.finish()
                    self?.updateMicrophone()
                    return
                }
                microphone.beginCapture(id: session.id, into: continuation, includePreRoll: true)
                Self.logger.info("Microphone ready \((ContinuousClock.now - session.pressedAt).milliseconds) ms after the press")
            }
        }
    }

    private func showLiveText(_ text: String, for id: UUID) {
        guard session?.id == id, !text.isEmpty else { return }
        pill.model.liveText = text
    }

    private func lock() {
        guard session != nil else { return }
        pill.model.isLocked = true
    }

    private func commit() {
        guard let session else { return }
        self.session = nil
        levelTimer?.invalidate()
        levelTimer = nil
        pill.model.phase = .thinking
        let previous = lastJob
        let released = ContinuousClock.now
        let job = Task {
            await self.process(session, released: released, after: previous)
            await previous?.value
        }
        jobs[session.id] = job
        lastJob = job
    }

    private func process(_ session: Session, released: ContinuousClock.Instant, after previous: Task<Void, Never>?) async {
        let id = session.id
        defer {
            jobs[id] = nil
            if jobs.isEmpty {
                lastJob = nil
                if self.session == nil { pill.hide() }
                updateMicrophone()
            }
        }
        await microphone.waitForReleaseTail(releasedAt: released)
        let tailEnded = ContinuousClock.now
        let tail = tailEnded - released
        microphone.endCapture(id: id)
        let heard: Heard
        do {
            let transcription = session.transcription
            heard = try await withTaskCancellationHandler {
                try await transcription.value
            } onCancel: {
                transcription.cancel()
            }
        } catch {
            guard !Task.isCancelled else { return }
            Self.logger.error("Speech failed: \(error.localizedDescription)")
            onProblem?("Navi could not turn your speech into text. Try again.")
            return
        }
        let queueStarted = session.trace.map { _ in ContinuousClock.now }
        await previous?.value
        let queueEnded = session.trace.map { _ in ContinuousClock.now }
        guard !Task.isCancelled else { return }
        if self.session == nil, jobs.keys.allSatisfy({ $0 == id }) { pill.hide() }
        let ready = ContinuousClock.now
        Self.logger.info(
            "Release to text: \((ready - released).milliseconds) ms (tail \(tail.milliseconds) ms), engine \(heard.engine, privacy: .public), \(heard.text.split(whereSeparator: \.isWhitespace).count) words"
        )
        let text = heard.text
        guard !text.isEmpty else { return }
        guard await paste(text) else { return }
        guard let item = inbox.add(text: text, kind: .dictation, sourceApp: session.sourceApp, sourceBundleID: session.sourceBundleID)
        else { return }
        acceptTrace(
            session, historyID: item.id, heard: heard, released: released, tailEnded: tailEnded,
            queueStarted: queueStarted, queueEnded: queueEnded, ready: ready
        )
    }

    private func acceptTrace(
        _ session: Session, historyID: UUID, heard: Heard, released: ContinuousClock.Instant,
        tailEnded: ContinuousClock.Instant, queueStarted: ContinuousClock.Instant?,
        queueEnded: ContinuousClock.Instant?, ready: ContinuousClock.Instant
    ) {
        let date = Date(timeIntervalSince1970: (session.capturedAt.timeIntervalSince1970 * 1000).rounded() / 1000)
        if latestAccepted.map({ ($0.date, $0.id.uuidString) < (date, session.id.uuidString) }) ?? true {
            latestAccepted = (date, session.id)
            let defaults = UserDefaults.standard
            if session.trace?.generation.isValid == true {
                defaults.set(session.id.uuidString, forKey: Self.acceptedTraceKey)
            } else if defaults.object(forKey: Self.acceptedTraceKey) != nil {
                defaults.removeObject(forKey: Self.acceptedTraceKey)
            }
        }
        guard !Task.isCancelled,
              let trace = session.trace, let store = traceStore, let completed = heard.completedAt,
              let queueStarted, let queueEnded,
              let make = trace.take(
                  historyID: historyID, engine: heard.engine, model: heard.model, locale: heard.locale, text: heard.text,
                  released: released, tailEnded: tailEnded, heard: completed, queueStarted: queueStarted,
                  queueEnded: queueEnded, ready: ready
              )
        else { return }
        if !store.save(generation: trace.generation, make: make, completion: traceCompletion(trace.generation)) {
            traceUI.problem = DictationTraceStore.SaveError.busy.message
        }
    }

    private func cancelProcessing(reason: String) {
        guard isProcessing else { return }
        jobs.values.forEach { $0.cancel() }
        if session == nil { pill.hide() }
        Self.logger.info("Dictation cancelled while processing: \(reason, privacy: .public)")
    }

    private func cancelSession() {
        guard let session else {
            if isProcessing { cancelProcessing(reason: "Esc") } else { pill.hide() }
            return
        }
        self.session = nil
        levelTimer?.invalidate()
        levelTimer = nil
        microphone.endCapture(id: session.id)
        session.transcription.cancel()
        if isProcessing {
            pill.model.phase = .thinking
        } else {
            pill.hide()
        }
        updateMicrophone()
    }

    private func startLevelTimer() {
        levelTimer?.invalidate()
        let microphone = microphone
        levelTimer = Timer.scheduledTimer(withTimeInterval: 1.0 / 30.0, repeats: true) { [weak self] _ in
            let bands = microphone.bands
            MainActor.assumeIsolated { self?.pill.model.push(bands: bands) }
        }
    }
    private func askForPermissions() {
        monitor?.reset()
        Task {
            if await DictationPermissions.requestAll() {
                return
            }
            onProblem?("Dictation needs the Microphone and Speech Recognition permissions. Turn them on in System Settings > Privacy & Security.")
        }
    }
}

extension TextInserter {
    static var hasAccessibility: Bool { AXIsProcessTrusted() }

    static func requestAccessibility() {
        let options = ["AXTrustedCheckOptionPrompt": true] as CFDictionary
        _ = AXIsProcessTrustedWithOptions(options)
    }
}
