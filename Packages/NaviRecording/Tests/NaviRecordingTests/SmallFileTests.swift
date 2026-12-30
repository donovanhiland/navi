import AVFoundation
import CoreVideo
import os
import Testing
import VideoToolbox
@testable import NaviRecording

@Suite("Small file", .serialized, .enabled(if: SmallFileExporter.isAvailable))
struct SmallFileTests {
    private static let tagged: [String: String] = [
        AVVideoColorPrimariesKey: AVVideoColorPrimaries_ITU_R_709_2,
        AVVideoTransferFunctionKey: AVVideoTransferFunction_ITU_R_709_2,
        AVVideoYCbCrMatrixKey: AVVideoYCbCrMatrix_ITU_R_709_2,
    ]

    private static let hasDecoder: Bool = {
        let header = Data([0x0A, 0x0F, 0x02, 0, 0, 0x62, 0x77, 0x57, 0x9F, 0xEA, 0xC0, 0x2F, 0x81, 0x01, 0x0D, 0x01, 0x04])
        guard let format = try? AV1Format.description(header: header, width: 3024, height: 1964, color: [:]) else { return false }
        var session: VTDecompressionSession?
        let status = VTDecompressionSessionCreate(
            allocator: nil, formatDescription: format, decoderSpecification: nil, imageBufferAttributes: nil,
            outputCallback: nil, decompressionSessionOut: &session
        )
        session.map(VTDecompressionSessionInvalidate)
        return status == noErr
    }()

    private func makeVideo(
        times: [Double], length: Double, width: Int = 640, height: Int = 400, sound: Bool = false, color: [String: String]? = tagged
    ) async throws -> URL {
        let url = FileManager.default.temporaryDirectory.appending(path: "navi-small-\(UUID().uuidString).mp4")
        let writer = try AVAssetWriter(outputURL: url, fileType: .mp4)
        var settings: [String: Any] = [
            AVVideoCodecKey: AVVideoCodecType.h264, AVVideoWidthKey: width, AVVideoHeightKey: height,
            AVVideoCompressionPropertiesKey: [AVVideoAverageBitRateKey: 8_000_000],
        ]
        settings[AVVideoColorPropertiesKey] = color
        let input = AVAssetWriterInput(mediaType: .video, outputSettings: settings)
        input.expectsMediaDataInRealTime = true
        let adaptor = AVAssetWriterInputPixelBufferAdaptor(assetWriterInput: input, sourcePixelBufferAttributes: nil)
        writer.add(input)
        let audio = AVAssetWriterInput(mediaType: .audio, outputSettings: [
            AVFormatIDKey: kAudioFormatMPEG4AAC, AVSampleRateKey: 48_000, AVNumberOfChannelsKey: 1,
        ])
        audio.expectsMediaDataInRealTime = true
        if sound { writer.add(audio) }
        try #require(writer.startWriting())
        writer.startSession(atSourceTime: .zero)
        for (index, time) in times.enumerated() {
            while !input.isReadyForMoreMediaData { try await Task.sleep(for: .milliseconds(2)) }
            adaptor.append(try picture(index, width, height), withPresentationTime: CMTime(seconds: time, preferredTimescale: 600))
        }
        input.markAsFinished()
        if sound {
            for second in 0 ..< Int(length) {
                while !audio.isReadyForMoreMediaData { try await Task.sleep(for: .milliseconds(2)) }
                audio.append(try tone(second))
            }
            audio.markAsFinished()
        }
        writer.endSession(atSourceTime: CMTime(seconds: length, preferredTimescale: 600))
        await writer.finishWriting()
        try #require(writer.status == .completed)
        return url
    }

    private func picture(_ index: Int, _ width: Int, _ height: Int) throws -> CVPixelBuffer {
        var made: CVPixelBuffer?
        CVPixelBufferCreate(nil, width, height, kCVPixelFormatType_32BGRA, nil, &made)
        let pixels = try #require(made)
        CVPixelBufferLockBaseAddress(pixels, [])
        defer { CVPixelBufferUnlockBaseAddress(pixels, []) }
        let bytes = try #require(CVPixelBufferGetBaseAddress(pixels)).assumingMemoryBound(to: UInt8.self)
        let stride = CVPixelBufferGetBytesPerRow(pixels)
        for y in 0 ..< height {
            for x in 0 ..< width {
                let isRed = y < height / 2
                let isText = !isRed && ((x + index * 4) / 3 * 7 + y / 5 * 13) % 5 == 0
                let color: (UInt8, UInt8, UInt8) = isRed ? (0, 0, 220) : isText ? (20, 20, 20) : (245, 245, 245)
                let start = y * stride + x * 4
                (bytes[start], bytes[start + 1], bytes[start + 2], bytes[start + 3]) = (color.0, color.1, color.2, 255)
            }
        }
        return pixels
    }

