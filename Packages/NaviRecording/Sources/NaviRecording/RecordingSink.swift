import AVFoundation
import CoreMedia
import ScreenCaptureKit
import os

final class RecordingSink: NSObject, SCStreamOutput, SCStreamDelegate, @unchecked Sendable {
    let queue = DispatchQueue(label: "co.navi.recording.samples", qos: .userInitiated)

    var onStreamStopped: (@Sendable (Error?) -> Void)?

    private let writer: AVAssetWriter
    private var videoInput: AVAssetWriterInput?
    private var encoder: VideoEncoder!
    private let frameLength: CMTime
    private var unwritten: [CMSampleBuffer] = []
    private var earlyAudio: [(sample: CMSampleBuffer, input: AVAssetWriterInput)] = []
    private var encoderFailure: RecordingError?
    private let systemAudioInput: AVAssetWriterInput?
    private let microphoneInput: AVAssetWriterInput?

    private var sessionStarted = false
    private var firstTime = CMTime.invalid
    private var lastVideoTime = CMTime.invalid
    private var finished = false
    private var loggedAudioFailure = false
    private static let logger = Logger(subsystem: "com.donovanhiland.navi", category: "Recording")

    init(url: URL, width: Int, height: Int, framesPerSecond: Int, computerAudio: Bool, microphone: Bool) throws {
        try? FileManager.default.removeItem(at: url)
        writer = try AVAssetWriter(outputURL: url, fileType: .mp4)

        frameLength = CMTime(value: 1, timescale: CMTimeScale(framesPerSecond))

        func audioInput(channels: Int) -> AVAssetWriterInput {
            let input = AVAssetWriterInput(mediaType: .audio, outputSettings: [
                AVFormatIDKey: kAudioFormatMPEG4AAC,
                AVSampleRateKey: 48_000,
                AVNumberOfChannelsKey: channels,
                AVEncoderBitRateKey: 128_000,
            ])
            input.expectsMediaDataInRealTime = true
            return input
        }
        if computerAudio {
            let input = audioInput(channels: 2)
            writer.add(input)
            systemAudioInput = input
        } else {
            systemAudioInput = nil
        }
        if microphone {
            let input = audioInput(channels: Self.microphoneChannels())
            writer.add(input)
            microphoneInput = input
        } else {
            microphoneInput = nil
        }

        super.init()
        encoder = try VideoEncoder(
            width: width, height: height, framesPerSecond: framesPerSecond, queue: queue
        ) { [weak self] result in self?.write(result) }
    }

    func stream(_ stream: SCStream, didOutputSampleBuffer sampleBuffer: CMSampleBuffer, of type: SCStreamOutputType) {
        handle(sampleBuffer, of: type)
    }

    func handle(_ sampleBuffer: CMSampleBuffer, of type: SCStreamOutputType) {
        guard !finished, encoderFailure == nil, sampleBuffer.isValid, writer.status == .unknown || writer.status == .writing else { return }
        switch type {
        case .screen: encodeVideo(sampleBuffer)
        case .audio: appendAudio(sampleBuffer, to: systemAudioInput)
        case .microphone: appendAudio(sampleBuffer, to: microphoneInput)
        @unknown default: break
        }
    }

    func stream(_ stream: SCStream, didStopWithError error: any Error) {
        onStreamStopped?(error)
    }

    private func encodeVideo(_ sampleBuffer: CMSampleBuffer) {
        guard let attachments = CMSampleBufferGetSampleAttachmentsArray(sampleBuffer, createIfNecessary: false)
                as? [[SCStreamFrameInfo: Any]],
              let raw = attachments.first?[.status] as? Int,
              let status = SCFrameStatus(rawValue: raw)
        else { return }
        let time = sampleBuffer.presentationTimeStamp
        guard status == .complete || status == .started, let image = CMSampleBufferGetImageBuffer(sampleBuffer) else {
            if status == .idle, time.isValid { encoder.screenIsStill(at: time) }
            return
        }
        if !firstTime.isValid { firstTime = time }
        encoder.encode(image, at: time)
        lastVideoTime = time
    }

    private func write(_ result: Result<CMSampleBuffer, RecordingError>) {
        switch result {
        case .success(let sample):
            guard startWriting(with: sample) else { return }
            unwritten.append(sample)
            writeWaitingSamples()
        case .failure(let error):
            fail(error)
        }
    }

    private func fail(_ error: RecordingError) {
        guard encoderFailure == nil else { return }
        encoderFailure = error
        unwritten = []
        Self.logger.error("Encoding stopped: \(error.localizedDescription, privacy: .public)")
        if !finished { onStreamStopped?(error) }
    }

