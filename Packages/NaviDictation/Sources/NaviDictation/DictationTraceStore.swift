import Foundation
#if canImport(Darwin)
import Darwin
#else
import Glibc
#endif

final class DictationTraceStore: @unchecked Sendable {
    struct Limits: Sendable {
        static let mib = 1024 * 1024
        var unflaggedCount = 200
        var unflaggedBytes = 512 * mib
        var flaggedCount = 50
        var flaggedBytes = 256 * mib
        var bundleBytes = 32 * mib
        var jsonBytes = 2 * mib
        var pending = 2
    }

    enum SaveError: Error {
        case oversize, busy, flaggedLimit, noSpace, missing, unsafePath, unknownFiles, io

        var message: String {
            switch self {
            case .oversize: "A dictation trace exceeded the size limit and was dropped."
            case .busy: "The trace writer was busy, so a dictation trace was dropped."
            case .flaggedLimit: "Flag storage is full. Unflag an older dictation in History to make room."
            case .noSpace: "There is not enough space to save dictation traces."
            case .missing: "That dictation trace is no longer available."
            case .unsafePath: "Navi refused to access a linked or unsafe dictation trace path."
            case .unknownFiles: "The trace folder contains unreadable or unsupported files. Navi kept them and counted them against the storage limit."
            case .io: "Navi could not update dictation trace storage."
            }
        }
    }

    struct Entry: Sendable, Equatable {
        let id: UUID
        let historyID: UUID?
        let capturedAt: Date
        let flagged: Bool
        let bytes: Int

        func precedes(_ other: Self) -> Bool {
            (capturedAt, id.uuidString) < (other.capturedAt, other.id.uuidString)
        }
    }

    struct Snapshot: Sendable {
        var entries: [UUID: Entry] = [:]
        var history: [UUID: Entry] = [:]
        var latest: Entry?
        var exists = false

        func flagCandidate(acceptedID: UUID?) -> UUID? {
            guard let latest, latest.id == acceptedID, !latest.flagged else { return nil }
            return latest.id
        }
    }

    enum Edit: Sendable { case flag, unflag, note(String) }
    typealias Completion = @Sendable (Snapshot, SaveError?) -> Void

    let root: URL
    private let limits: Limits
    private let availableBytes: @Sendable (URL) throws -> Int
    private let beforePublish: @Sendable () throws -> Void
    private let writer = DispatchQueue(label: "navi.dictation-traces", qos: .utility)
    private let pendingLock = NSLock()
    private var pending = 0
    private var entries: [UUID: Entry] = [:]
    private var unknownBytes = 0
    private var unknownFiles = false
    private var scanned = false

    init(
        root: URL, limits: Limits = Limits(),
        availableBytes: @escaping @Sendable (URL) throws -> Int = { url in
            let attributes = try FileManager.default.attributesOfFileSystem(forPath: url.path)
            return (attributes[.systemFreeSize] as? NSNumber)?.intValue ?? 0
        },
        beforePublish: @escaping @Sendable () throws -> Void = {}
    ) {
        self.root = root
        self.limits = limits
        self.availableBytes = availableBytes
        self.beforePublish = beforePublish
    }

    func start(generation: DictationTraceGeneration, completion: @escaping Completion) {
        writer.async { [self] in
            run(completion) {
                guard generation.isValid else { throw CancellationError() }
                try scan(generation: generation)
            }
        }
    }

    var isSaving: Bool { pendingLock.withLock { pending > 0 } }

    @discardableResult
    func save(
        generation: DictationTraceGeneration, make: @escaping @Sendable () throws -> DictationTraceRecorder.Recording,
        completion: @escaping Completion
    ) -> Bool {
        let reserved = pendingLock.withLock {
            guard pending < limits.pending else { return false }
            pending += 1
            return true
        }
        guard reserved else { return false }
        writer.async { [self] in
            let error = failure {
                guard generation.isValid else { throw CancellationError() }
                let recording = try make()
                let samples = try SampleReel().samples(of: recording.chunks.map(\.buffer))
                guard samples.count <= (limits.bundleBytes - 44) / 2 else { throw SaveError.oversize }
                try save(recording.trace.replacingWholeRange(samples.count), samples: samples, generation: generation)
            }
            pendingLock.withLock { pending -= 1 }
            completion(snapshot(), error ?? (unknownFiles ? .unknownFiles : nil))
        }
        return true
    }

