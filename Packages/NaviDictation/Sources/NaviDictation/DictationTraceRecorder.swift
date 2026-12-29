@preconcurrency import AVFoundation
import Foundation
import Synchronization

final class DictationTraceGeneration: @unchecked Sendable {
    private let lock = NSLock()
    private let valid = Atomic(true)

    var isValid: Bool { valid.load(ordering: .acquiring) }
    func invalidate() { lock.withLock { valid.store(false, ordering: .releasing) } }
    func publish(_ body: () throws -> Void) throws {
        try lock.withLock {
            guard isValid else { throw CancellationError() }
            try body()
        }
    }
}

struct TraceSentence: Sendable {
    let passID: Int
    let index: Int
    let selection: DictationTrace.Selection
}

final class DictationTraceRecorder: @unchecked Sendable {
    struct Recording: Sendable {
        let trace: DictationTrace
        let chunks: [AudioChunk]
    }

    private struct State {
        var chunks: [AudioChunk] = []
        var inputBytes = 0
        var textBytes = 0
        var nextID = 0
        var recognition: [Int: TraceRecognition] = [:]
        var vocabulary: [DictationTrace.Vocabulary] = []
        var passes: [DictationTrace.Pass] = []
        var segments: [DictationTrace.Segment] = []
        var reusedPassID: Int?
        var postModel = ""
        var overflow = false
        var finished = false

        mutating func discard(overflow: Bool) {
            self = State(overflow: overflow, finished: true)
        }
    }

    let id: UUID
    let capturedAt: Date
    let generation: DictationTraceGeneration
    private let pressed: ContinuousClock.Instant
    private let sourceApp: DictationTrace.SourceApp
    private let formatting: DictationFormatting
    private let lock = NSLock()
    private var state = State()
    private var audioDrain: DispatchGroup?
    private let audioLimit: Int
    private let passLimit: Int

    init(
        id: UUID, pressed: ContinuousClock.Instant, capturedAt: Date, generation: DictationTraceGeneration,
        sourceApp: DictationTrace.SourceApp, formatting: DictationFormatting,
        audioLimit: Int = 64 * 1024 * 1024, passLimit: Int = 512
    ) {
        self.id = id
        self.pressed = pressed
        self.capturedAt = capturedAt
        self.generation = generation
        self.sourceApp = sourceApp
        self.formatting = formatting
        self.audioLimit = audioLimit
        self.passLimit = passLimit
    }

    private func collect<T>(_ body: (inout State) -> T) -> T? {
        guard generation.isValid else { return nil }
        return lock.withLock {
            guard !state.finished else { return nil }
            return body(&state)
        }
    }

    func observeAudio() -> AudioObserver {
        let drained = DispatchGroup()
        drained.enter()
        lock.withLock { audioDrain = drained }
        return AudioObserver(append: { [self] in append($0) }, finish: { drained.leave() })
    }

    func append(_ chunk: AudioChunk) {
        let format = chunk.buffer.format
        let lanes = format.isInterleaved ? 1 : Int(format.channelCount)
        let bytes = Int(chunk.buffer.frameCapacity) * Int(format.streamDescription.pointee.mBytesPerFrame) * lanes
        _ = collect { state in
            guard bytes <= audioLimit - state.inputBytes else {
                state.discard(overflow: true)
                return
            }
            state.inputBytes += bytes
            state.chunks.append(chunk)
        }
    }

    func beginPass() -> Int? {
        collect { state -> Int? in
            guard state.nextID < passLimit else {
                state.discard(overflow: true)
                return nil
            }
            defer { state.nextID += 1 }
            return state.nextID
        } ?? nil
    }

