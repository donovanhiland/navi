import AVFoundation
import CoreMedia
import CoreVideo
import Testing
@testable import NaviRecording

@Suite("RecordingSink", .serialized)
struct RecordingSinkTests {
    static let size = (width: 640, height: 360)

    static func picture(_ paint: (Int, Int) -> (blue: UInt8, green: UInt8, red: UInt8)) -> CVPixelBuffer {
        let buffer = ScreenSample.buffer(width: size.width, height: size.height)
        CVPixelBufferLockBaseAddress(buffer, [])
        let base = CVPixelBufferGetBaseAddress(buffer)!.assumingMemoryBound(to: UInt8.self)
        let row = CVPixelBufferGetBytesPerRow(buffer)
        for y in 0 ..< size.height {
            for x in 0 ..< size.width {
                let color = paint(x, y)
                let at = y * row + x * 4
                (base[at], base[at + 1], base[at + 2], base[at + 3]) = (color.blue, color.green, color.red, 255)
            }
        }
        CVPixelBufferUnlockBaseAddress(buffer, [])
        return buffer
    }

    static func record(
        _ frames: [(picture: CVPixelBuffer?, time: Double)], end: Double, audio: Bool = false
    ) async throws -> (asset: AVURLAsset, duration: Double) {
        let url = FileManager.default.temporaryDirectory.appending(path: "navi-sink-\(UUID().uuidString).mp4")
        let sink = try RecordingSink(
            url: url, width: size.width, height: size.height, framesPerSecond: 30, computerAudio: audio, microphone: false
        )
        let start = CMTime(value: 7200, timescale: 1)
        func at(_ seconds: Double) -> CMTime { start + CMTime(seconds: seconds, preferredTimescale: 48_000) }
        for frame in frames {
            let sample = ScreenSample.make(frame.picture, at: at(frame.time))
            sink.queue.sync { sink.handle(sample, of: .screen) }
            if audio {
                let tone = SpeedBench.pcm(frames: 1600, channels: 2, start: at(frame.time).value, frequency: 440)
                sink.queue.sync { sink.handle(tone, of: .audio) }
            }
            while sink.queue.sync(execute: { sink.isBehind }) { try await Task.sleep(for: .milliseconds(1)) }
        }
        let duration = try await sink.finish(at: at(end))
        #expect(sink.droppedFrames == 0)
        return (AVURLAsset(url: url), duration)
    }

    static func remove(_ asset: AVURLAsset) { try? FileManager.default.removeItem(at: asset.url) }

    @Test func aStillEndingIsKept() async throws {
        let page = Self.picture { x, _ in (UInt8(x % 256), 120, 40) }
        let frames = (0 ..< 10).map { (picture: Optional(page), time: Double($0) / 30) }
        let (asset, duration) = try await Self.record(frames, end: 4)
        defer { Self.remove(asset) }
        #expect(abs(duration - 4) < 0.001)
        let track = try #require(try await asset.loadTracks(withMediaType: .video).first)
        #expect(abs(try await track.load(.timeRange).duration.seconds - 4) < 0.04)
    }

    @Test func theFileSaysItsColors() async throws {
        let page = Self.picture { _, _ in (30, 60, 220) }
        let (asset, _) = try await Self.record([(page, 0), (page, 0.1)], end: 0.5)
        defer { Self.remove(asset) }
        let track = try #require(try await asset.loadTracks(withMediaType: .video).first)
        let format = try #require(try await track.load(.formatDescriptions).first)
        let values = CMFormatDescriptionGetExtensions(format) as? [String: Any]
        #expect(values?[kCMFormatDescriptionExtension_ColorPrimaries as String] as? String == kCMFormatDescriptionColorPrimaries_ITU_R_709_2 as String)
        #expect(values?[kCMFormatDescriptionExtension_TransferFunction as String] as? String == kCMFormatDescriptionTransferFunction_sRGB as String)
        #expect(values?[kCMFormatDescriptionExtension_YCbCrMatrix as String] as? String == kCMFormatDescriptionYCbCrMatrix_ITU_R_709_2 as String)
    }

