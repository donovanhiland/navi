import Foundation
import Testing
@testable import NaviCore

@MainActor
@Suite(.serialized, .enabled(if: ProcessInfo.processInfo.environment["NAVI_BENCH"] != nil))
struct InboxFileBench {
    static let megabytes = 400

    private func median(_ name: String, _ body: () async throws -> Void) async rethrows {
        var samples: [Double] = []
        for _ in 0 ..< 5 {
            let start = ContinuousClock.now
            try await body()
            samples.append(Double((ContinuousClock.now - start) / .microseconds(1)) / 1000)
        }
        samples.sort()
        print(String(format: "BENCH %-34@ median %8.2f ms  min %8.2f ms", name as NSString, samples[2], samples[0]))
    }

    @Test func recordingToHistory() async throws {
        let directory = FileManager.default.temporaryDirectory.appending(path: "navi-file-bench-\(UUID().uuidString)")
        defer { try? FileManager.default.removeItem(at: directory) }
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        let source = directory.appending(path: "take.mp4")
        let block = Data((0 ..< 1_048_576).map { _ in UInt8.random(in: 0 ... 255) })
        FileManager.default.createFile(atPath: source.path, contents: nil)
        let handle = try FileHandle(forWritingTo: source)
        for _ in 0 ..< Self.megabytes { try handle.write(contentsOf: block) }
        try handle.close()
        let inbox = Inbox(directory: directory)
        try await median("recording-from-data-\(Self.megabytes)mb") {
            let data = try Data(contentsOf: source)
            let item = inbox.add(fileData: data, fileExtension: "mp4", kind: .recording, deduplicate: false)
            if let item { inbox.remove(item.id) }
        }
        await median("recording-from-file-\(Self.megabytes)mb") {
            let item = await inbox.add(fileAt: source, fileExtension: "mp4", kind: .recording)
            if let item { inbox.remove(item.id) }
        }
        inbox.flush()
    }
}
