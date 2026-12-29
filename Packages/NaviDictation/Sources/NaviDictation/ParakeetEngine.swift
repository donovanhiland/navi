// Adapted from Hex, ios/HEXMobile/ParakeetTranscriber.swift
// https://github.com/anomalyco/hex at 53164934130a (2026-11-07)
//
// MIT License. Copyright (c) 2026 Christopher Langton.
// Permission is hereby granted, free of charge, to any person obtaining a copy of this software and
// associated documentation files (the "Software"), to deal in the Software without restriction,
// including without limitation the rights to use, copy, modify, merge, publish, distribute,
// sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions: The above copyright notice and this
// permission notice shall be included in all copies or substantial portions of the Software.
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED.

@preconcurrency import AVFoundation
import FluidAudio
import Foundation
import os

actor ParakeetModel {
    static let shared = ParakeetModel()
    static let version: AsrModelVersion = .v3

    private static let logger = Logger(subsystem: "com.donovanhiland.navi", category: "Parakeet")
    private var manager: AsrManager?
    private var loading: Task<AsrManager, any Error>?
    private var isBusy = false
    private var waiting: [CheckedContinuation<Void, Never>] = []
    private var finalsWaiting = 0
    private static let loads = OSAllocatedUnfairLock(initialState: 0)

    nonisolated static var isLoading: Bool { loads.withLock { $0 > 0 } }

    nonisolated static var isDownloaded: Bool {
        AsrModels.modelsExist(at: AsrModels.defaultCacheDirectory(for: version), version: version)
    }

    var isLoaded: Bool { manager != nil }

    @discardableResult
    func prepare() async throws -> AsrManager {
        if let manager { return manager }
        if let loading { return try await loading.value }
        let task = Task { () throws -> AsrManager in
            Self.loads.withLock { $0 += 1 }
            defer { Self.loads.withLock { $0 -= 1 } }
            let models = try await AsrModels.downloadAndLoad(version: Self.version)
            let manager = AsrManager(config: .default)
            try await manager.loadModels(models)
            return manager
        }
        loading = task
        do {
            let manager = try await task.value
            self.manager = manager
            loading = nil
            Self.logger.info("Parakeet is ready")
            return manager
        } catch {
            loading = nil
            Self.logger.error("Parakeet could not load: \(error.localizedDescription, privacy: .public)")
            throw error
        }
    }

    func transcribe(_ samples: [Float], record: (@Sendable (TraceRecognition) -> Void)? = nil) async throws -> String {
        try await transcribeWithTimes(samples, record: record).text
    }

    func transcribeWithTimes(
        _ samples: [Float], record: (@Sendable (TraceRecognition) -> Void)? = nil
    ) async throws -> (text: String, tokens: [Sentences.Token]) {
        finalsWaiting += 1
        defer { finalsWaiting -= 1 }
        let manager = try await prepare()
        await takeTurn()
        defer { endTurn() }
        try Task.checkCancellation()
        return try await run(Self.padded(samples), on: manager, record: record)
    }

    static func padded(_ samples: [Float]) -> [Float] {
        let minimum = ASRConstants.minimumRequiredSamples(forSampleRate: 16000)
        guard samples.count < minimum else { return samples }
        return samples + Array(repeating: 0, count: minimum - samples.count)
    }

    func preview(_ samples: [Float]) async -> String? {
        guard let manager, !isBusy, finalsWaiting == 0 else { return nil }
        isBusy = true
        defer { endTurn() }
        return try? await run(samples, on: manager, boosts: false).text
    }

    private func run(
        _ samples: [Float], on manager: AsrManager, boosts: Bool = true,
        record: (@Sendable (TraceRecognition) -> Void)? = nil
    ) async throws -> (text: String, tokens: [Sentences.Token]) {
        let layers = await manager.decoderLayerCount
        var state = TdtDecoderState.make(decoderLayers: layers)
        let result = try await manager.transcribe(samples, decoderState: &state)
        let timings = result.tokenTimings ?? []
        let tokens = timings.map {
            Sentences.Token(text: $0.token, start: $0.startTime, end: $0.endTime)
        }
        let boost = boosts
            ? await boosted(result.text, timings: timings, samples: samples)
            : (text: result.text, terms: nil, status: .skipped)
        let text = boost.text.trimmingCharacters(in: .whitespacesAndNewlines)
        record?(.init(raw: result.text, text: text, tokens: tokens, terms: boost.terms, result: boost.status))
        return (text, tokens)
    }

    private var boostTerms: [BoostTerm] = []
    private var booster: VocabularyBooster?
    private var ctcLoading: Task<CtcModels, any Error>?

    var boostedTermCount: Int { booster?.termCount ?? 0 }

    func setVocabulary(_ terms: [BoostTerm]) async {
        guard terms != boostTerms else { return }
        boostTerms = terms
        guard !terms.isEmpty else {
            booster = nil
            Self.logger.info("Vocabulary off: the list is empty")
            return
        }
        do {
            let models = try await ctcModels()
            let next = try await VocabularyBooster(terms: terms, models: models)
            guard terms == boostTerms else { return }
            booster = next
            Self.logger.info("Vocabulary ready: \(next.termCount) of \(terms.count) terms")
        } catch {
            if terms == boostTerms { boostTerms = [] }
            Self.logger.error("Vocabulary could not load: \(error.localizedDescription, privacy: .public)")
        }
    }

    private func ctcModels() async throws -> CtcModels {
        if let ctcLoading { return try await ctcLoading.value }
        let task = Task {
            Self.loads.withLock { $0 += 1 }
            defer { Self.loads.withLock { $0 -= 1 } }
            return try await CtcModels.downloadAndLoad(variant: .ctc110m)
        }
        ctcLoading = task
        do {
            return try await task.value
        } catch {
            ctcLoading = nil
            throw error
        }
    }

    private func boosted(
        _ text: String, timings: [TokenTiming], samples: [Float]
    ) async -> (text: String, terms: [BoostTerm]?, status: DictationTrace.VocabularyResult) {
        guard let booster, !timings.isEmpty else { return (text, booster?.terms, .skipped) }
        let start = ContinuousClock.now
        do {
            let result = try await booster.boost(text, timings: timings, samples: samples)
            if !result.applied.isEmpty || !result.rejected.isEmpty {
                let applied = Self.summary(result.applied)
                let rejected = Self.summary(result.rejected)
                Self.logger.info(
                    "Vocabulary in \((ContinuousClock.now - start).milliseconds) ms: \(result.applied.count) swapped (\(applied, privacy: .private)), \(result.rejected.count) kept as heard (\(rejected, privacy: .private))"
                )
            }
            let status: DictationTrace.VocabularyResult
            if result.skipped { status = .skipped }
            else { status = result.applied.isEmpty ? .unchanged : .applied }
            return (result.text, booster.terms, status)
        } catch {
            Self.logger.error("Vocabulary failed: \(error.localizedDescription, privacy: .public)")
            return (text, booster.terms, .error)
        }
    }

    private static func summary(_ swaps: [VocabularySwap]) -> String {
        swaps.map { "\($0.heard) -> \($0.term)" }.joined(separator: ", ")
    }

    private func takeTurn() async {
        guard isBusy else {
            isBusy = true
            return
        }
        await withCheckedContinuation { waiting.append($0) }
    }

    private func endTurn() {
        if waiting.isEmpty {
            isBusy = false
        } else {
            waiting.removeFirst().resume()
        }
    }
}

