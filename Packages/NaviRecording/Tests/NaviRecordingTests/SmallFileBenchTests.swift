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
            let small = try await SmallFileExporter.makeSmallFile(from: file) { _ in }
            let sizes = try [file, small].map { try #require(try $0.resourceValues(forKeys: [.fileSizeKey]).fileSize) }
            var usage = rusage()
            getrusage(RUSAGE_SELF, &usage)
            print("SMALL \(file.lastPathComponent) \(sizes[0] / 1000) → \(sizes[1] / 1000) KB in \(ContinuousClock.now - start), CPU \(usage.ru_utime.tv_sec) s, peak \(usage.ru_maxrss / 1_048_576) MB")
        }
    }
}
