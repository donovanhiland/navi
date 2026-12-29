@preconcurrency import AVFoundation
import Foundation
import os

final class LiveDictation: Sendable {
    static let passInterval: Double = 1.0
    static let minimumPassAudio: Double = 2.0
    static let quietForPass: Double = 0.3

    private static let logger = Logger(subsystem: "com.donovanhiland.navi", category: "Dictation")
    static let sampleRate = 16_000.0

    private struct State: @unchecked Sendable {
        var buffers: [AVAudioPCMBuffer] = []
        var seconds: Double = 0
        var lastSound: Double = 0
        var finished: [String] = []
        var cut = 0
        var rest: (sentences: [String], end: Double, passID: Int?, prefixCount: Int)?
        var selected: [TraceSentence] = []
    }

    private let state = OSAllocatedUnfairLock(initialState: State())
    private let reel = SampleReel()
    private let cleaner: SentenceCleaner
    private let onPartial: PartialHandler?
    private let trace: DictationTraceRecorder?
    typealias Recognition = @Sendable (
        [Float], (@Sendable (TraceRecognition) -> Void)?
    ) async throws -> (text: String, tokens: [Sentences.Token])
    private let recognize: Recognition?

    init(
        onPartial: PartialHandler? = nil, formatting: DictationFormatting = .all,
        trace: DictationTraceRecorder? = nil, model: TextCleaner.CleanupModel? = nil, recognize: Recognition? = nil
    ) {
        cleaner = SentenceCleaner(cleaner: TextCleaner(formatting: formatting), timed: trace != nil, model: model)
        self.onPartial = onPartial
        self.trace = trace
        self.recognize = recognize
    }

    func transcribe(audio: AsyncStream<AudioChunk>) async throws -> String {
        let passes = Task.detached(priority: .userInitiated) { [self] in await runPasses() }
        defer { passes.cancel() }
        let preview = onPartial.map { onPartial in
            Task.detached(priority: .userInitiated) { [state, reel] in
                await ParakeetEngine.runPreviews(
                    of: { state.withLockUnchecked { $0.buffers } }, reel: reel, onPartial: onPartial
                )
            }
        }
        defer { preview?.cancel() }
        for await chunk in audio {
            trace?.append(chunk)
            let buffer = chunk.buffer
            let loud = Microphone.loudness(of: buffer) >= Microphone.soundLevel
            state.withLockUnchecked {
                $0.buffers.append(buffer)
                $0.seconds += Double(buffer.frameLength) / buffer.format.sampleRate
                if loud { $0.lastSound = $0.seconds }
            }
        }
        let released = ContinuousClock.now
        preview?.cancel()
        passes.cancel()
        await passes.value
        try Task.checkCancellation()

        let snapshot = state.withLockUnchecked { $0 }
        var sentences = snapshot.finished
        var reused = false
        var reusedPassID: Int?
        var selected = snapshot.selected
        if let rest = snapshot.rest, snapshot.lastSound <= rest.end {
            sentences += rest.sentences
            reused = true
            if let id = rest.passID {
                reusedPassID = id
                selected += rest.sentences.indices.map {
                    TraceSentence(passID: id, index: rest.prefixCount + $0, selection: .reused)
                }
            }
        } else {
            let samples = try reel.samples(of: snapshot.buffers)
            guard samples.count > 1600 else { return "" }
            if samples.count - snapshot.cut > 1600 {
                let tail = Array(samples[min(snapshot.cut, samples.count)...])
                let start = ContinuousClock.now
                let id = trace?.beginPass()
                let range = snapshot.cut..<samples.count
                do {
                    let sink = trace?.sink(for: id)
                    let text: String
                    if let recognize { text = try await recognize(tail, sink).text }
                    else { text = try await ParakeetModel.shared.transcribe(tail, record: sink) }
                    let repaired = Sentences.split(ParakeetEngine.repairingSeams(text, samples: tail.count))
                    sentences += repaired
                    if let id {
                        trace?.finishPass(id, trigger: .tail, range: range, started: start, status: .applied, repaired: repaired)
                        selected += repaired.indices.map { TraceSentence(passID: id, index: $0, selection: .tail) }
                    }
                } catch {
                    if let id { trace?.finishPass(id, trigger: .tail, range: range, started: start, status: .failed) }
                    throw error
                }
            }
        }
        let heard = ContinuousClock.now
        let text: String
        if let trace {
            let (decisions, joined, formatted) = await cleaner.decisions(for: sentences)
            trace.select(selected, decisions: decisions, joined: joined, reused: reusedPassID)
            text = formatted
        } else {
            text = await cleaner.clean(sentences)
        }
        let message = "Live: \(snapshot.finished.count) of \(sentences.count) sentences done before the release\(reused ? ", last pass reused" : ""); speech \((heard - released).milliseconds) ms, cleanup \((ContinuousClock.now - heard).milliseconds) ms"
        Self.logger.info("\(message, privacy: .public)")
        return text
    }

