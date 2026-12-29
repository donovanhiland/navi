import CoreMedia
import CoreVideo
import Foundation
import Testing
@testable import NaviRecording

@Suite(.serialized)
struct QualityBench {
    nonisolated static var folder: URL? {
        ProcessInfo.processInfo.environment["NAVI_QUALITY_OUT"].map { URL(filePath: $0) }
    }

    nonisolated static func wants(_ step: String) -> Bool {
        folder != nil && ProcessInfo.processInfo.environment["NAVI_QUALITY_STEP"] == step
    }

    static func clips() -> [QualityClip] {
        let names = ProcessInfo.processInfo.environment["NAVI_QUALITY_CLIPS"]?.split(separator: ",").map(String.init)
        return QualityClip.factories.filter { names?.contains($0.name) ?? true }.map { $0.make() }
    }

    @Test(.enabled(if: wants("reference"))) func writeReferences() throws {
        let folder = try #require(Self.folder)
        for clip in Self.clips() {
            let ffmpeg = Process()
            ffmpeg.executableURL = URL(filePath: "/usr/bin/env")
            ffmpeg.arguments = [
                "ffmpeg", "-y", "-v", "error", "-f", "rawvideo", "-pix_fmt", "bgr0", "-s", "\(clip.width)x\(clip.height)",
                "-r", "\(clip.framesPerSecond)", "-i", "-", "-c:v", "ffv1", "-level", "3", "-slices", "24", "-threads", "4",
                folder.appending(path: "\(clip.name).mkv").path,
            ]
            let pipe = Pipe()
            ffmpeg.standardInput = pipe
            try ffmpeg.run()
            let canvas = QualityCanvas(width: clip.width, height: clip.height)
            for frame in 0 ..< clip.frameCount {
                clip.render(canvas, frame)
                try pipe.fileHandleForWriting.write(contentsOf: Data(bytesNoCopy: canvas.bytes, count: canvas.byteCount, deallocator: .none))
            }
            try pipe.fileHandleForWriting.close()
            ffmpeg.waitUntilExit()
            #expect(ffmpeg.terminationStatus == 0)
            let crop = clip.textCrop
            let note = ["crop": [crop.minX, crop.minY, crop.width, crop.height].map { Int($0) }, "fps": [clip.framesPerSecond]]
            try JSONEncoder().encode(note).write(to: folder.appending(path: "\(clip.name).json"))
            print("REFERENCE \(clip.name) \(clip.frameCount) frames")
        }
    }

    @Test(.enabled(if: wants("encode"))) func encodeReferences() async throws {
        let folder = try #require(Self.folder)
        let output = URL(filePath: ProcessInfo.processInfo.environment["NAVI_QUALITY_ENCODED"] ?? folder.path)
        let candidate = ProcessInfo.processInfo.environment["NAVI_QUALITY_NAME"] ?? "navi"
        let names = try #require(ProcessInfo.processInfo.environment["NAVI_QUALITY_CLIPS"]).split(separator: ",").map(String.init)
        for name in names {
            let reference = try ReferenceReader(folder.appending(path: "\(name).mkv"))
            let sink = try RecordingSink(
                url: output.appending(path: "\(name).\(candidate).mp4"), width: reference.width, height: reference.height,
                framesPerSecond: reference.framesPerSecond, computerAudio: false, microphone: false
            )
            let start = CMClockGetTime(CMClockGetHostTimeClock()) + CMTime(value: 1000, timescale: 1)
            let clock = ContinuousClock.now
            var count = 0
            while let (image, changed) = try reference.next() {
                while sink.queue.sync(execute: { sink.isBehind }) { try await Task.sleep(for: .microseconds(300)) }
                let time = start + CMTime(value: CMTimeValue(count), timescale: CMTimeScale(reference.framesPerSecond))
                let sample = ScreenSample.make(changed ? image : nil, at: time)
                sink.queue.sync { sink.handle(sample, of: .screen) }
                count += 1
            }
            let stop = ContinuousClock.now
            let end = start + CMTime(value: CMTimeValue(count), timescale: CMTimeScale(reference.framesPerSecond))
            let duration = try await sink.finish(at: end)
            #expect(sink.droppedFrames == 0)
            print("ENCODED \(name) \(duration) s, fed in \(stop - clock), closed in \(ContinuousClock.now - stop)")
        }
    }
}
