import Foundation
import Testing
@testable import NaviCore

private final class Updates {
    private(set) var state = UpdateRestart()

    init(waiting: Bool = true) {
        if waiting { state.updateIsWaiting() }
    }

    func replace() { state.updateIsWaiting() }
    func start() { state.installIsStarting() }
    func fail() { state.updateIsGone() }
    func idleCheck(_ status: UpdateRestart.Status) -> Bool { state.installsWhenIdle(status) }
    func choose(_ status: UpdateRestart.Status) -> Bool { state.installsForPerson(status) }
    func allowsQuit(_ status: UpdateRestart.Status) -> Bool { state.allowsQuit(status) }

    func installs(after statuses: UpdateRestart.Status...) -> Bool {
        statuses.map { idleCheck($0) }.last ?? false
    }
}

struct UpdateRestartTests {
    private func status(
        _ holds: [UpdateHold] = [], idle: TimeInterval? = UpdateRestart.idleNeeded, asleep: TimeInterval = 0,
        automatic: Bool = true
    ) -> UpdateRestart.Status {
        .init(holds: holds, secondsSinceInput: idle, secondsAsleep: asleep, installsAutomatically: automatic)
    }

    @Test func nothingHappensUntilAnUpdateWaits() {
        let updates = Updates(waiting: false)
        #expect(!updates.state.isWaiting)
        #expect(!updates.installs(after: status(), status()))
        #expect(!updates.choose(status()))
        #expect(Updates().state.isWaiting)
    }

    @Test func installsOnTheSecondQuietCheckInARow() {
        let updates = Updates()
        #expect(!updates.idleCheck(status()))
        #expect(updates.idleCheck(status()))
    }

    @Test func recentInputHoldsTheUpdateAndStartsTheCountAgain() {
        let active = status(idle: UpdateRestart.idleNeeded - 1)
        #expect(!Updates().installs(after: active, active))
        #expect(!Updates().installs(after: status(), active))
        #expect(!Updates().installs(after: status(), active, status()))
        #expect(Updates().installs(after: status(), active, status(), status()))
    }

    @Test(arguments: UpdateHold.allCases) func everyBusyReasonHoldsTheUpdate(_ hold: UpdateHold) {
        #expect(!Updates().installs(after: status([hold]), status([hold])))
        #expect(!Updates().installs(after: status(), status([hold])))
        #expect(!Updates().installs(after: status(), status([hold]), status()))
    }

    @Test(arguments: [nil, TimeInterval.nan, .infinity, -1]) func unknownIdleTimeCountsAsBusy(_ idle: TimeInterval?) {
        #expect(!Updates().installs(after: status(idle: idle), status(idle: idle)))
    }

    @Test func unknownStatusNeverInstallsByItself() {
        #expect(!Updates().installs(after: .unknown, .unknown))
    }

    @Test func aMacThatSleptBetweenChecksStartsTheCountAgain() {
        #expect(!Updates().installs(after: status(asleep: 0), status(asleep: 3600)))
        #expect(Updates().installs(after: status(asleep: 0), status(asleep: 3600), status(asleep: 3600)))
    }

    @Test func automaticUpdatesOffLeavesOnlyTheMenuItem() {
        let off = status(automatic: false)
        let updates = Updates()
        #expect(!updates.installs(after: off, off))
        #expect(updates.state.isWaiting)
        #expect(updates.choose(off))
    }

    @Test(arguments: UpdateHold.allCases) func aPersonIsHeldBackOnlyByWorkThatWouldBeLost(_ hold: UpdateHold) {
        let losesWork: Set<UpdateHold> = [.recording, .dictation, .editing, .capture, .saving]
        let updates = Updates()
        #expect(updates.choose(status([hold], idle: 0)) == !losesWork.contains(hold))
        #expect((hold.reason != nil) == losesWork.contains(hold))
    }

    @Test func workHoldIsFoundBehindOtherHolds() {
        #expect(status([.card, .window, .recording]).workHold == .recording)
        #expect(status([.card, .window]).workHold == nil)
    }

    @Test func aPersonComingBackBeforeTheQuitStopsAnIdleRestart() {
        let updates = Updates()
        _ = updates.idleCheck(status())
        #expect(updates.idleCheck(status()))
        #expect(!updates.allowsQuit(status(idle: 0)))
        #expect(updates.state.isWaiting)
        #expect(!updates.idleCheck(status()))
        #expect(updates.idleCheck(status()))
        #expect(updates.allowsQuit(status()))
    }

    @Test func aRecordingStartedBeforeTheQuitStopsAChosenRestart() {
        let updates = Updates()
        #expect(updates.choose(status(idle: 0)))
        #expect(!updates.allowsQuit(status([.recording], idle: 0)))
        #expect(updates.choose(status([.card], idle: 0)))
        #expect(updates.allowsQuit(status([.card], idle: 0)))
    }

    @Test func anInstallFromSparklesOwnWindowWaitsForWorkToo() {
        let updates = Updates(waiting: false)
        updates.start()
        #expect(!updates.allowsQuit(status([.recording], idle: 0)))
        #expect(!updates.allowsQuit(status([.saving], idle: 0)))
        #expect(updates.allowsQuit(status([.window], idle: 0)))
    }

    @Test func aStartingInstallKeepsTheIdleRules() {
        let updates = Updates()
        #expect(updates.installs(after: status(), status()))
        updates.start()
        #expect(!updates.allowsQuit(status([.card])))
    }

    @Test func anOrdinaryQuitIsNeverStopped() {
        let updates = Updates()
        #expect(updates.allowsQuit(status([.recording], idle: 0)))
        #expect(updates.allowsQuit(.unknown))
    }

    @Test func aNewerUpdateReplacesTheWaitingOneAndStartsTheCountAgain() {
        let updates = Updates()
        _ = updates.idleCheck(status())
        updates.replace()
        #expect(updates.state.isWaiting)
        #expect(!updates.idleCheck(status()))
        #expect(updates.idleCheck(status()))
    }

    @Test func anUpdateThatFailsStopsWaitingAndAPersonsRequestIsKnown() {
        let idle = Updates()
        _ = idle.installs(after: status(), status())
        #expect(!idle.state.personAsked)
        idle.fail()
        #expect(!idle.state.isWaiting)

        let chosen = Updates()
        _ = chosen.choose(status())
        #expect(chosen.state.personAsked)
        chosen.fail()
        #expect(!chosen.state.isWaiting)
        #expect(chosen.allowsQuit(status([.recording])))
    }
}
