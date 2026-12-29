import AVFoundation
import CoreVideo
import ImageIO
import Testing
@testable import NaviRecording

@Suite("Edits of a finished recording", .serialized)
struct RecordingEditTests {
    private static func recording() async throws -> AVURLAsset {
        let frames = (0 ..< 90).map { index -> (picture: CVPixelBuffer?, time: Double) in
            let level = UInt8(20 + index * 2)
            return (RecordingSinkTests.picture { x, y in (level, level, (x / 8 + y / 8) % 2 == 0 ? level : level + 20) }, Double(index) / 30)
        }
        return try await RecordingSinkTests.record(frames, end: 3).asset
    }

    private static func green(_ asset: AVAsset, at seconds: Double) async throws -> Int {
        let generator = AVAssetImageGenerator(asset: asset)
        generator.requestedTimeToleranceBefore = .zero
        generator.requestedTimeToleranceAfter = .zero
        let image = try await generator.image(at: CMTime(seconds: seconds, preferredTimescale: 600)).image
        return Int(SpeedBench.rgba(image)[(image.width * 100 + 100) * 4 + 1])
    }

    @Test func trimStartsOnTheChosenFrame() async throws {
        let asset = try await Self.recording()
        let target = FileManager.default.temporaryDirectory.appending(path: "navi-trim-\(UUID().uuidString).mp4")
        defer {
            RecordingSinkTests.remove(asset)
            try? FileManager.default.removeItem(at: target)
        }
        let trimmed = AVURLAsset(url: try await TrimWindow.export(asset.url, from: 1, to: 2.5, outputURL: target))
        let length = try await trimmed.load(.duration).seconds
        #expect(abs(length - 1.5) < 0.04)
        let first = try await Self.green(trimmed, at: 0)
        #expect(abs(first - (20 + 30 * 2)) <= 4)
    }

    @Test func gifKeepsTheMotion() async throws {
        let asset = try await Self.recording()
        let gif = try await GIFExporter.makeGIF(from: asset.url)
        defer {
            RecordingSinkTests.remove(asset)
            try? FileManager.default.removeItem(at: gif)
        }
        let source = try #require(CGImageSourceCreateWithURL(gif as CFURL, nil))
        #expect(CGImageSourceGetCount(source) == 45)
    }
}