    @Test func colorsComeBackTheSame() async throws {
        let patches: [(blue: UInt8, green: UInt8, red: UInt8)] = [
            (0, 0, 255), (0, 255, 0), (255, 0, 0), (128, 128, 128), (48, 59, 255), (246, 130, 59), (255, 255, 255), (0, 0, 0),
        ]
        let page = Self.picture { x, _ in patches[x / 80] }
        let (asset, _) = try await Self.record([(page, 0), (page, 0.1)], end: 0.5)
        defer { Self.remove(asset) }
        let image = try await AVAssetImageGenerator(asset: asset).image(at: .zero).image
        let bytes = SpeedBench.rgba(image)
        for (index, patch) in patches.enumerated() {
            let at = (180 * image.width + index * 80 + 40) * 4
            for (got, want) in zip(bytes[at ..< at + 3], [patch.red, patch.green, patch.blue]) {
                #expect(abs(Int(got) - Int(want)) <= 4, "patch \(index)")
            }
        }
    }

    @Test func aScreenThatStopsMovingGetsOneSharperFrame() async throws {
        let first = Self.picture { x, y in (UInt8((x * y) % 256), UInt8(x % 256), UInt8(y % 256)) }
        let second = Self.picture { x, y in (UInt8((x * 7 + y) % 256), UInt8(y % 256), UInt8(x % 256)) }
        let still = (4 ..< 20).map { (picture: CVPixelBuffer?.none, time: Double($0) / 30) }
        let (asset, _) = try await Self.record([(first, 0), (second, 0.1)] + still, end: 0.7)
        defer { Self.remove(asset) }
        let count = try await SpeedBench.frameCount(of: asset.url)
        #expect(count == 4)
    }

    @Test func aWindowThatSendsTheSameFrameAgainAddsNothing() async throws {
        let page = Self.picture { x, y in (UInt8((x * y) % 256), UInt8(x % 256), UInt8(y % 256)) }
        let frames = (0 ..< 60).map { (picture: Optional(page), time: Double($0) / 30) }
        let (asset, _) = try await Self.record(frames, end: 2)
        defer { Self.remove(asset) }
        let count = try await SpeedBench.frameCount(of: asset.url)
        #expect(count == 2)
    }

    @Test func soundStartsWithThePicture() async throws {
        let page = Self.picture { x, _ in (UInt8(x % 256), 0, 0) }
        let frames = (0 ..< 60).map { (picture: Optional(page), time: Double($0) / 30) }
        let (asset, _) = try await Self.record(frames, end: 2, audio: true)
        defer { Self.remove(asset) }
        let videoTrack = try #require(try await asset.loadTracks(withMediaType: .video).first)
        let video = try await videoTrack.load(.timeRange)
        let soundTrack = try #require(try await asset.loadTracks(withMediaType: .audio).first)
        let sound = try await soundTrack.load(.timeRange)
        #expect(abs(video.start.seconds - sound.start.seconds) < 1.0 / 30)
        #expect(abs(video.end.seconds - sound.end.seconds) < 1.0 / 30)
    }

    @Test(arguments: [(2, 2), (40, 30), (100, 1200), (4096, 4096), (1964, 4096), (5120, 2880), (2880, 5120)])
    func everySizeRecords(width: Int, height: Int) async throws {
        let size = RecordingMath.videoPixelSize(points: CGSize(width: width, height: height), scale: 1)
        let url = FileManager.default.temporaryDirectory.appending(path: "navi-size-\(UUID().uuidString).mp4")
        defer { try? FileManager.default.removeItem(at: url) }
        let sink = try RecordingSink(
            url: url, width: size.width, height: size.height, framesPerSecond: 30, computerAudio: false, microphone: false
        )
        let start = CMTime(value: 7200, timescale: 1)
        let sample = ScreenSample.make(ScreenSample.buffer(width: size.width, height: size.height), at: start)
        sink.queue.sync { sink.handle(sample, of: .screen) }
        _ = try await sink.finish(at: start + CMTime(value: 1, timescale: 1))
        let track = try #require(try await AVURLAsset(url: url).loadTracks(withMediaType: .video).first)
        let natural = try await track.load(.naturalSize)
        #expect(natural == CGSize(width: size.width, height: size.height))
    }

    @Test func noFramesIsAnError() async throws {
        await #expect(throws: RecordingError.self) { _ = try await Self.record([], end: 1) }
    }
}