    private func tone(_ second: Int) throws -> CMSampleBuffer {
        let samples = (0 ..< 48_000).map { Int16(8_000 * sin(Double($0) * 2 * .pi * 440 / 48_000)) }
        let format = try CMAudioFormatDescription(audioStreamBasicDescription: AudioStreamBasicDescription(
            mSampleRate: 48_000, mFormatID: kAudioFormatLinearPCM,
            mFormatFlags: kAudioFormatFlagIsSignedInteger | kAudioFormatFlagIsPacked, mBytesPerPacket: 2, mFramesPerPacket: 1,
            mBytesPerFrame: 2, mChannelsPerFrame: 1, mBitsPerChannel: 16, mReserved: 0
        ))
        let block = try CMBlockBuffer(length: samples.count * 2)
        try samples.withUnsafeBytes { try block.replaceDataBytes(with: $0) }
        return try CMSampleBuffer(
            dataBuffer: block, formatDescription: format, numSamples: samples.count,
            sampleTimings: [CMSampleTimingInfo(
                duration: CMTime(value: 1, timescale: 48_000),
                presentationTimeStamp: CMTime(value: CMTimeValue(second) * 48_000, timescale: 48_000), decodeTimeStamp: .invalid
            )],
            sampleSizes: [2]
        )
    }

    private func packets(_ url: URL, _ type: AVMediaType) async throws -> [(time: Double, isKey: Bool, count: Int)] {
        let asset = AVURLAsset(url: url)
        let track = try #require(try await asset.loadTracks(withMediaType: type).first)
        let reader = try AVAssetReader(asset: asset)
        let output = AVAssetReaderTrackOutput(track: track, outputSettings: nil)
        reader.add(output)
        try #require(reader.startReading())
        var found: [(Double, Bool, Int)] = []
        while let sample = output.copyNextSampleBuffer() {
            guard sample.numSamples > 0 else { continue }
            let notes = CMSampleBufferGetSampleAttachmentsArray(sample, createIfNecessary: false) as? [[CFString: Any]]
            found.append((sample.presentationTimeStamp.seconds, notes?.first?[kCMSampleAttachmentKey_NotSync] as? Bool != true, sample.numSamples))
        }
        return found
    }

