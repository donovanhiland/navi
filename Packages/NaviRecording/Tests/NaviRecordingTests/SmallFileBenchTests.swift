import Foundation
import Testing
@testable import NaviRecording

@Suite(.serialized)
struct SmallFileBench {
    nonisolated static var files: [URL] {
        ProcessInfo.processInfo.environment["NAVI_SMALL_FILES"]?.split(separator: ",").map { URL(filePath: String($0)) } ?? []
    }

    @Test(.enabled(if: !files.isEmpty)) func makeSmallFiles() async throws {
        for file in Self.files {
            let start = ContinuousClock.now
            let before = Self.usage()
            let small = try await SmallFileExporter.makeSmallFile(from: file) { _ in }
            let time = ContinuousClock.now - start
            let after = Self.usage()
            let sizes = try [file, small].map { try #require(try $0.resourceValues(forKeys: [.fileSizeKey]).fileSize) }
            print("SMALL \(file.lastPathComponent) \(sizes[0] / 1000) → \(sizes[1] / 1000) KB in \(time), CPU \((after.seconds - before.seconds).formatted(.number.precision(.fractionLength(1)))) s, peak \(after.peak / 1_000_000) MB, after \(after.now / 1_000_000) MB")
        }
    }

    private static func usage() -> (seconds: Double, now: UInt64, peak: UInt64) {
        var info = rusage_info_v4()
        _ = withUnsafeMutablePointer(to: &info) {
            $0.withMemoryRebound(to: rusage_info_t?.self, capacity: 1) { proc_pid_rusage(getpid(), RUSAGE_INFO_V4, $0) }
        }
        var usage = rusage()
        getrusage(RUSAGE_SELF, &usage)
        let seconds = [usage.ru_utime, usage.ru_stime].reduce(0) { $0 + Double($1.tv_sec) + Double($1.tv_usec) / 1e6 }
        return (seconds, info.ri_phys_footprint, info.ri_lifetime_max_phys_footprint)
    }
}
