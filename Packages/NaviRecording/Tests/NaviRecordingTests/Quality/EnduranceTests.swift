import AVFoundation
import Foundation
import Testing
@testable import NaviRecording

@Suite(.serialized)
struct EnduranceBench {
    nonisolated static var seconds: Double? {
        ProcessInfo.processInfo.environment["NAVI_ENDURANCE_SECONDS"].flatMap(Double.init)
    }

    static func cpuSeconds() -> Double {
        var usage = rusage()
        getrusage(RUSAGE_SELF, &usage)
        func value(_ time: timeval) -> Double { Double(time.tv_sec) + Double(time.tv_usec) / 1e6 }
        return value(usage.ru_utime) + value(usage.ru_stime)
    }

    static func megabytes() -> Double {
        var info = task_vm_info_data_t()
        var count = mach_msg_type_number_t(MemoryLayout<task_vm_info_data_t>.size / MemoryLayout<natural_t>.size)
        _ = withUnsafeMutablePointer(to: &info) {
            $0.withMemoryRebound(to: integer_t.self, capacity: Int(count)) {
                task_info(mach_task_self_, task_flavor_t(TASK_VM_INFO), $0, &count)
            }
        }
        return Double(info.phys_footprint) / 1e6
    }

    @Test(.enabled(if: seconds != nil)) func recordsInRealTime() async throws {
        let seconds = try #require(Self.seconds), rate = 60
        let clip = QualityClip.windows()
        let canvas = QualityCanvas(width: clip.width, height: clip.height)
        let frames = (0 ..< 30).map { index -> CVPixelBuffer in
            clip.render(canvas, 10 + index * 5)
            let buffer = ScreenSample.buffer(width: clip.width, height: clip.height)
            CVPixelBufferLockBaseAddress(buffer, [])
            for y in 0 ..< clip.height {
                memcpy(CVPixelBufferGetBaseAddress(buffer)! + y * CVPixelBufferGetBytesPerRow(buffer), canvas.bytes + y * clip.width * 4, clip.width * 4)
            }
            CVPixelBufferUnlockBaseAddress(buffer, [])
            return buffer
        }
        let url = FileManager.default.temporaryDirectory.appending(path: "navi-endurance.mp4")
        let sink = try RecordingSink(
            url: url, width: clip.width, height: clip.height, framesPerSecond: rate, computerAudio: true, microphone: false
        )
        let start = CMTime(value: CMTimeValue(CMClockGetTime(CMClockGetHostTimeClock()).seconds), timescale: 1)
        let clock = ContinuousClock.now, before = Self.cpuSeconds(), memory = Self.megabytes()
        var peak = memory, slowest = 0.0
        let total = Int(seconds * Double(rate))
        for index in 0 ..< total {
            try await Task.sleep(until: clock + .microseconds(index * 1_000_000 / rate), tolerance: .zero, clock: .continuous)
            let place = index % 58
            let time = start + CMTime(value: CMTimeValue(index), timescale: CMTimeScale(rate))
            let sample = ScreenSample.make(frames[place < 30 ? place : 58 - place], at: time)
            let tone = SpeedBench.pcm(frames: 800, channels: 2, start: start.value * 48_000 + Int64(index * 800), frequency: 440)
            let began = ContinuousClock.now
            sink.queue.sync {
                sink.handle(sample, of: .screen)
                sink.handle(tone, of: .audio)
            }
            slowest = max(slowest, SpeedBench.milliseconds(ContinuousClock.now - began))
            if index % 60 == 0 { peak = max(peak, Self.megabytes()) }
        }
        let cpu = Self.cpuSeconds() - before
        let stop = ContinuousClock.now
        _ = try await sink.finish(at: start + CMTime(value: CMTimeValue(total), timescale: CMTimeScale(rate)))
        let closed = SpeedBench.milliseconds(ContinuousClock.now - stop)
        let asset = AVURLAsset(url: url)
        let video = try await asset.loadTracks(withMediaType: .video)[0].load(.timeRange)
        let sound = try await asset.loadTracks(withMediaType: .audio)[0].load(.timeRange)
        let size = try FileManager.default.attributesOfItem(atPath: url.path)[.size] as! NSNumber
        let written = try await SpeedBench.frameCount(of: url)
        print("""
        ENDURANCE \(seconds) s: \(written) of \(total) frames, video ends \(video.end.seconds), sound ends \(sound.end.seconds), \
        CPU \(Int(cpu / seconds * 100))% of one core, memory +\(Int(peak - memory)) MB, slowest frame \(slowest) ms, \
        closed in \(closed) ms, \(size.intValue / 1_000_000) MB
        """)
        try FileManager.default.removeItem(at: url)
        #expect(written >= total)
        #expect(abs(video.end.seconds - sound.end.seconds) < 1 / Double(rate))
    }
}
