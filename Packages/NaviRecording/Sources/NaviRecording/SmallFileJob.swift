import AVFoundation
import os

final class SmallFileJob: @unchecked Sendable {
    private let duration: CMTime
    private let width: Int
    private let height: Int
    private let framesPerSecond: Int
    private let color: VideoColorTags
    private let output: URL
    private let asset: AVAsset
    private let video: AVAssetTrack
    private let sound: AVAssetTrack?
    private let soundFormat: CMFormatDescription?
    private var times: [CMTime] = []

    init(
        asset: AVAsset, video: AVAssetTrack, sound: AVAssetTrack?, soundFormat: CMFormatDescription?,
        duration: CMTime, width: Int, height: Int,
        framesPerSecond: Int, color: VideoColorTags, output: URL
    ) {
        self.asset = asset
        self.video = video
        self.sound = sound
        self.soundFormat = soundFormat
        self.duration = duration
        self.width = width
        self.height = height
        self.framesPerSecond = framesPerSecond
        self.color = color
        self.output = output
    }

    func run(isCancelled: () -> Bool, onProgress: (Double) -> Void) throws {
        try? FileManager.default.removeItem(at: output)
        let encoder = try AV1Encoder(width: width, height: height, framesPerSecond: framesPerSecond, color: color)
        let format = try AV1Format.description(header: encoder.header, width: width, height: height, color: color.extensions)
        let (reader, frames) = try openReader()
        let writer = try AVAssetWriter(outputURL: output, fileType: .mp4)
        writer.shouldOptimizeForNetworkUse = true
        let track = AVAssetWriterInput(mediaType: .video, outputSettings: nil, sourceFormatHint: format)
        writer.add(track)
        let soundCopy = try sound.map { try SoundCopy(asset: asset, track: $0, format: soundFormat, writer: writer) }
        guard writer.startWriting(), reader.startReading() else {
            throw RecordingError.smallFileFailed((writer.error ?? reader.error)?.localizedDescription ?? "could not start")
        }
        writer.startSession(atSourceTime: .zero)
        soundCopy?.start()
        do {
            try encode(frames, reader, encoder, isCancelled, onProgress) { packet in
                try self.write(packet, format, to: track, writer)
            }
            track.markAsFinished()
            try soundCopy?.waitUntilDone()
            try close(writer)
        } catch {
            reader.cancelReading()
            soundCopy?.stop()
            writer.cancelWriting()
            throw error
        }
    }

    private func openReader() throws -> (AVAssetReader, AVAssetReaderTrackOutput) {
        let reader = try AVAssetReader(asset: asset)
        let frames = AVAssetReaderTrackOutput(track: video, outputSettings: [
            kCVPixelBufferPixelFormatTypeKey as String: kCVPixelFormatType_420YpCbCr8BiPlanarVideoRange,
        ])
        frames.alwaysCopiesSampleData = false
        reader.add(frames)
        return (reader, frames)
    }

    private func encode(
        _ frames: AVAssetReaderTrackOutput, _ reader: AVAssetReader, _ encoder: AV1Encoder, _ isCancelled: () -> Bool,
        _ onProgress: (Double) -> Void, _ write: (AV1Encoder.Packet) throws -> Void
    ) throws {
        while try autoreleasepool(invoking: { try encodeNext(frames, encoder, isCancelled, onProgress, write) }) {}
        guard reader.status != .failed, !times.isEmpty else {
            throw RecordingError.smallFileFailed(reader.error?.localizedDescription ?? "no frames could be read")
        }
        try encoder.end()
        while let packet = try encoder.nextPacket(afterEnd: true) {
            if isCancelled() { throw CancellationError() }
            try write(packet)
        }
    }

    private func encodeNext(
        _ frames: AVAssetReaderTrackOutput, _ encoder: AV1Encoder, _ isCancelled: () -> Bool,
        _ onProgress: (Double) -> Void, _ write: (AV1Encoder.Packet) throws -> Void
    ) throws -> Bool {
        guard let sample = frames.copyNextSampleBuffer() else { return false }
        if isCancelled() { throw CancellationError() }
        guard let image = CMSampleBufferGetImageBuffer(sample) else { return true }
        times.append(sample.presentationTimeStamp)
        try encoder.add(image, frame: times.count - 1)
        while let packet = try encoder.nextPacket(afterEnd: false) { try write(packet) }
        onProgress(min(sample.presentationTimeStamp.seconds / max(duration.seconds, 0.001), 1))
        return true
    }

