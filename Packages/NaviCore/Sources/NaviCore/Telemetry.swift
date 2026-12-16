import Foundation
import os

@MainActor
public final class Telemetry {
    public static let endpoint = URL(string: "https://navi-telemetry.navi-telemetry.workers.dev")!
    static let firstSend: Duration = .seconds(10)
    static let sendInterval: Duration = .seconds(3600)
    static let saveDelay: Duration = .seconds(2)

    private enum Key {
        static let sharing = "usage.share"
        static let name = "usage.name"
        static let asked = "usage.asked"
    }

    private let defaults: UserDefaults
    private let fileURL: URL
    private let session: URLSession
    private let endpoint: URL
    private var log: UsageLog
    private var generation = 0
    private var loop: Task<Void, Never>?
    private var pendingSave: Task<Void, Never>?
    private var isSending = false
    private let logger = Logger(subsystem: "com.donovanhiland.navi", category: "Usage")

    public init(
        directory: URL = Inbox.defaultDirectory, defaults: UserDefaults = .standard,
        session: URLSession = .shared, endpoint: URL = Telemetry.endpoint
    ) {
        self.defaults = defaults
        self.fileURL = directory.appending(path: "telemetry.json")
        self.session = session
        self.endpoint = endpoint
        if let data = try? Data(contentsOf: fileURL), let saved = try? JSONDecoder().decode(UsageLog.self, from: data) {
            log = saved
        } else {
            log = UsageLog()
        }
    }

    public var installID: UUID { log.installID }

    public var hasAsked: Bool {
        get { defaults.bool(forKey: Key.asked) }
        set { defaults.set(newValue, forKey: Key.asked) }
    }

    public var isSharing: Bool {
        get { defaults.object(forKey: Key.sharing) as? Bool ?? true }
        set {
            guard newValue != isSharing else { return }
            defaults.set(newValue, forKey: Key.sharing)
            if newValue {
                log.dirty = true
                save()
                startLoop(after: .zero)
            } else {
                loop?.cancel()
                loop = nil
                if hasAsked { forget() }
            }
        }
    }

    public var name: String {
        get { defaults.string(forKey: Key.name) ?? "" }
        set {
            let value = String(newValue.prefix(UsageLog.maxName))
            guard value != name else { return }
            defaults.set(value, forKey: Key.name)
            log.dirty = true
            scheduleSave()
        }
    }

    public func start(inbox: Inbox) {
        inbox.onAdd = { [weak self] kind in self?.record(UsageEvent.name(for: kind)) }
        record(UsageEvent.launch)
        if isSharing { startLoop(after: Self.firstSend) }
    }

    public func record(_ event: String, now: Date = .now) {
        guard isSharing else { return }
        log.record(event, on: UsageDay.string(for: now))
        generation &+= 1
        scheduleSave()
    }

    public func flush() {
        pendingSave?.cancel()
        pendingSave = nil
        save()
    }

    public func sendNow() async {
        guard isSharing, log.dirty, !isSending else { return }
        isSending = true
        defer { isSending = false }
        log.prune(keepingFrom: UsageDay.earliestKept(before: .now))
        let sentGeneration = generation
        let report = log.report(identity)
        do {
            try await post("v1/report", body: try JSONEncoder().encode(report))
            if generation == sentGeneration { log.dirty = false }
            save()
            logger.info("Usage sent for \(report.days.count) days")
        } catch {
            logger.error("Could not send usage: \(error.localizedDescription, privacy: .public)")
        }
    }

    public func fetchUsage() async throws -> UsageSummary {
        let (data, response) = try await session.data(from: endpoint.appending(path: "v1/usage"))
        guard (response as? HTTPURLResponse)?.statusCode == 200 else { throw URLError(.badServerResponse) }
        return try JSONDecoder().decode(UsageSummary.self, from: data)
    }

    var identity: UsageIdentity {
        let info = Bundle.main.infoDictionary
        let version = info?["CFBundleShortVersionString"] as? String ?? "0"
        let channel = Bundle.main.bundleIdentifier?.hasSuffix(".dev") == true ? "dev" : "release"
        let system = ProcessInfo.processInfo.operatingSystemVersion
        let os = system.patchVersion == 0
            ? "\(system.majorVersion).\(system.minorVersion)"
            : "\(system.majorVersion).\(system.minorVersion).\(system.patchVersion)"
        return UsageIdentity(name: name, platform: "mac", channel: channel, version: version, os: os)
    }

    private func startLoop(after delay: Duration) {
        loop?.cancel()
        loop = Task { @MainActor [weak self] in
            var wait = delay
            while !Task.isCancelled {
                try? await Task.sleep(for: wait)
                wait = Telemetry.sendInterval
                guard !Task.isCancelled, let self else { return }
                await self.sendNow()
            }
        }
    }

    private func forget() {
        let body = (try? JSONEncoder().encode(["install": log.installID.uuidString])) ?? Data()
        log = UsageLog(installID: log.installID)
        save()
        Task { @MainActor [weak self] in
            do {
                try await self?.post("v1/forget", body: body)
                self?.logger.info("Usage deleted from the server")
            } catch {
                self?.logger.error("Could not delete usage: \(error.localizedDescription, privacy: .public)")
            }
        }
    }

    private func post(_ path: String, body: Data) async throws {
        var request = URLRequest(url: endpoint.appending(path: path))
        request.httpMethod = "POST"
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        request.httpBody = body
        request.timeoutInterval = 20
        let (_, response) = try await session.data(for: request)
        guard let status = (response as? HTTPURLResponse)?.statusCode, (200..<300).contains(status) else {
            throw URLError(.badServerResponse)
        }
    }

    private func scheduleSave() {
        guard pendingSave == nil else { return }
        pendingSave = Task { @MainActor [weak self] in
            try? await Task.sleep(for: Self.saveDelay)
            guard !Task.isCancelled else { return }
            self?.pendingSave = nil
            self?.save()
        }
    }

    private func save() {
        do {
            try FileManager.default.createDirectory(
                at: fileURL.deletingLastPathComponent(), withIntermediateDirectories: true
            )
            try JSONEncoder().encode(log).write(to: fileURL, options: .atomic)
        } catch {
            logger.error("Could not save usage: \(error.localizedDescription, privacy: .public)")
        }
    }
}
