import Foundation
import os

final class PasteboardFiles: Sendable {
    private let queue = DispatchQueue(label: "com.donovanhiland.navi.pasteboard-files", qos: .userInitiated)
    private let pending = OSAllocatedUnfairLock(initialState: [UUID: Int]())
    private let logger = Logger(subsystem: "com.donovanhiland.navi", category: "Inbox")

    func save(_ id: UUID, to url: URL, encode: @escaping @Sendable () throws -> Data) {
        pending.withLock { $0[id, default: 0] += 1 }
        queue.async { [pending, logger] in
            defer {
                pending.withLock { counts in
                    let left = (counts[id] ?? 1) - 1
                    counts[id] = left > 0 ? left : nil
                }
            }
            do {
                try FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
                try encode().write(to: url, options: .atomic)
            } catch {
                logger.error("Could not save the clipboard copy: \(error.localizedDescription)")
            }
        }
    }

    func settle(_ id: UUID) {
        guard pending.withLock({ $0[id] != nil }) else { return }
        queue.sync {}
    }

    var isSaving: Bool { pending.withLock { !$0.isEmpty } }

    func flush() {
        queue.sync {}
    }
}
