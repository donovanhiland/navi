@preconcurrency import AVFoundation
import Foundation
import os

final class LiveDictation: Sendable {
    static let passInterval: Double = 1.0
    static let minimumPassAudio: Double = 2.0

    private static let logger = Logger(subsystem: "com.donovanhiland.navi", category: "Dictation")
    private static let sampleRate = 16_000.0

    private struct State: @unchecked Sendable {
        var buffers: [AVAudioPCMBuffer] = []
        var seconds: Double = 0
        var finished: [String] = []
        var cut = 0
    }

    private let state = OSAllocatedUnfairLock(initialState: State())
    private let cleaner = SentenceCleaner()

    func transcribe(audio: AsyncStream<AudioChunk>) async throws -> String {
        let passes = Task.detached(priority: .userInitiated) { [self] in await runPasses() }
        defer { passes.cancel() }
        for await chunk in audio {
            let buffer = chunk.buffer
            state.withLockUnchecked {
                $0.buffers.append(buffer)
                $0.seconds += Double(buffer.frameLength) / buffer.format.sampleRate
            }
        }
        passes.cancel()
        try Task.checkCancellation()
        let released = ContinuousClock.now

        let (buffers, finished, cut) = state.withLockUnchecked { ($0.buffers, $0.finished, $0.cut) }
        let samples = try ParakeetEngine.samples(of: buffers)
        guard samples.count > 1600 else { return "" }
        var sentences = finished
        if samples.count - cut > 1600 {
            let rest = try await ParakeetModel.shared.transcribe(Array(samples[min(cut, samples.count)...]))
            sentences += Sentences.split(rest)
        }
        let heard = ContinuousClock.now
        let text = await cleaner.clean(sentences)
        Self.logger.info(
            "Live: \(finished.count) of \(sentences.count) sentences done before the release; speech \((heard - released).milliseconds) ms, cleanup \((ContinuousClock.now - heard).milliseconds) ms"
        )
        return text
    }

    private func runPasses() async {
        var lastPass: Double = 0
        while !Task.isCancelled {
            try? await Task.sleep(for: .milliseconds(250))
            let (buffers, seconds, cut) = state.withLockUnchecked { ($0.buffers, $0.seconds, $0.cut) }
            guard seconds - lastPass >= Self.passInterval,
                  seconds - Double(cut) / Self.sampleRate >= Self.minimumPassAudio
            else { continue }
            lastPass = seconds
            do {
                let samples = try ParakeetEngine.samples(of: buffers)
                guard cut < samples.count else { continue }
                let (text, tokens) = try await ParakeetModel.shared.transcribeWithTimes(Array(samples[cut...]))
                guard !Task.isCancelled, let done = Sentences.finished(text: text, tokens: tokens) else { continue }
                let newCut = cut + Int(done.cut * Self.sampleRate)
                state.withLockUnchecked {
                    guard $0.cut == cut else { return }
                    $0.finished += done.sentences
                    $0.cut = newCut
                }
                for sentence in done.sentences { await cleaner.prepare(sentence) }
            } catch {
                Self.logger.error("Live pass failed: \(error.localizedDescription, privacy: .public)")
            }
        }
    }
}

actor SentenceCleaner {
    private let cleaner: TextCleaner
    private var results: [String: Task<String, Never>] = [:]

    init(cleaner: TextCleaner = TextCleaner()) {
        self.cleaner = cleaner
    }

    func prepare(_ sentence: String) {
        guard results[sentence] == nil else { return }
        let cleaner = cleaner
        results[sentence] = Task { await cleaner.cleanSentence(sentence) }
    }

    func clean(_ sentences: [String]) async -> String {
        for sentence in sentences { prepare(sentence) }
        var cleaned: [String] = []
        for sentence in sentences {
            guard let task = results[sentence] else { continue }
            cleaned.append(await task.value)
        }
        return Sentences.join(cleaned)
    }
}

extension Duration {
    var milliseconds: Int { Int(components.seconds * 1000 + components.attoseconds / 1_000_000_000_000_000) }
}
