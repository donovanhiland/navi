@preconcurrency import AVFoundation
import Foundation
import Testing
@testable import NaviDictation

@Suite struct TracePipelineTests {
    private enum TestError: Error { case recognition }

    private func recorder(
        pressed: ContinuousClock.Instant = .now, generation: DictationTraceGeneration = .init(),
        audioLimit: Int = 64 * 1024 * 1024, passLimit: Int = 512
    ) -> DictationTraceRecorder {
        DictationTraceRecorder(
            id: UUID(), pressed: pressed, capturedAt: .now, generation: generation,
            sourceApp: .init(name: nil, bundleID: nil), formatting: .all, audioLimit: audioLimit, passLimit: passLimit
        )
    }

    private func chunk(frames: AVAudioFrameCount, amplitude: Float) throws -> AudioChunk {
        let format = try #require(AVAudioFormat(standardFormatWithSampleRate: 16_000, channels: 1))
        let buffer = try #require(AVAudioPCMBuffer(pcmFormat: format, frameCapacity: frames))
        buffer.frameLength = frames
        let samples = try #require(buffer.floatChannelData?[0])
        for index in 0..<Int(frames) { samples[index] = amplitude }
        return AudioChunk(buffer: buffer)
    }

    private func finish(_ recorder: DictationTraceRecorder, text: String) -> (@Sendable () throws -> DictationTraceRecorder.Recording)? {
        let now = ContinuousClock.now
        return recorder.take(
            historyID: UUID(), engine: "Test", model: nil, locale: nil, text: text,
            released: now, tailEnded: now, heard: now, queueStarted: now, queueEnded: now, ready: now
        )
    }

    private actor Recognitions {
        private var count = 0

        func next() -> Int {
            defer { count += 1 }
            return count
        }
    }

    private func transcribe(
        reuse: Bool, trace: DictationTraceRecorder?, firstPassFails: Bool = false
    ) async throws -> String {
        let (stream, audio) = AsyncStream<AudioChunk>.makeStream()
        let (attempts, attempt) = AsyncStream<Void>.makeStream()
        let count = Recognitions()
        let live = LiveDictation(trace: trace) { _, sink in
            let pass = await count.next()
            if pass == 0 { attempt.yield(()) }
            if pass == 0, firstPassFails { throw TestError.recognition }
            let text = pass == 0 ? "Check the map. Check the map." : "Open the trail map."
            sink?(.init(raw: text, text: text, tokens: [], terms: nil, result: .skipped))
            return (text, [])
        }
        let job = Task { try await live.transcribe(audio: stream) }
        defer {
            audio.finish()
            attempt.finish()
            job.cancel()
        }
        audio.yield(try chunk(frames: 28_800, amplitude: 0.4))
        audio.yield(try chunk(frames: 8_000, amplitude: 0))
        let deadline = Task {
            try? await Task.sleep(for: .seconds(3))
            attempt.finish()
        }
        defer { deadline.cancel() }
        var received = attempts.makeAsyncIterator()
        let first: Void? = await received.next()
        try #require(first != nil)
        if !reuse { audio.yield(try chunk(frames: 8_000, amplitude: 0.4)) }
        audio.finish()
        return try await job.value
    }

    @Test(arguments: [true, false])
    func tracedAndUntracedLivePathsProduceIdenticalOutput(_ reuse: Bool) async throws {
        let trace = recorder()
        let actual = try await transcribe(reuse: reuse, trace: trace)
        let off = try await transcribe(reuse: reuse, trace: nil)
        #expect(actual == off)
        let make = try #require(finish(trace, text: actual))
        let recording = try make()
        #expect(recording.chunks.count == (reuse ? 2 : 3))
        #expect(recording.trace.passes.map(\.trigger) == (reuse ? [.quiet] : [.quiet, .tail]))
        #expect(recording.trace.reusedPassID == (reuse ? 0 : nil))
        #expect(recording.trace.segments.map(\.selectedBy) == (reuse ? [.reused, .reused] : [.tail]))
        #expect(recording.trace.segments.map(\.sentenceIndex) == (reuse ? [0, 1] : [0]))
        #expect(recording.trace.finalOutput == actual)
        let samples = try SampleReel().samples(of: recording.chunks.map(\.buffer))
        try recording.trace.replacingWholeRange(samples.count).validate()
    }

    @Test func aFailedLivePassIsKeptWhenTheFinalTailSucceeds() async throws {
        let trace = recorder()
        let text = try await transcribe(reuse: false, trace: trace, firstPassFails: true)
        let make = try #require(finish(trace, text: text))
        let recording = try make()
        #expect(recording.trace.passes.map(\.status) == [.failed, .applied])
        let failed = try #require(recording.trace.passes.first)
        #expect(failed.rawASR == nil)
        #expect(failed.tokens.isEmpty)
        #expect(failed.postVocabSeam.isEmpty)
        #expect(recording.trace.rawASR == "Open the trail map.")
    }

