import Foundation
import Testing
@testable import NaviDictation

@Suite struct DictationTraceStoreTests {
    private typealias Store = DictationTraceStore
    private typealias Result = (snapshot: Store.Snapshot, error: Store.SaveError?)

    private let root = TraceFixtures.directory()
    private let generation = DictationTraceGeneration()

    private func fixture(_ name: String = "quiet-reuse", sequence: Int? = nil) throws -> DictationTrace {
        var trace = try TraceFixtures.load(name)
        if let sequence {
            trace.captureID = UUID()
            trace.capturedAt = DictationTrace.timestamp(Date(timeIntervalSince1970: Double(sequence)))
        }
        return trace
    }

    private func save(_ trace: DictationTrace, in store: Store, generation: DictationTraceGeneration? = nil) async -> Result {
        await withCheckedContinuation { continuation in
            store.save(
                trace, samples: Array(repeating: 0, count: trace.audio.sampleCount),
                generation: generation ?? self.generation
            ) { continuation.resume(returning: ($0, $1)) }
        }
    }

    private func start(_ store: Store) async -> Result {
        await withCheckedContinuation { continuation in
            store.start(generation: generation) { continuation.resume(returning: ($0, $1)) }
        }
    }

    private func edit(_ edit: Store.Edit, in store: Store, id: UUID, history: UUID? = nil) async -> Result {
        await withCheckedContinuation { continuation in
            store.edit(edit, id: id, historyID: history, generation: generation) {
                continuation.resume(returning: ($0, $1))
            }
        }
    }

    private func url(_ id: UUID) -> URL { root.appending(path: id.uuidString.lowercased()) }

    @Test func noDirectoryBeforeFirstSaveAndNoDirectoryAfterEmptyScan() async {
        defer { try? FileManager.default.removeItem(at: root) }
        let store = Store(root: root)
        #expect(!FileManager.default.fileExists(atPath: root.path))
        let result = await start(store)
        #expect(!result.snapshot.exists)
        #expect(result.error == nil)
        #expect(!FileManager.default.fileExists(atPath: root.path))
    }

    @Test func stagedSaveIsAtomicAndPermissionsAreOwnerOnly() async throws {
        defer { try? FileManager.default.removeItem(at: root) }
        let trace = try fixture()
        let destination = url(trace.captureID)
        let store = Store(root: root, beforePublish: {
            let children = try FileManager.default.contentsOfDirectory(atPath: destination.deletingLastPathComponent().path)
            #expect(children.count == 1)
            #expect(children.first?.hasPrefix(".stage-") == true)
            #expect(!FileManager.default.fileExists(atPath: destination.path))
        })
        #expect(await save(trace, in: store).error == nil)
        for directory in [root, destination] {
            let attributes = try FileManager.default.attributesOfItem(atPath: directory.path)
            #expect(attributes[.posixPermissions] as? Int == 0o700)
        }
        for name in ["audio.wav", "trace.json"] {
            let attributes = try FileManager.default.attributesOfItem(atPath: destination.appending(path: name).path)
            #expect(attributes[.posixPermissions] as? Int == 0o600)
        }
        let names = Set(try FileManager.default.contentsOfDirectory(atPath: destination.path))
        #expect(names == ["audio.wav", "trace.json"])
    }

    @Test func retainsNewestDuplicateHistoryIDByCaptureTimeAndRestoresFlags() async throws {
        defer { try? FileManager.default.removeItem(at: root) }
        let older = try fixture(sequence: 1)
        let newer = try fixture("fresh-tail", sequence: 2)
        let history = try #require(older.historyItemID)
        let store = Store(root: root)
        #expect(await save(newer, in: store).error == nil)
        #expect(await save(older, in: store).error == nil)
        #expect(await edit(.flag, in: store, id: older.captureID, history: history).error == .missing)
        #expect(await edit(.flag, in: store, id: newer.captureID, history: history).error == nil)
        #expect(await edit(.note(String(repeating: "a", count: 505)), in: store, id: newer.captureID).error == nil)
        let restart = await start(Store(root: root))
        #expect(restart.snapshot.entries.count == 2)
        #expect(restart.snapshot.history[history]?.id == newer.captureID)
        #expect(restart.snapshot.history[history]?.flagged == true)
        let data = try Data(contentsOf: url(newer.captureID).appending(path: "trace.json"))
        #expect(try DictationTrace.decode(data).flagNote?.count == 500)
    }