    private func bytes(_ url: URL) throws -> Int { try #require(try url.resourceValues(forKeys: [.fileSizeKey]).fileSize) }

    private func center(_ url: URL, _ height: Double) async throws -> [UInt8] {
        let generator = AVAssetImageGenerator(asset: AVURLAsset(url: url))
        generator.requestedTimeToleranceBefore = .zero
        generator.requestedTimeToleranceAfter = .zero
        let image = try await generator.image(at: CMTime(value: 1, timescale: 2)).image
        var pixel = [UInt8](repeating: 0, count: 4)
        let space = try #require(CGColorSpace(name: CGColorSpace.sRGB))
        let context = try #require(CGContext(
            data: &pixel, width: 1, height: 1, bitsPerComponent: 8, bytesPerRow: 4, space: space,
            bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue
        ))
        context.draw(image, in: CGRect(x: -320, y: -height, width: 640, height: 400))
        return Array(pixel.prefix(3))
    }

    @Test func keepsSizeFramesLengthAndSound() async throws {
        let times = (0 ..< 60).map { Double($0) / 30 }
        let source = try await makeVideo(times: times, length: 2, sound: true)
        let small = try await SmallFileExporter.makeSmallFile(from: source) { _ in }
        defer { for url in [source, small] { try? FileManager.default.removeItem(at: url) } }

        #expect(small.lastPathComponent.hasSuffix(" small.mp4"))
        #expect(FileManager.default.fileExists(atPath: source.path))
        #expect(try bytes(small) < bytes(source) / 2)
        let asset = AVURLAsset(url: small)
        let track = try #require(try await asset.loadTracks(withMediaType: .video).first)
        let format = try #require(try await track.load(.formatDescriptions).first)
        #expect(format.mediaSubType.rawValue == kCMVideoCodecType_AV1)
        #expect(try await track.load(.naturalSize) == CGSize(width: 640, height: 400))
        #expect(abs(try await asset.load(.duration).seconds - 2) < 0.03)
        let frames = try await packets(small, .video)
        #expect(frames.count == 60)
        #expect(zip(frames, times).allSatisfy { abs($0.time - $1) < 0.002 })
        #expect(frames.first?.isKey == true)
        #expect(frames.dropFirst().allSatisfy { !$0.isKey })
        let sound = (try await packets(source, .audio).map(\.count).reduce(0, +), try await packets(small, .audio).map(\.count).reduce(0, +))
        #expect(sound.0 > 0 && sound.0 == sound.1)
    }

    @Test(.timeLimit(.minutes(1))) func longStillStretchWithSoundKeepsItsTimes() async throws {
        let times = [0, 0.1, 0.2, 14, 14.5]
        let source = try await makeVideo(times: times, length: 16, sound: true)
        let small = try await SmallFileExporter.makeSmallFile(from: source) { _ in }
        defer { for url in [source, small] { try? FileManager.default.removeItem(at: url) } }
        #expect(zip(try await packets(small, .video), times).allSatisfy { abs($0.time - $1) < 0.002 })
        #expect(abs(try await AVURLAsset(url: small).load(.duration).seconds - 16) < 0.05)
    }

    @Test(arguments: [true, false])
    func keepsTheColorTags(isTagged: Bool) async throws {
        let source = try await makeVideo(times: [0, 0.1], length: 0.2, color: isTagged ? Self.tagged : nil)
        let small = try await SmallFileExporter.makeSmallFile(from: source) { _ in }
        defer { for url in [source, small] { try? FileManager.default.removeItem(at: url) } }
        let (before, after) = (try await colorTags(source), try await colorTags(small))
        #expect(before == after)
        #expect(!isTagged || after == [1, 1, 1])
    }

    private func colorTags(_ url: URL) async throws -> [Int32] {
        let track = try #require(try await AVURLAsset(url: url).loadTracks(withMediaType: .video).first)
        let tags = VideoColorTags(try await track.load(.formatDescriptions).first)
        return [tags.primaries, tags.transfer, tags.matrix]
    }

    @Test(.enabled(if: hasDecoder), arguments: [true, false])
    func colorsPlayLikeTheOriginal(isTagged: Bool) async throws {
        let source = try await makeVideo(times: (0 ..< 30).map { Double($0) / 30 }, length: 1, color: isTagged ? Self.tagged : nil)
        let small = try await SmallFileExporter.makeSmallFile(from: source) { _ in }
        defer { for url in [source, small] { try? FileManager.default.removeItem(at: url) } }
        let before = try await center(source, 300)
        let after = try await center(small, 300)
        #expect(before[0] > 180)
        #expect(zip(before, after).allSatisfy { abs(Int($0) - Int($1)) <= 4 }, "\(before) \(after)")
    }

    @Test func cancelLeavesNoFile() async throws {
        let source = try await makeVideo(times: (0 ..< 300).map { Double($0) / 30 }, length: 10, sound: true)
        defer { try? FileManager.default.removeItem(at: source) }
        let started = OSAllocatedUnfairLock(initialState: false)
        let task = Task { try await SmallFileExporter.makeSmallFile(from: source) { _ in started.withLock { $0 = true } } }
        while !started.withLock({ $0 }) { try await Task.sleep(for: .milliseconds(2)) }
        task.cancel()
        await #expect(throws: CancellationError.self) { try await task.value }
        #expect(!FileManager.default.fileExists(atPath: SmallFileExporter.outputURL(for: source).path))
        #expect(FileManager.default.fileExists(atPath: source.path))
    }

    @Test func progressOnlyGrows() async throws {
        let source = try await makeVideo(times: (0 ..< 30).map { Double($0) / 30 }, length: 1)
        let seen = OSAllocatedUnfairLock(initialState: [Double]())
        let small = try await SmallFileExporter.makeSmallFile(from: source) { value in seen.withLock { $0.append(value) } }
        defer { for url in [source, small] { try? FileManager.default.removeItem(at: url) } }
        let values = seen.withLock { $0 }
        #expect(values.count == 30)
        #expect(values == values.sorted() && values.allSatisfy { (0 ... 1).contains($0) })
    }

    @Test func readsTheStreamHeader() throws {
        let header = Data([0x0A, 0x05, 0b0000_0000, 0b0000_0000, 0b0000_0000, 0b0110_1100, 0])
        #expect(AV1Format.level(header: header) == AV1Format.Level(profile: 0, index: 13, tier: 1))
        #expect(AV1Format.configurationRecord(header: header).map { Array($0.prefix(4)) } == [0x81, 13, 0x8C, 0])
        #expect(AV1Format.level(header: Data([0x12, 0x00])) == nil)
        #expect(AV1Format.level(header: Data([0x0A, 0x7F, 0])) == nil)
        #expect(AV1Format.withoutTemporalDelimiter(Data([0x12, 0x00]) + header) == header)
        #expect(AV1Format.withoutTemporalDelimiter(header) == header)
    }
}