private final class BufferStore: @unchecked Sendable {
    private let buffers = OSAllocatedUnfairLock(uncheckedState: [AVAudioPCMBuffer]())

    func append(_ buffer: AVAudioPCMBuffer) {
        buffers.withLock { $0.append(buffer) }
    }

    var all: [AVAudioPCMBuffer] { buffers.withLock { $0 } }
}

struct ParakeetEngine: SpeechEngine {
    func transcribe(audio: AsyncStream<AudioChunk>, onPartial: PartialHandler?, observeAudio: AudioObserver?) async throws -> String {
        let store = BufferStore()
        let reel = SampleReel()
        let preview = onPartial.map { onPartial in
            Task.detached(priority: .userInitiated) { await Self.runPreviews(of: { store.all }, reel: reel, onPartial: onPartial) }
        }
        for await chunk in audio {
            observeAudio?.append(chunk)
            store.append(chunk.buffer)
        }
        observeAudio?.finish()
        preview?.cancel()
        try Task.checkCancellation()
        let samples = try reel.samples(of: store.all)
        guard samples.count > 1600 else { return "" }
        return Self.repairingSeams(try await ParakeetModel.shared.transcribe(samples), samples: samples.count)
    }

    static func repairingSeams(_ text: String, samples: Int) -> String {
        samples > ASRConstants.maxModelSamples ? SeamRepair.collapsingRepeats(text) : text
    }