    @Test func rollsUnflaggedCountsWithoutEvictingFlags() async throws {
        defer { try? FileManager.default.removeItem(at: root) }
        let store = Store(root: root, limits: .init(unflaggedCount: 1, flaggedCount: 1))
        let first = try fixture(sequence: 1)
        let second = try fixture(sequence: 2)
        let third = try fixture(sequence: 3)
        #expect(await save(first, in: store).error == nil)
        #expect(await edit(.flag, in: store, id: first.captureID).error == nil)
        #expect(await save(second, in: store).error == nil)
        #expect(await edit(.flag, in: store, id: second.captureID).error == .flaggedLimit)
        let last = await save(third, in: store)
        #expect(last.error == nil)
        #expect(last.snapshot.entries[first.captureID]?.flagged == true)
        #expect(last.snapshot.entries[second.captureID] == nil)
        #expect(last.snapshot.entries[third.captureID]?.flagged == false)
        let unflag = await edit(.unflag, in: store, id: first.captureID)
        #expect(unflag.error == nil)
        #expect(unflag.snapshot.entries[first.captureID]?.flagged == false)
        #expect(unflag.snapshot.entries[third.captureID] == nil)
    }

    @Test func skipsDeletedAndCorruptedEvictionCandidates() async throws {
        defer { try? FileManager.default.removeItem(at: root) }
        let store = Store(root: root, limits: .init(unflaggedCount: 1))
        let deleted = try fixture(sequence: 1)
        let corrupted = try fixture(sequence: 2)
        let replacement = try fixture(sequence: 3)
        #expect(await save(deleted, in: store).error == nil)
        try FileManager.default.removeItem(at: url(deleted.captureID))
        let afterDeletion = await save(corrupted, in: store)
        #expect(afterDeletion.error == nil)
        #expect(Set(afterDeletion.snapshot.entries.keys) == [corrupted.captureID])

        let finderFile = url(corrupted.captureID).appending(path: ".DS_Store")
        try Data([0]).write(to: finderFile)
        let afterCorruption = await save(replacement, in: store)
        #expect(afterCorruption.error == .unknownFiles)
        #expect(Set(afterCorruption.snapshot.entries.keys) == [replacement.captureID])
        #expect(FileManager.default.fileExists(atPath: finderFile.path))
    }

    @Test func corruptedCandidateCountsAgainstStorageWithoutEvictingValidBundles() async throws {
        defer { try? FileManager.default.removeItem(at: root) }
        let store = Store(root: root, limits: .init(unflaggedCount: 2, unflaggedBytes: 350_000, flaggedBytes: 0))
        let corrupted = try fixture(sequence: 1)
        let retained = try fixture(sequence: 2)
        let replacement = try fixture(sequence: 3)
        #expect(await save(corrupted, in: store).error == nil)
        #expect(await save(retained, in: store).error == nil)
        let json = url(corrupted.captureID).appending(path: "trace.json")
        try Data(repeating: 0, count: 170_000).write(to: json)
        let result = await save(replacement, in: store)
        #expect(result.error == .unknownFiles)
        #expect(Set(result.snapshot.entries.keys) == [retained.captureID])
        #expect(FileManager.default.fileExists(atPath: json.path))
    }

    @Test(arguments: [true, false])
    func rollsBackStagedEvictionWhenPublicationIsCancelledOrFails(_ cancelled: Bool) async throws {
        defer { try? FileManager.default.removeItem(at: root) }
        let first = try fixture(sequence: 1)
        let replacement = try fixture(sequence: 2)
        let token = generation
        let original = url(first.captureID)
        #expect(await save(first, in: Store(root: root)).error == nil)
        let store = Store(root: root, limits: .init(unflaggedCount: 1), beforePublish: {
            #expect(!FileManager.default.fileExists(atPath: original.path))
            if cancelled { token.invalidate() } else { throw Store.SaveError.io }
        })
        let result = await save(replacement, in: store)
        #expect(result.error == (cancelled ? nil : .io))
        #expect(Set(result.snapshot.entries.keys) == [first.captureID])
        #expect(try FileManager.default.contentsOfDirectory(atPath: root.path) == [original.lastPathComponent])
    }

