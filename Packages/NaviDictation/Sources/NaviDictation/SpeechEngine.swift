@preconcurrency import AVFoundation
import Foundation
import os
@preconcurrency import Speech

protocol SpeechEngine: Sendable {
    var traceLocale: String? { get }
    func transcribe(audio: AsyncStream<AudioChunk>, onPartial: PartialHandler?, observeAudio: AudioObserver?) async throws -> String
}

struct AudioObserver: Sendable {
    let append: @Sendable (AudioChunk) -> Void
    let finish: @Sendable () -> Void
}

typealias PartialHandler = @Sendable (String) -> Void

extension SpeechEngine {
    var traceLocale: String? { nil }

    func transcribe(audio: AsyncStream<AudioChunk>, onPartial: PartialHandler? = nil) async throws -> String {
        try await transcribe(audio: audio, onPartial: onPartial, observeAudio: nil)
    }
}

enum SpeechEngines {
    private static let logger = Logger(subsystem: "com.donovanhiland.navi", category: "SpeechEngine")

    static func best() async -> any SpeechEngine {
        if await ParakeetModel.shared.isLoaded { return ParakeetEngine() }
        warmUpParakeet()
        return await apple()
    }

    static var isLoadingModel: Bool {
        if #available(macOS 26.0, *), AnalyzerEngine.isDownloading { return true }
        return ParakeetModel.isLoading
    }

    static func warmUpParakeet() {
        Task.detached(priority: .utility) { try? await ParakeetModel.shared.prepare() }
    }

    static func apple() async -> any SpeechEngine {
        if #available(macOS 26.0, *), let engine = await AnalyzerEngine.makeIfReady() {
            return engine
        }
        return RecognizerEngine(locale: .current)
    }
}

@available(macOS 26.0, *)
struct AnalyzerEngine: SpeechEngine {
    let locale: Locale
    var traceLocale: String? { locale.identifier }

    private static let logger = Logger(subsystem: "com.donovanhiland.navi", category: "AnalyzerEngine")
    private static let download = OSAllocatedUnfairLock(initialState: false)

    static var isDownloading: Bool { download.withLock { $0 } }

    static func makeIfReady() async -> AnalyzerEngine? {
        guard SpeechTranscriber.isAvailable,
              let locale = await SpeechTranscriber.supportedLocale(equivalentTo: .current)
        else { return nil }
        let transcriber = SpeechTranscriber(locale: locale, preset: .transcription)
        switch await AssetInventory.status(forModules: [transcriber]) {
        case .installed:
            return AnalyzerEngine(locale: locale)
        case .supported, .downloading:
            startDownload(for: transcriber)
            return nil
        case .unsupported:
            return nil
        @unknown default:
            return nil
        }
    }

    private static func startDownload(for transcriber: SpeechTranscriber) {
        let shouldStart = download.withLock { running -> Bool in
            if running { return false }
            running = true
            return true
        }
        guard shouldStart else { return }
        Task.detached {
            defer { download.withLock { $0 = false } }
            do {
                try await AssetInventory.assetInstallationRequest(supporting: [transcriber])?.downloadAndInstall()
            } catch {
                logger.error("Speech model download failed: \(error.localizedDescription)")
            }
        }
    }

    func transcribe(audio: AsyncStream<AudioChunk>, onPartial: PartialHandler?, observeAudio: AudioObserver?) async throws -> String {
        defer { observeAudio?.finish() }
        let transcriber = SpeechTranscriber(
            locale: locale,
            transcriptionOptions: [],
            reportingOptions: onPartial == nil ? [] : [.volatileResults],
            attributeOptions: []
        )
        let analyzer = SpeechAnalyzer(modules: [transcriber])
        let targetFormat = await SpeechAnalyzer.bestAvailableAudioFormat(compatibleWith: [transcriber])

        let (inputs, inputContinuation) = AsyncStream<AnalyzerInput>.makeStream()
        let results = Task { () -> String in
            var segments: [String] = []
            for try await result in transcriber.results {
                let text = String(result.text.characters)
                if result.isFinal {
                    segments.append(text)
                    onPartial?(LiveText.combine(finished: segments, volatile: ""))
                } else {
                    onPartial?(LiveText.combine(finished: segments, volatile: text))
                }
            }
            return segments.joined(separator: " ")
        }

        do {
            try await analyzer.start(inputSequence: inputs)
            var converter = AudioFormatConverter(target: targetFormat)
            for await chunk in audio {
                observeAudio?.append(chunk)
                if let converted = converter.convert(chunk.buffer) {
                    inputContinuation.yield(AnalyzerInput(buffer: converted))
                }
            }
            inputContinuation.finish()
            if Task.isCancelled {
                await analyzer.cancelAndFinishNow()
                results.cancel()
                throw CancellationError()
            }
            try await analyzer.finalizeAndFinishThroughEndOfInput()
            return try await results.value
        } catch {
            inputContinuation.finish()
            results.cancel()
            await analyzer.cancelAndFinishNow()
            throw error
        }
    }
}