    private func runPasses() async {
        var lastPass: Double = 0
        var lastPassSound: Double = -1
        var cleanedThrough: Double = -1
        while !Task.isCancelled {
            try? await Task.sleep(for: .milliseconds(100))
            let snapshot = state.withLockUnchecked { $0 }
            let afterCut = snapshot.seconds - Double(snapshot.cut) / Self.sampleRate
            let onTimer = snapshot.seconds - lastPass >= Self.passInterval && afterCut >= Self.minimumPassAudio
            let wentQuiet = snapshot.seconds - snapshot.lastSound >= Self.quietForPass
                && snapshot.lastSound > lastPassSound && snapshot.lastSound > 0
            guard onTimer || wentQuiet else {
                if let rest = snapshot.rest, rest.end > cleanedThrough, snapshot.lastSound <= rest.end,
                   snapshot.seconds - snapshot.lastSound >= Self.quietForPass {
                    cleanedThrough = rest.end
                    for sentence in rest.sentences {
                        guard !Task.isCancelled else { return }
                        await cleaner.prepare(sentence)
                    }
                }
                continue
            }
            lastPass = snapshot.seconds
            lastPassSound = snapshot.lastSound
            do {
                try await pass(over: snapshot.buffers, seconds: snapshot.seconds, cut: snapshot.cut, endsQuiet: wentQuiet)
            } catch {
                Self.logger.error("Live pass failed: \(error.localizedDescription, privacy: .public)")
            }
        }
    }

    private func pass(over buffers: [AVAudioPCMBuffer], seconds: Double, cut: Int, endsQuiet: Bool) async throws {
        let start = ContinuousClock.now
        let samples = try reel.samples(of: buffers)
        guard samples.count - cut > 1600 else { return }
        let id = trace?.beginPass()
        let trigger: DictationTrace.Trigger = endsQuiet ? .quiet : .timer
        let result: (text: String, tokens: [Sentences.Token])
        do {
            let tail = Array(samples[cut...])
            let sink = trace?.sink(for: id)
            if let recognize { result = try await recognize(tail, sink) }
            else { result = try await ParakeetModel.shared.transcribeWithTimes(tail, record: sink) }
        } catch {
            if let id {
                trace?.finishPass(id, trigger: trigger, range: cut..<samples.count, started: start, status: .failed)
            }
            throw error
        }
        let (text, tokens) = result
        let repair = { ParakeetEngine.repairingSeams($0, samples: samples.count - cut) }
        let all = Sentences.split(text).map(repair)
        let done = Self.finishedSentences(in: samples, after: cut, text: text, tokens: tokens)
            .map { (sentences: $0.sentences.map(repair), cut: $0.cut) }
        let rest = Array(all.dropFirst(done?.sentences.count ?? 0))
        let applied = state.withLockUnchecked { state -> Bool in
            guard state.cut == cut else { return false }
            if let done {
                state.finished += done.sentences
                state.cut = done.cut
                if let id {
                    state.selected += done.sentences.indices.map {
                        TraceSentence(passID: id, index: $0, selection: .committed)
                    }
                }
            }
            state.rest = (rest, seconds, id, done?.sentences.count ?? 0)
            return true
        }
        if let id {
            trace?.finishPass(
                id, trigger: trigger, range: cut..<samples.count, started: start, status: applied ? .applied : .stale,
                cut: applied ? done?.cut : nil, committed: applied ? done?.sentences.count ?? 0 : 0, repaired: all
            )
        }
        Self.logger.debug(
            "Pass at \(seconds, format: .fixed(precision: 1)) s\(endsQuiet ? " (quiet)" : ""), \((ContinuousClock.now - start).milliseconds) ms: \(all.count) sentences, \(done?.sentences.count ?? 0) done"
        )
        guard applied else { return }
        for sentence in endsQuiet ? all : all.dropLast() { await cleaner.prepare(sentence) }
    }
}

extension LiveDictation {
    static let pauseLevel: Float = 0.12

    static func finishedSentences(
        in samples: [Float], after cut: Int, text: String, tokens: [Sentences.Token]
    ) -> (sentences: [String], cut: Int)? {
        guard let spans = Sentences.endSpans(text: text, tokens: tokens), !spans.isEmpty else { return nil }
        let tail = samples[cut...]
        let speech = Pauses.speechLevel(tail)
        guard speech > 0 else { return nil }
        for index in spans.indices.reversed() {
            let span = spans[index]
            let range = cut + Int(span.lowerBound * sampleRate) ..< cut + Int(span.upperBound * sampleRate)
            guard let pause = Pauses.quietest(in: tail, range: range), pause.level <= speech * pauseLevel else { continue }
            return (Array(Sentences.split(text).prefix(index + 1)), pause.middle)
        }
        return nil
    }
}

actor SentenceCleaner {
    private let cleaner: TextCleaner
    private let timed: Bool
    private let model: TextCleaner.CleanupModel?
    private var results: [String: Task<SentenceDecision, Never>] = [:]

    init(cleaner: TextCleaner = TextCleaner(), timed: Bool = false, model: TextCleaner.CleanupModel? = nil) {
        self.cleaner = cleaner
        self.timed = timed
        self.model = model
    }

    func prepare(_ sentence: String) {
        guard results[sentence] == nil else { return }
        let (cleaner, timed, model) = (cleaner, timed, model)
        results[sentence] = Task { await cleaner.decide(sentence, timed: timed, model: model) }
    }

    func clean(_ sentences: [String]) async -> String {
        await decisions(for: sentences).formatted
    }

    func decisions(for sentences: [String]) async -> ([SentenceDecision], joined: String, formatted: String) {
        for sentence in sentences { prepare(sentence) }
        var cleaned: [SentenceDecision] = []
        for sentence in sentences {
            guard let task = results[sentence] else { continue }
            cleaned.append(await task.value)
        }
        let joined = Sentences.join(cleaned.map(\.output))
        return (cleaned, joined, DictationFormatter.format(joined, with: cleaner.formatting))
    }
}