    private func startWriting(with sample: CMSampleBuffer) -> Bool {
        if sessionStarted { return true }
        guard encoderFailure == nil else { return false }
        let input = AVAssetWriterInput(mediaType: .video, outputSettings: nil, sourceFormatHint: sample.formatDescription)
        input.expectsMediaDataInRealTime = true
        guard writer.canAdd(input) else {
            fail(.writerFailed("the video format was refused"))
            return false
        }
        writer.add(input)
        guard writer.startWriting() else {
            fail(.writerFailed(writer.error?.localizedDescription ?? "could not start"))
            return false
        }
        writer.startSession(atSourceTime: firstTime)
        videoInput = input
        sessionStarted = true
        let waiting = earlyAudio
        earlyAudio = []
        for item in waiting { appendAudio(item.sample, to: item.input) }
        return true
    }

    private func writeWaitingSamples() {
        guard let videoInput else { return }
        while let sample = unwritten.first, videoInput.isReadyForMoreMediaData {
            guard videoInput.append(sample) else {
                fail(.writerFailed(writer.error?.localizedDescription ?? "a frame was refused"))
                return
            }
            unwritten.removeFirst()
        }
    }

    static func microphoneChannels() -> Int {
        guard let format = AVCaptureDevice.default(for: .audio)?.activeFormat.formatDescription,
              let description = CMAudioFormatDescriptionGetStreamBasicDescription(format)
        else { return 1 }
        return min(max(Int(description.pointee.mChannelsPerFrame), 1), 2)
    }

    private func appendAudio(_ sampleBuffer: CMSampleBuffer, to input: AVAssetWriterInput?) {
        guard firstTime.isValid, let input, CMSampleBufferDataIsReady(sampleBuffer),
              sampleBuffer.presentationTimeStamp >= firstTime
        else { return }
        guard sessionStarted else {
            earlyAudio.append((sampleBuffer, input))
            return
        }
        guard input.isReadyForMoreMediaData else { return }
        if !input.append(sampleBuffer), !loggedAudioFailure {
            loggedAudioFailure = true
            Self.logger.error("An audio buffer was refused: \(self.writer.error?.localizedDescription ?? "no error", privacy: .public)")
        }
    }

    var isBehind: Bool { encoder.isBehind }
    var droppedFrames: Int { encoder.droppedFrames }

    func finish(at end: CMTime? = nil) async throws -> TimeInterval {
        try await withCheckedThrowingContinuation { continuation in
            queue.async { self.finishOnQueue(end, continuation) }
        }
    }

    private func finishOnQueue(_ requestedEnd: CMTime?, _ continuation: CheckedContinuation<TimeInterval, any Error>) {
        finished = true
        guard firstTime.isValid else {
            continuation.resume(throwing: encoderFailure ?? RecordingError.noFrames)
            return
        }
        var end = lastVideoTime + frameLength
        let now = requestedEnd ?? CMClockGetTime(CMClockGetHostTimeClock())
        if now > end, (now - end).seconds < 86_400 { end = now }
        encoder.holdLastFrame(until: end - frameLength)
        encoder.finish()
        if encoder.droppedFrames > 0 { Self.logger.error("Frames dropped: \(self.encoder.droppedFrames)") }
        queue.async { [end] in self.closeFile(at: end, continuation) }
    }

    private func closeFile(at end: CMTime, _ continuation: CheckedContinuation<TimeInterval, any Error>) {
        guard sessionStarted, let videoInput, encoderFailure == nil, writer.status == .writing else {
            if writer.status == .writing { writer.cancelWriting() }
            continuation.resume(throwing: encoderFailure ?? RecordingError.writerFailed(writer.error?.localizedDescription ?? "no video"))
            return
        }
        systemAudioInput?.markAsFinished()
        microphoneInput?.markAsFinished()
        let duration = max((end - firstTime).seconds, 0)
        writeWaitingSamples()
        guard !unwritten.isEmpty else {
            close(videoInput, at: end, duration, continuation)
            return
        }
        nonisolated(unsafe) var closing = false
        nonisolated(unsafe) let track = videoInput
        track.requestMediaDataWhenReady(on: queue) { [self] in
            guard !closing else { return }
            writeWaitingSamples()
            guard unwritten.isEmpty else { return }
            closing = true
            close(track, at: end, duration, continuation)
        }
    }

    private func close(
        _ track: AVAssetWriterInput, at end: CMTime, _ duration: TimeInterval,
        _ continuation: CheckedContinuation<TimeInterval, any Error>
    ) {
        guard writer.status == .writing else {
            continuation.resume(throwing: encoderFailure ?? RecordingError.writerFailed(writer.error?.localizedDescription ?? "unknown error"))
            return
        }
        writer.endSession(atSourceTime: end)
        track.markAsFinished()
        writer.finishWriting { [self] in
            if writer.status == .completed {
                continuation.resume(returning: duration)
            } else {
                continuation.resume(throwing: RecordingError.writerFailed(writer.error?.localizedDescription ?? "unknown error"))
            }
        }
    }
}