    func save(
        _ trace: DictationTrace, samples: [Float], generation: DictationTraceGeneration, completion: @escaping Completion
    ) {
        writer.async { [self] in run(completion) { try save(trace, samples: samples, generation: generation) } }
    }

    func edit(
        _ edit: Edit, id: UUID, historyID: UUID?, generation: DictationTraceGeneration, completion: @escaping Completion
    ) {
        writer.async { [self] in
            run(completion) {
                guard generation.isValid else { throw CancellationError() }
                if !scanned { try scan(generation: generation) }
                if let historyID, snapshot().history[historyID]?.id != id { throw SaveError.missing }
                try editTrace(edit, id: id, generation: generation)
            }
        }
    }

    func clear(completion: @escaping Completion) {
        writer.async { [self] in
            run(completion) {
                defer {
                    scanned = false
                    entries.removeAll()
                    unknownBytes = 0
                    unknownFiles = false
                }
                if try existingDirectory(root) { try FileManager.default.removeItem(at: root) }
            }
        }
    }

    func reveal(completion: @escaping Completion) {
        writer.async { [self] in run(completion) { _ = try existingDirectory(root) } }
    }

    private func failure(_ body: () throws -> Void) -> SaveError? {
        do {
            try body()
            return nil
        } catch is CancellationError {
            return nil
        } catch let error as SaveError {
            return error
        } catch {
            return .io
        }
    }

    private func run(_ completion: Completion, _ body: () throws -> Void) {
        let error = failure(body)
        completion(snapshot(), error ?? (unknownFiles ? .unknownFiles : nil))
    }

    private func snapshot() -> Snapshot {
        var history: [UUID: Entry] = [:]
        let sorted = entries.values.sorted { $0.precedes($1) }
        for entry in sorted {
            if let id = entry.historyID { history[id] = entry }
        }
        return Snapshot(entries: entries, history: history, latest: sorted.last, exists: (try? existingDirectory(root)) == true)
    }

    private func scan(generation: DictationTraceGeneration, enforceRollingLimit: Bool = true) throws {
        entries.removeAll()
        unknownBytes = 0
        unknownFiles = false
        scanned = false
        guard try existingDirectory(root) else {
            scanned = true
            return
        }
        try secureDirectory(root)
        let files = FileManager.default
        var children = try files.contentsOfDirectory(at: root, includingPropertiesForKeys: nil)
        for (index, url) in children.enumerated() where url.lastPathComponent.hasPrefix(".evict-") {
            guard generation.isValid else { throw CancellationError() }
            let name = String(url.lastPathComponent.dropFirst(7))
            guard let id = UUID(uuidString: name), name == id.uuidString.lowercased(),
                  let (trace, _) = try? read(url), trace.captureID == id, !trace.flagged else { continue }
            let destination = bundleURL(id)
            guard try info(destination) == nil else { continue }
            try generation.publish { try files.moveItem(at: url, to: destination) }
            children[index] = destination
        }
        for url in children {
            guard generation.isValid else { throw CancellationError() }
            let name = url.lastPathComponent
            if Self.isStaging(name), let info = try? info(url), info.type == Int32(S_IFDIR), info.owner == geteuid() {
                try FileManager.default.removeItem(at: url)
                continue
            }
            do {
                guard let id = UUID(uuidString: name), name == id.uuidString.lowercased() else { throw SaveError.unsafePath }
                try secureDirectory(url)
                for file in try FileManager.default.contentsOfDirectory(at: url, includingPropertiesForKeys: nil)
                where Self.isStaging(file.lastPathComponent) {
                    if let info = try? info(file), info.type == Int32(S_IFREG), info.owner == geteuid(), info.links == 1 {
                        try FileManager.default.removeItem(at: file)
                    }
                }
                let (trace, bytes) = try read(url)
                guard trace.captureID == id else { throw SaveError.missing }
                entries[id] = try entry(trace, bytes: bytes)
            } catch {
                recordUnknown(url)
            }
        }
        if enforceRollingLimit {
            let evictions = try prune(extraBytes: 0, extraCount: 0)
            try publish(evictions: evictions, generation: generation) {}
        }
        if exceedsFlaggedCap { unknownFiles = true }
        scanned = true
    }

