import AVFoundation
import os

enum SmallFileExporter {
    static var isAvailable: Bool {
        #if arch(arm64)
        true
        #else
        false
        #endif
    }

    static func outputURL(for source: URL) -> URL {
        let name = source.deletingPathExtension().lastPathComponent
        return source.deletingLastPathComponent().appending(path: "\(name) small.mp4")
    }

    static func framesPerSecond(_ nominal: Float) -> Int { nominal > 35 ? 60 : 30 }

    static func makeSmallFile(from source: URL, onProgress: @escaping @Sendable (Double) -> Void) async throws -> URL {
        let asset = AVURLAsset(url: source)
        guard let track = try await asset.loadTracks(withMediaType: .video).first else {
            throw RecordingError.smallFileFailed("the file has no video")
        }
        let (size, formats, rate) = try await track.load(.naturalSize, .formatDescriptions, .nominalFrameRate)
        let output = outputURL(for: source)
        let sound = try await asset.loadTracks(withMediaType: .audio).first
        let job = SmallFileJob(
            asset: asset, video: track, sound: sound, soundFormat: try await sound?.load(.formatDescriptions).first,
            duration: try await asset.load(.duration), width: Int(size.width), height: Int(size.height),
            framesPerSecond: framesPerSecond(rate), color: VideoColorTags(formats.first), output: output
        )
        let isCancelled = OSAllocatedUnfairLock(initialState: false)
        do {
            try await withTaskCancellationHandler {
                try await BlockingWork.run {
                    defer { malloc_zone_pressure_relief(nil, 0) }
                    try autoreleasepool { try job.run(isCancelled: { isCancelled.withLock { $0 } }, onProgress: onProgress) }
                }
            } onCancel: {
                isCancelled.withLock { $0 = true }
            }
            guard fileSize(output) < fileSize(source) else { throw RecordingError.alreadySmall }
        } catch {
            try? FileManager.default.removeItem(at: output)
            throw error
        }
        return output
    }

    private static func fileSize(_ url: URL) -> Int {
        (try? url.resourceValues(forKeys: [.fileSizeKey]).fileSize) ?? .max
    }
}