    @Test func appleWholePassUsesIdentityStagesAndRetainsLateAudio() async throws {
        let trace = recorder()
        let input = trace.observeAudio()
        let raw = "Check the map."
        let pass = try #require(trace.beginPass())
        let began = ContinuousClock.now
        let output = await TextCleaner().clean(raw) { sentences, decisions, joined in
            trace.sink(for: pass)?(.init(raw: raw, text: raw, tokens: [], terms: nil, result: .skipped))
            trace.finishPass(pass, trigger: .whole, range: 0..<0, started: began, status: .applied, repaired: sentences)
            trace.select(
                sentences.indices.map { .init(passID: pass, index: $0, selection: .whole) },
                decisions: decisions, joined: joined, reused: nil
            )
        }
        let make = try #require(finish(trace, text: output))
        input.append(try chunk(frames: 1_600, amplitude: 0.4))
        input.finish()
        let recording = try make()
        let finalized = recording.trace.replacingWholeRange(1_600)
        try finalized.validate()
        #expect(finalized.rawASR == raw)
        #expect(finalized.passes.first?.postVocab == raw)
        #expect(finalized.passes.first?.tokens == [])
        #expect(finalized.segments.first?.selectedBy == .whole)
        #expect(recording.chunks.count == 1)
    }

    @Test func memoryOverflowInvalidationAndOverlappingCapturesAreIndependent() throws {
        let generation = DictationTraceGeneration()
        let first = recorder(generation: generation, audioLimit: 8)
        let second = recorder(generation: generation, passLimit: 1)
        let third = recorder(generation: generation)
        first.append(try chunk(frames: 64, amplitude: 0))
        #expect(first.beginPass() == nil)
        #expect(second.beginPass() == 0)
        #expect(second.beginPass() == nil)
        #expect(third.beginPass() == 0)
        #expect(finish(third, text: "") == nil)
        let firstMake = try #require(finish(first, text: "First"))
        let secondMake = try #require(finish(second, text: "Second"))
        #expect(throws: DictationTraceStore.SaveError.oversize) { try firstMake() }
        #expect(throws: DictationTraceStore.SaveError.oversize) { try secondMake() }
        generation.invalidate()
        #expect(third.beginPass() == nil)
        #expect(finish(third, text: "Third") == nil)
    }

    private func model(candidate: String) -> TextCleaner.CleanupModel {
        .init(isReady: { true }, polish: { _ in candidate })
    }

    @Test func cleanupRecordsEachActualDecision() async {
        let cleaner = TextCleaner(modelTimeout: .milliseconds(20))
        let needsModel = "I kind of like the map."
        #expect(await cleaner.decide("").outcome == .emptyInput)
        #expect(await cleaner.decide("Open the trail map.").outcome == .rulesOnly)
        #expect(await cleaner.decide(needsModel, model: .init(isReady: { false }, polish: { $0 })).outcome == .unavailable)
        #expect(await cleaner.decide(needsModel, model: .init(isReady: { true }, polish: { _ in
            throw TestError.recognition
        })).outcome == .error)
        #expect(await cleaner.decide(needsModel, model: .init(isReady: { true }, polish: { text in
            try await Task.sleep(for: .seconds(1))
            return text
        })).outcome == .timeout)
        #expect(await cleaner.decide(needsModel, model: model(candidate: "")).outcome == .emptyCandidate)
        #expect(await cleaner.decide(needsModel, model: model(candidate: "Map.")).outcome == .lengthRatio)
        let rewritten = await cleaner.decide(needsModel, model: model(candidate: "I kind of like the dog."))
        #expect(rewritten.outcome == .unsaidWords)
        #expect(rewritten.unsaidWords == ["dog"])
        #expect(rewritten.output == rewritten.rules)
        let accepted = await cleaner.decide(needsModel, timed: true, model: model(candidate: "I like the map."))
        #expect(accepted.outcome == .accepted)
        #expect(accepted.durationMs != nil)
        #expect(accepted.output == "I like the map.")
    }

    @Test func speculativeCleanupCachesIdenticalSentencesButReturnsEverySelectedOccurrence() async {
        let calls = Recognitions()
        let cleaner = SentenceCleaner(timed: true, model: .init(isReady: { true }, polish: { sentence in
            _ = await calls.next()
            return sentence
        }))
        let sentence = "I kind of like the map."
        await cleaner.prepare(sentence)
        let (decisions, _, _) = await cleaner.decisions(for: [sentence, sentence])
        #expect(await calls.next() == 1)
        #expect(decisions.count == 2)
        #expect(decisions.map(\.input) == [sentence, sentence])
        #expect(decisions[0].durationMs == decisions[1].durationMs)
    }
}