    @Test func flagLastAfterRestartRequiresTheAcceptedCaptureEvenForDuplicateText() async throws {
        defer { try? FileManager.default.removeItem(at: root) }
        let older = try fixture(sequence: 1)
        let newer = try fixture(sequence: 2)
        #expect(older.historyItemID == newer.historyItemID)
        #expect(await save(older, in: Store(root: root)).error == nil)
        let restarted = await start(Store(root: root)).snapshot
        #expect(restarted.flagCandidate(acceptedID: older.captureID) == older.captureID)
        #expect(restarted.flagCandidate(acceptedID: newer.captureID) == nil)
        #expect(restarted.flagCandidate(acceptedID: nil) == nil)
    }

    @Test func restoresAnEvictionInterruptedBeforePublication() async throws {
        defer { try? FileManager.default.removeItem(at: root) }
        let trace = try fixture()
        let original = url(trace.captureID)
        let staged = root.appending(path: ".evict-\(original.lastPathComponent)")
        #expect(await save(trace, in: Store(root: root)).error == nil)
        try FileManager.default.moveItem(at: original, to: staged)

        let result = await start(Store(root: root))
        #expect(result.error == nil)
        #expect(result.snapshot.entries[trace.captureID] != nil)
        #expect(FileManager.default.fileExists(atPath: original.path))
        #expect(!FileManager.default.fileExists(atPath: staged.path))
    }

    @Test func failedNoteCanBeRetriedAfterFlagging() async throws {
        defer { try? FileManager.default.removeItem(at: root) }
        let trace = try fixture()
        let store = Store(root: root)
        #expect(await save(trace, in: store).error == nil)
        #expect(await edit(.note("Check this"), in: store, id: trace.captureID).error == .missing)
        #expect(await edit(.flag, in: store, id: trace.captureID).error == nil)
        #expect(await edit(.note("Check this"), in: store, id: trace.captureID).error == nil)
        let data = try Data(contentsOf: url(trace.captureID).appending(path: "trace.json"))
        #expect(try DictationTrace.decode(data).flagNote == "Check this")
    }

    @Test func appliesBothByteCapsAndRefusesOversizedBundles() async throws {
        defer { try? FileManager.default.removeItem(at: root) }
        let store = Store(root: root, limits: .init(unflaggedBytes: 200_000, flaggedBytes: 100_000))
        let first = try fixture(sequence: 1)
        let second = try fixture(sequence: 2)
        #expect(await save(first, in: store).error == nil)
        #expect(await edit(.flag, in: store, id: first.captureID).error == .flaggedLimit)
        #expect(await save(second, in: store).snapshot.entries.keys.sorted(by: { $0.uuidString < $1.uuidString }) == [second.captureID])
        var oversized = try fixture(sequence: 3)
        oversized.finalOutput = String(repeating: "a", count: 2_100_000)
        #expect(await save(oversized, in: store).error == .oversize)
        oversized.finalOutput = "A sentence."
        oversized.audio = .init(sampleRateHz: 16_000, channels: 1, sampleCount: 101_000)
        #expect(await save(oversized, in: store).error == .oversize)
    }

    @Test func insufficientSpaceLeavesExistingCaptureAndNoTemporaryFiles() async throws {
        defer { try? FileManager.default.removeItem(at: root) }
        let first = try fixture(sequence: 1)
        let second = try fixture(sequence: 2)
        #expect(await save(first, in: Store(root: root)).error == nil)
        let result = await save(second, in: Store(root: root, availableBytes: { _ in 1 }))
        #expect(result.error == .noSpace)
        #expect(result.snapshot.entries[first.captureID] != nil)
        #expect(try FileManager.default.contentsOfDirectory(atPath: root.path) == [first.captureID.uuidString.lowercased()])
    }