    func sink(for passID: Int?) -> (@Sendable (TraceRecognition) -> Void)? {
        guard let passID else { return nil }
        return { [self] recognition in
            guard generation.isValid else { return }
            let bytes = recognition.raw.utf8.count + recognition.text.utf8.count
                + recognition.tokens.reduce(0) { $0 + $1.text.utf8.count + 32 }
                + (recognition.terms ?? []).reduce(0) { total, term in
                    total + term.text.utf8.count + term.soundsLike.reduce(0) { $0 + $1.utf8.count + 4 }
                }
            _ = collect { state in
                guard Self.reserve(bytes, in: &state) else { return }
                state.recognition[passID] = recognition
            }
        }
    }

    func finishPass(
        _ id: Int, trigger: DictationTrace.Trigger, range: Range<Int>, started: ContinuousClock.Instant,
        ended: ContinuousClock.Instant = .now,
        status: DictationTrace.Status, cut: Int? = nil, committed: Int = 0, repaired: [String] = []
    ) {
        guard generation.isValid else { return }
        let recognition = lock.withLock { state.recognition.removeValue(forKey: id) }
        let duration = Self.elapsed(from: started, to: ended)
        let terms = recognition?.terms?.map {
            DictationTrace.Term(text: $0.text, soundsLike: $0.soundsLike, learned: $0.isLearned)
        }
        let length = Double(range.count)
        let tokens = (recognition?.tokens ?? []).compactMap { token -> DictationTrace.Token? in
            let start = token.start * 16_000
            let end = token.end * 16_000
            guard start.isFinite, end.isFinite, start >= 0, end >= start, start < length else { return nil }
            return .init(
                text: token.text, startSample: range.lowerBound + Int(start.rounded(.down)),
                endSample: range.lowerBound + Int(min(end.rounded(.up), length))
            )
        }
        let repairedBytes = repaired.reduce(0) { $0 + $1.utf8.count + 8 }
        _ = collect { state in
            guard Self.reserve(repairedBytes, in: &state) else { return }
            let vocabularyID = terms.map { terms in
                if let match = state.vocabulary.first(where: { $0.terms == terms }) { return match.id }
                let id = state.vocabulary.count
                state.vocabulary.append(.init(id: id, terms: terms))
                return id
            }
            state.passes.append(.init(
                id: id, trigger: trigger, startSample: range.lowerBound, endSample: range.upperBound,
                startedMs: milliseconds(started), durationMs: duration,
                status: status, cutAfterSample: cut, committedCount: committed, vocabularyID: vocabularyID,
                vocabularyResult: recognition?.result ?? .skipped, rawASR: recognition?.raw,
                postVocab: recognition?.text, postVocabSeam: repaired, tokens: tokens
            ))
        }
    }

    func select(_ selections: [TraceSentence], decisions: [SentenceDecision], joined: String, reused: Int?) {
        guard generation.isValid, lock.withLock({ !state.finished }) else { return }
        let segments = zip(selections, decisions).map { selection, decision in
            DictationTrace.Segment(
                passID: selection.passID, sentenceIndex: selection.index, selectedBy: selection.selection,
                postVocabSeam: decision.input, postRules: decision.rules, modelCandidate: decision.candidate,
                modelDecision: decision.outcome, unsaidWords: decision.unsaidWords,
                postModel: decision.output, cleanupDurationMs: decision.durationMs
            )
        }
        var bytes = joined.utf8.count
        for segment in segments {
            bytes += segment.postVocabSeam.utf8.count + segment.postRules.utf8.count
            bytes += (segment.modelCandidate?.utf8.count ?? 0) + segment.postModel.utf8.count
            bytes += segment.unsaidWords.reduce(96) { $0 + $1.utf8.count }
        }
        _ = collect { state in
            guard Self.reserve(bytes, in: &state) else { return }
            state.segments = segments
            state.postModel = joined
            state.reusedPassID = reused
        }
    }

    private static func reserve(_ bytes: Int, in state: inout State) -> Bool {
        guard bytes <= 2 * 1024 * 1024 - state.textBytes else {
            state.discard(overflow: true)
            return false
        }
        state.textBytes += bytes
        return true
    }