    static func runPreviews(
        of buffers: @Sendable () -> [AVAudioPCMBuffer], reel: SampleReel, onPartial: PartialHandler
    ) async {
        var lastCount = 0
        var previous = ""
        var next = ContinuousClock.now
        while !Task.isCancelled {
            next = max(next + LiveText.previewInterval, ContinuousClock.now)
            try? await Task.sleep(until: next, clock: .continuous)
            guard !Task.isCancelled else { return }
            let buffers = buffers()
            guard buffers.count != lastCount, !buffers.isEmpty else { continue }
            lastCount = buffers.count
            let durations = buffers.map { Double($0.frameLength) / $0.format.sampleRate }
            let (start, clipped) = LiveText.tailStart(durations: durations, window: LiveText.previewWindow)
            let shownSamples = Int(durations[start...].reduce(0, +) * Double(SampleReel.outputRate))
            guard let samples = (try? reel.samples(of: buffers)).map({ Array($0.suffix(shownSamples)) }),
                  Double(samples.count) >= LiveText.minimumAudio * 16000,
                  let text = await ParakeetModel.shared.preview(samples),
                  !Task.isCancelled
            else { continue }
            let current = LiveText.trimmed(text, clipped: clipped)
            let shown = LiveText.stable(previous: previous, current: current)
            previous = current
            guard !shown.isEmpty else { continue }
            onPartial(shown)
        }
    }

    static func samples(of buffers: [AVAudioPCMBuffer], converter: AudioConverter = AudioConverter()) throws -> [Float] {
        var samples: [Float] = []
        var run: [AVAudioPCMBuffer] = []
        for buffer in buffers {
            if let format = run.first?.format, format != buffer.format {
                if let joined = join(run) { samples += try converter.resampleBuffer(joined) }
                run = []
            }
            run.append(buffer)
        }
        if let joined = join(run) { samples += try converter.resampleBuffer(joined) }
        return samples
    }

    static func join(_ buffers: [AVAudioPCMBuffer]) -> AVAudioPCMBuffer? {
        guard let first = buffers.first else { return nil }
        let format = first.format
        let total = buffers.reduce(AVAudioFrameCount(0)) { $0 + $1.frameLength }
        guard total > 0, let joined = AVAudioPCMBuffer(pcmFormat: format, frameCapacity: total) else { return nil }
        var offset = 0
        for buffer in buffers where buffer.format == format {
            let frames = Int(buffer.frameLength)
            let bytesPerFrame = Int(format.streamDescription.pointee.mBytesPerFrame)
            let source = UnsafeMutableAudioBufferListPointer(buffer.mutableAudioBufferList)
            let target = UnsafeMutableAudioBufferListPointer(joined.mutableAudioBufferList)
            for index in 0 ..< min(source.count, target.count) {
                guard let from = source[index].mData, let to = target[index].mData else { continue }
                memcpy(to.advanced(by: offset * bytesPerFrame), from, frames * bytesPerFrame)
            }
            offset += frames
        }
        joined.frameLength = AVAudioFrameCount(offset)
        return joined
    }
}