    private func save(
        _ trace: DictationTrace, samples: [Float], generation: DictationTraceGeneration
    ) throws {
        guard generation.isValid else { throw CancellationError() }
        guard samples.count <= (limits.bundleBytes - 44) / 2, !trace.flagged else { throw SaveError.oversize }
        try trace.validate()
        let json = try encode(trace)
        let bytes = 44 + samples.count * 2 + json.count
        guard bytes <= limits.bundleBytes, bytes <= limits.unflaggedBytes else { throw SaveError.oversize }
        if !scanned { try scan(generation: generation, enforceRollingLimit: false) }
        guard generation.isValid else { throw CancellationError() }
        guard !exceedsFlaggedCap else { throw SaveError.flaggedLimit }
        if try !existingDirectory(root) {
            try FileManager.default.createDirectory(at: root, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
        }
        try secureDirectory(root)
        guard try availableBytes(root) >= bytes + limits.jsonBytes else { throw SaveError.noSpace }

        let staging = root.appendingPathComponent(".stage-" + UUID().uuidString.lowercased())
        try FileManager.default.createDirectory(at: staging, withIntermediateDirectories: false, attributes: [.posixPermissions: 0o700])
        defer { try? FileManager.default.removeItem(at: staging) }
        try write(TraceWAV.encode(samples), to: staging.appendingPathComponent("audio.wav"))
        try write(json, to: staging.appendingPathComponent("trace.json"))
        _ = try read(staging)
        let destination = bundleURL(trace.captureID)
        let newEntry = try entry(trace, bytes: bytes)
        let evictions = try prune(extraBytes: bytes, extraCount: 1)
        try publish(evictions: evictions, generation: generation, beforeCommit: beforePublish) {
            guard try info(destination) == nil else { throw SaveError.unsafePath }
            try FileManager.default.moveItem(at: staging, to: destination)
        }
        entries[trace.captureID] = newEntry
    }

    private func editTrace(_ edit: Edit, id: UUID, generation: DictationTraceGeneration) throws {
        guard let old = entries[id] else { throw SaveError.missing }
        let directory = bundleURL(id)
        var (trace, _) = try read(directory)
        guard trace.captureID == id else { throw SaveError.missing }
        let audioBytes = try regularFile(directory.appendingPathComponent("audio.wav"))
        switch edit {
        case .flag:
            guard !trace.flagged else { return }
            trace.flagged = true
        case .unflag:
            guard trace.flagged else { return }
            trace.flagged = false
            trace.flagNote = nil
        case .note(let note):
            guard trace.flagged else { throw SaveError.missing }
            trace.flagNote = note.isEmpty ? nil : String(note.unicodeScalars.prefix(500))
        }
        let json = try encode(trace)
        let bytes = json.count + audioBytes
        guard bytes <= limits.bundleBytes else { throw SaveError.oversize }
        if trace.flagged {
            let flags = entries.values.filter { $0.flagged && $0.id != id }
            guard flags.count + 1 <= limits.flaggedCount,
                  flags.reduce(bytes, { $0 + $1.bytes }) <= limits.flaggedBytes
            else { throw SaveError.flaggedLimit }
        }
        guard try availableBytes(root) >= json.count else { throw SaveError.noSpace }
        let temporary = directory.appendingPathComponent(".stage-" + UUID().uuidString.lowercased())
        defer { try? FileManager.default.removeItem(at: temporary) }
        try write(json, to: temporary)
        let newEntry = try entry(trace, bytes: bytes)
        let evictions: [Entry]
        if !trace.flagged, old.flagged {
            guard bytes <= limits.unflaggedBytes, limits.unflaggedCount > 0 else { throw SaveError.oversize }
            evictions = try prune(extraBytes: bytes, extraCount: 1, releasingFlagBytes: old.bytes)
        } else {
            evictions = []
        }
        try publish(evictions: evictions, generation: generation) {
            let target = directory.appendingPathComponent("trace.json")
            _ = try regularFile(target)
            guard rename(temporary.path, target.path) == 0 else { throw SaveError.io }
        }
        entries[id] = newEntry
    }

    private var exceedsFlaggedCap: Bool {
        let flags = entries.values.filter(\.flagged)
        return flags.count > limits.flaggedCount || flags.reduce(0) { $0 + $1.bytes } > limits.flaggedBytes
    }

    private func prune(
        extraBytes: Int, extraCount: Int, releasingFlagBytes: Int = 0
    ) throws -> [Entry] {
        let ordered = entries.values.filter { !$0.flagged }.sorted { $0.precedes($1) }
        let flagged = entries.values.filter(\.flagged).reduce(-releasingFlagBytes) { $0 + $1.bytes }
        var count = ordered.count + extraCount
        var bytes = ordered.reduce(extraBytes) { $0 + $1.bytes }
        let totalBudget = limits.unflaggedBytes + limits.flaggedBytes
        var evictions: [Entry] = []
        for candidate in ordered {
            let canReclaim = Self.add(unknownBytes, flagged + extraBytes) <= totalBudget
            if extraCount > 0, !canReclaim { throw SaveError.unknownFiles }
            let exceedsTotal = Self.add(unknownBytes, flagged + bytes) > totalBudget
            guard count > limits.unflaggedCount || bytes > limits.unflaggedBytes
                    || (canReclaim && exceedsTotal) else { break }
            let url = bundleURL(candidate.id)
            do {
                let (trace, _) = try read(url)
                guard trace.captureID == candidate.id, !trace.flagged else { throw SaveError.unsafePath }
                evictions.append(candidate)
            } catch {
                if (try? info(url) == nil) != true { recordUnknown(url) }
                entries[candidate.id] = nil
            }
            count -= 1
            bytes -= candidate.bytes
        }
        if extraCount > 0, Self.add(unknownBytes, flagged + extraBytes) > totalBudget {
            throw SaveError.unknownFiles
        }
        guard extraCount == 0 || count <= limits.unflaggedCount else { throw SaveError.oversize }
        return evictions
    }

    private func publish(
        evictions: [Entry], generation: DictationTraceGeneration,
        beforeCommit: () throws -> Void = {}, _ commit: () throws -> Void
    ) throws {
        let files = FileManager.default
        var staged: [(entry: Entry, original: URL, temporary: URL)] = []
        do {
            for entry in evictions {
                guard generation.isValid else { throw CancellationError() }
                let original = bundleURL(entry.id)
                let temporary = root.appendingPathComponent(".evict-" + entry.id.uuidString.lowercased())
                try files.moveItem(at: original, to: temporary)
                staged.append((entry, original, temporary))
            }
            try beforeCommit()
            try generation.publish(commit)
        } catch {
            for (entry, original, temporary) in staged.reversed() {
                do {
                    try files.moveItem(at: temporary, to: original)
                } catch {
                    entries[entry.id] = nil
                    recordUnknown(temporary)
                }
            }
            throw error
        }
        for (entry, _, temporary) in staged {
            entries[entry.id] = nil
            do {
                try files.removeItem(at: temporary)
            } catch {
                recordUnknown(temporary)
            }
        }
    }

    private func recordUnknown(_ url: URL) {
        unknownFiles = true
        unknownBytes = Self.add(unknownBytes, unrecognizedSize(url))
    }

    private func bundleURL(_ id: UUID) -> URL { root.appendingPathComponent(id.uuidString.lowercased()) }

    private func entry(_ trace: DictationTrace, bytes: Int) throws -> Entry {
        guard let date = DictationTrace.date(trace.capturedAt) else { throw SaveError.io }
        return Entry(id: trace.captureID, historyID: trace.historyItemID, capturedAt: date, flagged: trace.flagged, bytes: bytes)
    }

    private func encode(_ trace: DictationTrace) throws -> Data {
        let data = try JSONEncoder().encode(trace)
        guard data.count <= limits.jsonBytes else { throw SaveError.oversize }
        return data
    }

    private func read(_ url: URL) throws -> (DictationTrace, Int) {
        try secureDirectory(url)
        let set = Set(try FileManager.default.contentsOfDirectory(atPath: url.path))
        guard set == ["audio.wav", "trace.json"] else { throw SaveError.unknownFiles }
        let json = url.appendingPathComponent("trace.json")
        let audio = url.appendingPathComponent("audio.wav")
        let (jsonFile, jsonBytes) = try openPrivateFile(json)
        let (audioFile, wavBytes) = try openPrivateFile(audio)
        defer {
            try? jsonFile.close()
            try? audioFile.close()
        }
        guard jsonBytes <= limits.jsonBytes, wavBytes <= limits.bundleBytes - jsonBytes else {
            throw SaveError.oversize
        }
        let data = try jsonFile.read(upToCount: jsonBytes + 1) ?? Data()
        guard data.count == jsonBytes else { throw SaveError.io }
        let trace = try DictationTrace.decode(data)
        let header = try audioFile.read(upToCount: 44) ?? Data()
        try TraceWAV.validate(header: header, size: wavBytes, sampleCount: trace.audio.sampleCount)
        return (trace, jsonBytes + wavBytes)
    }

    private func write(_ data: Data, to url: URL) throws {
        let fd = open(url.path, O_WRONLY | O_CREAT | O_EXCL | O_NOFOLLOW, 0o600)
        guard fd >= 0 else { throw SaveError.io }
        let file = FileHandle(fileDescriptor: fd, closeOnDealloc: true)
        try file.write(contentsOf: data)
        try file.synchronize()
        try file.close()
    }

    private func checkAncestors(of url: URL) throws {
        var parent = url.deletingLastPathComponent()
        while parent.path != "/" {
            if let info = try info(parent), info.type != Int32(S_IFDIR) { throw SaveError.unsafePath }
            parent.deleteLastPathComponent()
        }
    }

    private func existingDirectory(_ url: URL) throws -> Bool {
        try checkAncestors(of: url)
        guard let info = try info(url) else { return false }
        guard info.type == Int32(S_IFDIR), info.owner == geteuid() else { throw SaveError.unsafePath }
        return true
    }

    private func secureDirectory(_ url: URL) throws {
        try checkAncestors(of: url)
        guard let info = try info(url), info.type == Int32(S_IFDIR), info.owner == geteuid(),
              info.permissions == 0o700 else { throw SaveError.unsafePath }
        #if os(macOS) || os(iOS)
        if url == root {
            var protectedURL = url
            var values = URLResourceValues()
            values.isExcludedFromBackup = true
            try protectedURL.setResourceValues(values)
        }
        #endif
    }

    private func openPrivateFile(_ url: URL) throws -> (FileHandle, Int) {
        let fd = open(url.path, O_RDONLY | O_NOFOLLOW | O_NONBLOCK)
        guard fd >= 0 else { throw SaveError.unsafePath }
        let file = FileHandle(fileDescriptor: fd, closeOnDealloc: true)
        var record = stat()
        guard fstat(fd, &record) == 0, Int32(record.st_mode) & Int32(S_IFMT) == Int32(S_IFREG),
              record.st_uid == geteuid(), Int32(record.st_mode) & 0o777 == 0o600, record.st_nlink == 1
        else { throw SaveError.unsafePath }
        return (file, Int(record.st_size))
    }

    private func regularFile(_ url: URL) throws -> Int {
        guard let info = try info(url), info.type == Int32(S_IFREG), info.owner == geteuid(),
              info.permissions == 0o600, info.links == 1 else { throw SaveError.unsafePath }
        return info.size
    }

    private struct FileInfo {
        let type: Int32
        let owner: uid_t
        let permissions: Int32
        let links: Int
        let size: Int
    }

    private func info(_ url: URL) throws -> FileInfo? {
        var record = stat()
        guard lstat(url.path, &record) == 0 else {
            if errno == ENOENT { return nil }
            throw SaveError.io
        }
        let mode = Int32(record.st_mode)
        return FileInfo(
            type: mode & Int32(S_IFMT), owner: record.st_uid, permissions: mode & 0o777,
            links: Int(record.st_nlink), size: Int(record.st_size)
        )
    }

    private func unrecognizedSize(_ url: URL) -> Int {
        guard let info = try? info(url) else { return Int.max }
        guard info.type == Int32(S_IFDIR) else { return info.size }
        guard let children = try? FileManager.default.contentsOfDirectory(at: url, includingPropertiesForKeys: nil)
        else { return Int.max }
        return children.reduce(0) { Self.add($0, unrecognizedSize($1)) }
    }

    private static func add(_ lhs: Int, _ rhs: Int) -> Int {
        let (sum, overflow) = lhs.addingReportingOverflow(rhs)
        return overflow ? Int.max : sum
    }

    private static func isStaging(_ name: String) -> Bool {
        name.hasPrefix(".stage-") && UUID(uuidString: String(name.dropFirst(7))) != nil
    }
}