    private func write(
        _ packet: AV1Encoder.Packet, _ format: CMFormatDescription, to track: AVAssetWriterInput, _ writer: AVAssetWriter
    ) throws {
        guard times.indices.contains(packet.frame) else { throw RecordingError.smallFileFailed("a frame has no time") }
        let time = times[packet.frame]
        try writer.appendWaiting(try sample(packet, at: time, format), to: track)
    }

    private func sample(_ packet: AV1Encoder.Packet, at time: CMTime, _ format: CMFormatDescription) throws -> CMSampleBuffer {
        let block = try CMBlockBuffer(length: packet.data.count)
        try packet.data.withUnsafeBytes { try block.replaceDataBytes(with: $0) }
        let sample = try CMSampleBuffer(
            dataBuffer: block, formatDescription: format, numSamples: 1,
            sampleTimings: [CMSampleTimingInfo(duration: .invalid, presentationTimeStamp: time, decodeTimeStamp: .invalid)],
            sampleSizes: [packet.data.count]
        )
        if !packet.isKey, let list = CMSampleBufferGetSampleAttachmentsArray(sample, createIfNecessary: true) {
            let first = unsafeBitCast(CFArrayGetValueAtIndex(list, 0), to: CFMutableDictionary.self)
            CFDictionarySetValue(
                first, Unmanaged.passUnretained(kCMSampleAttachmentKey_NotSync).toOpaque(),
                Unmanaged.passUnretained(kCFBooleanTrue).toOpaque()
            )
        }
        return sample
    }

    private func close(_ writer: AVAssetWriter) throws {
        writer.endSession(atSourceTime: duration)
        let done = DispatchSemaphore(value: 0)
        writer.finishWriting { done.signal() }
        done.wait()
        guard writer.status == .completed else {
            throw RecordingError.smallFileFailed(writer.error?.localizedDescription ?? "the file did not close")
        }
    }
}

private final class SoundCopy: @unchecked Sendable {
    private let reader: AVAssetReader
    private let output: AVAssetReaderTrackOutput
    private let input: AVAssetWriterInput
    private let writer: AVAssetWriter
    private let done = DispatchSemaphore(value: 0)
    private let isStopped = OSAllocatedUnfairLock(initialState: false)
    private var failure: (any Error)?

    init(asset: AVAsset, track: AVAssetTrack, format: CMFormatDescription?, writer: AVAssetWriter) throws {
        reader = try AVAssetReader(asset: asset)
        output = AVAssetReaderTrackOutput(track: track, outputSettings: nil)
        input = AVAssetWriterInput(mediaType: .audio, outputSettings: nil, sourceFormatHint: format)
        self.writer = writer
        reader.add(output)
        writer.add(input)
    }

    func start() {
        let thread = Thread { [self] in
            do {
                guard reader.startReading() else {
                    throw RecordingError.smallFileFailed(reader.error?.localizedDescription ?? "the sound could not be read")
                }
                while let sample = output.copyNextSampleBuffer() {
                    try writer.appendWaiting(sample, to: input) { isStopped.withLock { $0 } }
                }
                if reader.status == .failed {
                    throw RecordingError.smallFileFailed(reader.error?.localizedDescription ?? "the sound could not be read")
                }
            } catch {
                failure = error
            }
            input.markAsFinished()
            done.signal()
        }
        thread.qualityOfService = .userInitiated
        thread.start()
    }

    func waitUntilDone() throws {
        done.wait()
        done.signal()
        if let failure { throw failure }
    }

    func stop() {
        isStopped.withLock { $0 = true }
        done.wait()
    }
}

private extension AVAssetWriter {
    func appendWaiting(_ sample: CMSampleBuffer, to input: AVAssetWriterInput, isStopped: () -> Bool = { false }) throws {
        while !input.isReadyForMoreMediaData, status == .writing, !isStopped() { Thread.sleep(forTimeInterval: 0.002) }
        guard status == .writing, !isStopped(), input.append(sample) else {
            throw RecordingError.smallFileFailed(error?.localizedDescription ?? "the file stopped taking data")
        }
    }
}