    func take(
        historyID: UUID, engine: String, model: String?, locale: String?, text: String,
        released: ContinuousClock.Instant, tailEnded: ContinuousClock.Instant, heard: ContinuousClock.Instant,
        queueStarted: ContinuousClock.Instant, queueEnded: ContinuousClock.Instant, ready: ContinuousClock.Instant
    ) -> (@Sendable () throws -> Recording)? {
        guard !Task.isCancelled, !text.isEmpty, generation.isValid else { return nil }
        let release = milliseconds(released)
        let textReady = milliseconds(ready)
        let timing = DictationTrace.Timing(
            releaseMs: release, tailEndMs: milliseconds(tailEnded), heardMs: milliseconds(heard),
            textReadyMs: textReady, releaseToTextMs: textReady - release,
            queueDurationMs: Self.elapsed(from: queueStarted, to: queueEnded)
        )
        return { [self] in
            lock.withLock { audioDrain }?.wait()
            guard generation.isValid else { throw CancellationError() }
            let snapshot = lock.withLock {
                let snapshot = state
                state.discard(overflow: state.overflow)
                return snapshot
            }
            guard !snapshot.overflow, !snapshot.finished else { throw DictationTraceStore.SaveError.oversize }
            let bundle = Bundle.main
            let passes = snapshot.passes.sorted { $0.id < $1.id }
            let trace = DictationTrace(
                schemaVersion: 1, captureID: id, historyItemID: historyID,
                capturedAt: DictationTrace.timestamp(capturedAt), platform: .macos,
                appVersion: bundle.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "",
                build: bundle.object(forInfoDictionaryKey: "CFBundleVersion") as? String ?? "",
                osVersion: ProcessInfo.processInfo.operatingSystemVersionString,
                sourceApp: sourceApp, engine: engine, modelVersion: model, locale: locale,
                audio: .init(sampleRateHz: 16_000, channels: 1, sampleCount: 0),
                formatting: .init(
                    numbers: formatting.numbers, lists: formatting.lists,
                    punctuation: formatting.punctuation, protectedTerms: formatting.protectedTerms
                ),
                vocabulary: snapshot.vocabulary, timing: timing, passes: passes, segments: snapshot.segments,
                reusedPassID: snapshot.reusedPassID, rawASR: Self.selectedRaw(passes, segments: snapshot.segments),
                postVocabSeam: Sentences.join(snapshot.segments.map(\.postVocabSeam)),
                postRules: Sentences.join(snapshot.segments.map(\.postRules)), postModel: snapshot.postModel,
                finalOutput: text, flagged: false, flagNote: nil
            )
            return Recording(trace: trace, chunks: snapshot.chunks)
        }
    }

    static func selectedRaw(_ passes: [DictationTrace.Pass], segments: [DictationTrace.Segment]) -> String? {
        var index = 0
        var end = 0
        var raw: [String] = []
        while index < segments.count {
            let id = segments[index].passID
            guard passes.indices.contains(id) else { return nil }
            let pass = passes[id]
            guard let text = pass.rawASR, pass.startSample >= end else { return nil }
            for sentenceIndex in pass.postVocabSeam.indices {
                guard index < segments.count, segments[index].passID == id,
                      segments[index].sentenceIndex == sentenceIndex else { return nil }
                index += 1
            }
            guard !pass.postVocabSeam.isEmpty else { return nil }
            end = pass.endSample
            raw.append(text)
        }
        return raw.count == 1 ? raw[0] : (raw.isEmpty ? nil : Sentences.join(raw))
    }

    private func milliseconds(_ instant: ContinuousClock.Instant) -> Double { Self.elapsed(from: pressed, to: instant) }

    static func elapsed(from start: ContinuousClock.Instant, to end: ContinuousClock.Instant) -> Double {
        let parts = (end - start).components
        return Double(parts.seconds) * 1000 + Double(parts.attoseconds) / 1e15
    }
}