    @Test func removesAbandonedStagingAndCountsUnknownFilesWithoutDeletingThem() async throws {
        defer { try? FileManager.default.removeItem(at: root) }
        let stage = root.appending(path: ".stage-\(UUID().uuidString)")
        try FileManager.default.createDirectory(at: stage, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
        let unknown = root.appending(path: "future-version")
        try Data(repeating: 1, count: 130_000).write(to: unknown)
        let store = Store(root: root, limits: .init(unflaggedBytes: 160_000, flaggedBytes: 80_000))
        #expect(await start(store).error == .unknownFiles)
        #expect(!FileManager.default.fileExists(atPath: stage.path))
        let trace = try fixture()
        let result = await save(trace, in: store)
        #expect(result.error == .unknownFiles)
        #expect(result.snapshot.entries.isEmpty)
        #expect(FileManager.default.fileExists(atPath: unknown.path))
    }

    @Test func refusesSymlinkedRootsAndLinkedBundleFiles() async throws {
        let link = TraceFixtures.directory()
        defer {
            try? FileManager.default.removeItem(at: link)
            try? FileManager.default.removeItem(at: root)
        }
        let trace = try fixture()
        #expect(await save(trace, in: Store(root: root)).error == nil)
        try FileManager.default.createSymbolicLink(at: link, withDestinationURL: root)
        #expect(await start(Store(root: link)).error == .unsafePath)

        let json = url(trace.captureID).appending(path: "trace.json")
        let external = root.appending(path: "other.json")
        try FileManager.default.moveItem(at: json, to: external)
        try FileManager.default.createSymbolicLink(at: json, withDestinationURL: external)
        let result = await start(Store(root: root))
        #expect(result.error == .unknownFiles)
        #expect(result.snapshot.entries.isEmpty)
        #expect(FileManager.default.fileExists(atPath: external.path))
    }

    @Test func writerStallDoesNotBlockEnqueueAndPendingSavesStayBounded() async {
        let release = DispatchSemaphore(value: 0)
        let (entered, enter) = AsyncStream<Void>.makeStream()
        let (results, complete) = AsyncStream<Store.SaveError?>.makeStream()
        let store = Store(root: root)
        let first = store.save(generation: generation, make: {
            enter.yield(())
            _ = release.wait(timeout: .now() + 5)
            throw Store.SaveError.oversize
        }) { _, error in complete.yield(error) }
        #expect(first)
        var waiting = entered.makeAsyncIterator()
        _ = await waiting.next()
        let queued = store.save(generation: generation, make: { throw Store.SaveError.oversize }) {
            _, error in complete.yield(error)
        }
        let rejected = store.save(generation: generation, make: { throw Store.SaveError.oversize }) { _, _ in }
        #expect(queued)
        #expect(!rejected)
        #expect(!FileManager.default.fileExists(atPath: root.path))
        release.signal()
        var settled = results.makeAsyncIterator()
        #expect(await settled.next() == .some(.oversize))
        #expect(await settled.next() == .some(.oversize))
        complete.finish()
        enter.finish()
    }

    @Test func clearQueuedDuringPublicationDropsTheStaleBundle() async throws {
        defer { try? FileManager.default.removeItem(at: root) }
        let (staged, notify) = AsyncStream<Void>.makeStream()
        let release = DispatchSemaphore(value: 0)
        let store = Store(root: root, beforePublish: {
            notify.yield(())
            _ = release.wait(timeout: .now() + 5)
        })
        let trace = try fixture()
        let token = generation
        let (saves, saved) = AsyncStream<Store.Snapshot>.makeStream()
        let (clears, cleared) = AsyncStream<Store.Snapshot>.makeStream()
        store.save(trace, samples: Array(repeating: 0, count: trace.audio.sampleCount), generation: token) {
            snapshot, _ in saved.yield(snapshot)
        }
        var publication = staged.makeAsyncIterator()
        _ = await publication.next()
        token.invalidate()
        store.clear { snapshot, _ in cleared.yield(snapshot) }
        release.signal()
        var saveIterator = saves.makeAsyncIterator()
        var clearIterator = clears.makeAsyncIterator()
        let save = await saveIterator.next()
        let clear = await clearIterator.next()
        #expect(save?.entries.isEmpty == true)
        #expect(clear?.exists == false)
        #expect(!FileManager.default.fileExists(atPath: root.path))
        notify.finish()
        saved.finish()
        cleared.finish()
    }

    @Test func invalidationAtPublicationDiscardsStagingAndClearAcknowledgesDeletion() async throws {
        defer { try? FileManager.default.removeItem(at: root) }
        let trace = try fixture()
        let token = generation
        let store = Store(root: root, beforePublish: { token.invalidate() })
        let result = await save(trace, in: store)
        #expect(result.snapshot.entries.isEmpty)
        #expect(try FileManager.default.contentsOfDirectory(atPath: root.path).isEmpty)
        let cleared: Result = await withCheckedContinuation { continuation in
            store.clear { continuation.resume(returning: ($0, $1)) }
        }
        #expect(cleared.error == nil)
        #expect(!cleared.snapshot.exists)
        #expect(!FileManager.default.fileExists(atPath: root.path))
        #expect(await save(trace, in: store).snapshot.entries.isEmpty)
        #expect(!FileManager.default.fileExists(atPath: root.path))
    }
}