struct AudioFormatConverter {
    private let target: AVAudioFormat?
    private var converter: AVAudioConverter?
    private var sourceFormat: AVAudioFormat?

    init(target: AVAudioFormat?) {
        self.target = target
    }

    mutating func convert(_ buffer: AVAudioPCMBuffer) -> AVAudioPCMBuffer? {
        guard let target, buffer.format != target else { return buffer }
        if converter == nil || sourceFormat != buffer.format {
            converter = AVAudioConverter(from: buffer.format, to: target)
            sourceFormat = buffer.format
        }
        guard let converter else { return nil }
        let ratio = target.sampleRate / buffer.format.sampleRate
        let capacity = AVAudioFrameCount((Double(buffer.frameLength) * ratio).rounded(.up)) + 1024
        guard let output = AVAudioPCMBuffer(pcmFormat: target, frameCapacity: capacity) else { return nil }

        nonisolated(unsafe) var consumed = false
        nonisolated(unsafe) let input = buffer
        var error: NSError?
        let status = converter.convert(to: output, error: &error) { _, inputStatus in
            if consumed {
                inputStatus.pointee = .noDataNow
                return nil
            }
            consumed = true
            inputStatus.pointee = .haveData
            return input
        }
        guard status != .error, error == nil, output.frameLength > 0 else { return nil }
        return output
    }
}

struct RecognizerEngine: SpeechEngine {
    let locale: Locale
    var traceLocale: String? { locale.identifier }

    func transcribe(audio: AsyncStream<AudioChunk>, onPartial: PartialHandler?, observeAudio: AudioObserver?) async throws -> String {
        guard let recognizer = SFSpeechRecognizer(locale: locale),
              recognizer.isAvailable, recognizer.supportsOnDeviceRecognition
        else {
            observeAudio?.finish()
            throw DictationError.speechUnavailable
        }

        let request = SFSpeechAudioBufferRecognitionRequest()
        request.requiresOnDeviceRecognition = true
        request.shouldReportPartialResults = onPartial != nil
        request.addsPunctuation = true

        let job = RecognitionJob(request: request, onPartial: onPartial)
        return try await withTaskCancellationHandler {
            try await withCheckedThrowingContinuation { continuation in
                job.begin(recognizer: recognizer, continuation: continuation)
                Task.detached {
                    defer { observeAudio?.finish() }
                    for await chunk in audio {
                        observeAudio?.append(chunk)
                        job.append(chunk)
                    }
                    job.endAudio()
                }
            }
        } onCancel: {
            job.cancel()
        }
    }
}

private final class RecognitionJob: @unchecked Sendable {
    private struct TaskBox: @unchecked Sendable {
        let task: SFSpeechRecognitionTask
    }

    private struct State {
        var continuation: CheckedContinuation<String, any Error>?
        var task: TaskBox?
        var finished = false
        var cancelled = false
    }

    private let request: SFSpeechAudioBufferRecognitionRequest
    private let onPartial: PartialHandler?
    private let state = OSAllocatedUnfairLock(uncheckedState: State())

    init(request: SFSpeechAudioBufferRecognitionRequest, onPartial: PartialHandler?) {
        self.request = request
        self.onPartial = onPartial
    }

    func begin(recognizer: SFSpeechRecognizer, continuation: CheckedContinuation<String, any Error>) {
        let alreadyCancelled = state.withLock { state -> Bool in
            state.continuation = continuation
            return state.cancelled
        }
        if alreadyCancelled {
            finish(.failure(CancellationError()))
            return
        }
        let task = recognizer.recognitionTask(with: request) { [self] result, error in
            if let result, result.isFinal {
                finish(.success(result.bestTranscription.formattedString))
            } else if let error {
                let error = error as NSError
                let noSpeech = error.domain == "kAFAssistantErrorDomain" && error.code == 1110
                finish(noSpeech ? .success("") : .failure(error))
            } else if let result {
                onPartial?(result.bestTranscription.formattedString)
            }
        }
        let box = TaskBox(task: task)
        state.withLock { $0.task = box }
    }

    func append(_ chunk: AudioChunk) {
        request.append(chunk.buffer)
    }

    func endAudio() {
        request.endAudio()
    }

    func cancel() {
        let task = state.withLock { state -> TaskBox? in
            state.cancelled = true
            return state.task
        }
        request.endAudio()
        task?.task.cancel()
        finish(.failure(CancellationError()))
    }

    private func finish(_ result: Result<String, any Error>) {
        let continuation = state.withLock { state -> CheckedContinuation<String, any Error>? in
            guard !state.finished, let continuation = state.continuation else { return nil }
            state.finished = true
            state.continuation = nil
            return continuation
        }
        continuation?.resume(with: result)
    }
}
