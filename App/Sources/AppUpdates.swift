import AppKit
import NaviCore
import Sparkle
import os

@MainActor
final class AppUpdates: NSObject, SPUUpdaterDelegate {
    var holds: @MainActor () -> [UpdateHold] = { [.unknown] }
    var onProblem: @MainActor (String) -> Void = { _ in }

    private var controller: SPUStandardUpdaterController?
    private var restart = UpdateRestart()
    private var install: (() -> Void)?
    private var idleChecks: Task<Void, Never>?
    private let logger = Logger(subsystem: "com.donovanhiland.navi", category: "Updates")

    override init() {
        super.init()
        #if DEBUG
        let starts = false
        #else
        let starts = true
        #endif
        controller = SPUStandardUpdaterController(startingUpdater: starts, updaterDelegate: self, userDriverDelegate: nil)
    }

    var isWaiting: Bool { restart.isWaiting }

    var workHold: UpdateHold? { status.workHold }

    func checkForUpdates() { controller?.checkForUpdates(nil) }

    func restartToUpdate() {
        let status = status
        guard restart.installsForPerson(status) else {
            if let reason = status.workHold?.reason { onProblem(reason) }
            return
        }
        logger.info("Restarting to update: chosen from Navi")
        install?()
    }

    func shouldTerminate() -> NSApplication.TerminateReply {
        guard Self.isQuitRequestFromAnotherApp else { return .terminateNow }
        let status = status
        let personAsked = restart.personAsked
        guard !restart.allowsQuit(status) else { return .terminateNow }
        logger.info("Restart to update put off: Navi is in use again")
        if personAsked, let reason = status.workHold?.reason { onProblem(reason) }
        return .terminateCancel
    }

    func updater(
        _ updater: SPUUpdater, willInstallUpdateOnQuit item: SUAppcastItem,
        immediateInstallationBlock immediateInstallHandler: @escaping () -> Void
    ) -> Bool {
        logger.info("Update \(item.displayVersionString, privacy: .public) is waiting")
        restart.updateIsWaiting()
        install = immediateInstallHandler
        watchForIdle()
        return true
    }

    func updater(_ updater: SPUUpdater, willInstallUpdate item: SUAppcastItem) {
        restart.installIsStarting()
    }

    func updater(_ updater: SPUUpdater, didFinishUpdateCycleFor updateCheck: SPUUpdateCheck, error: (any Error)?) {
        idleChecks?.cancel()
        idleChecks = nil
        install = nil
        if restart.isWaiting, restart.personAsked { onProblem("Navi could not install the update") }
        restart.updateIsGone()
    }

    private func watchForIdle() {
        idleChecks?.cancel()
        idleChecks = Task { [weak self] in
            while true {
                try? await Task.sleep(for: UpdateRestart.checkInterval)
                guard !Task.isCancelled, let self else { return }
                guard restart.installsWhenIdle(status) else { continue }
                logger.info("Restarting to update: Navi is idle")
                install?()
            }
        }
    }

    private var status: UpdateRestart.Status {
        guard let updater = controller?.updater else { return .unknown }
        return .init(
            holds: holds(), secondsSinceInput: Self.secondsSinceInput, secondsAsleep: Self.secondsAsleep,
            installsAutomatically: updater.automaticallyChecksForUpdates && updater.automaticallyDownloadsUpdates
        )
    }

    private static var secondsSinceInput: TimeInterval? {
        guard let anyInput = CGEventType(rawValue: ~0) else { return nil }
        return CGEventSource.secondsSinceLastEventType(.combinedSessionState, eventType: anyInput)
    }

    private static var secondsAsleep: TimeInterval {
        let awake = clock_gettime_nsec_np(CLOCK_UPTIME_RAW)
        let total = clock_gettime_nsec_np(CLOCK_MONOTONIC_RAW)
        return (Double(total) - Double(awake)) / 1_000_000_000
    }

    private static var isQuitRequestFromAnotherApp: Bool {
        guard let event = NSAppleEventManager.shared().currentAppleEvent,
              event.eventClass == kCoreEventClass, event.eventID == kAEQuitApplication
        else { return false }
        return event.attributeDescriptor(forKeyword: kAEQuitReason) == nil
    }
}
