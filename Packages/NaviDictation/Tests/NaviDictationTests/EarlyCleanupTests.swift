@preconcurrency import AVFoundation
import Foundation
import Testing
@testable import NaviDictation

@Suite struct EarlyCleanupTests {
    private static let first = "I kind of like the map."
    private static let last = "I kind of like the trail."

    private actor Calls {
        private(set) var cleaned: [String] = []
        private(set) var passes = 0

        func clean(_ sentence: String) { cleaned.append(sentence) }
        func pass() { passes += 1 }
    }

    private func chunk(seconds: Double, amplitude: Float) throws -> AudioChunk {
        let frames = AVAudioFrameCount(seconds * 16_000)
        let format = try #require(AVAudioFormat(standardFormatWithSampleRate: 16_000, channels: 1))
        let buffer = try #require(AVAudioPCMBuffer(pcmFormat: format, frameCapacity: frames))
        buffer.frameLength = frames
        let samples = try #require(buffer.floatChannelData?[0])
        for index in 0..<Int(frames) { samples[index] = amplitude }
        return AudioChunk(buffer: buffer)
    }

    private func waitUntil(_ limit: Duration = .seconds(3), _ met: () async -> Bool) async -> Bool {
        let end = ContinuousClock.now + limit
        while ContinuousClock.now < end {
            if await met() { return true }
            try? await Task.sleep(for: .milliseconds(10))
        }
        return await met()
    }

    private func dictate(
        then next: [(seconds: Double, amplitude: Float)], waitingFor sentences: [String], settle: Duration = .zero
    ) async throws -> (text: String, early: [String], arrived: Bool, passes: Int) {
        let calls = Calls()
        let (stream, audio) = AsyncStream<AudioChunk>.makeStream()
        let model = TextCleaner.CleanupModel(isReady: { true }, polish: { sentence in
            await calls.clean(sentence)
            return sentence.replacingOccurrences(of: "kind of ", with: "")
        })
        let live = LiveDictation(model: model) { _, _ in
            await calls.pass()
            return ("\(Self.first) \(Self.last)", [])
        }
        let job = Task { try await live.transcribe(audio: stream) }
        defer {
            audio.finish()
            job.cancel()
        }
        audio.yield(try chunk(seconds: 2, amplitude: 0.4))
        audio.yield(try chunk(seconds: 0.1, amplitude: 0))
        try #require(await waitUntil { await calls.cleaned.contains(Self.first) })
        for part in next { audio.yield(try chunk(seconds: part.seconds, amplitude: part.amplitude)) }
        let arrived = await waitUntil { await Set(sentences).isSubset(of: calls.cleaned) }
        try await Task.sleep(for: settle)
        let early = await calls.cleaned
        audio.finish()
        let text = try await job.value
        return (text, early, arrived, await calls.passes)
    }

    @Test func theLastSentenceIsCleanedDuringThePauseAfterATimerPass() async throws {
        let result = try await dictate(then: [(0.4, 0)], waitingFor: [Self.first, Self.last])
        #expect(result.arrived)
        #expect(result.early.sorted() == [Self.first, Self.last])
        #expect(result.passes == 1)
    }

    @Test func cleaningEarlyLeavesTheTextTheSame() async throws {
        let paused = try await dictate(then: [(0.4, 0)], waitingFor: [Self.first, Self.last])
        let released = try await dictate(then: [], waitingFor: [Self.first])
        #expect(paused.early.contains(Self.last))
        #expect(!released.early.contains(Self.last))
        #expect(paused.passes == released.passes)
        #expect(paused.text == released.text)
        #expect(paused.text == "I like the map. I like the trail.")
    }

    @Test func aShortGapWhileTalkingDoesNotSendTheLastSentence() async throws {
        let result = try await dictate(
            then: [(0.1, 0), (0.3, 0.4), (0.2, 0)], waitingFor: [Self.first], settle: .milliseconds(400)
        )
        #expect(result.early == [Self.first])
    }
}
