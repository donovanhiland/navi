import Foundation

public enum UpdateHold: CaseIterable, Sendable {
    case recording, dictation, editing, capture, saving
    case question, window, card, pin, model, unknown

    public var losesWork: Bool { reason != nil }

    public var reason: String? {
        switch self {
        case .recording: "Finish the recording first"
        case .dictation: "Finish dictating first"
        case .editing: "Close the open editor first"
        case .capture: "Finish the capture first"
        case .saving: "Navi is still saving"
        case .question, .window, .card, .pin, .model, .unknown: nil
        }
    }
}

public struct UpdateRestart: Sendable {
    public struct Status: Sendable {
        public var holds: [UpdateHold]
        public var secondsSinceInput: TimeInterval?
        public var secondsAsleep: TimeInterval
        public var installsAutomatically: Bool

        public init(
            holds: [UpdateHold], secondsSinceInput: TimeInterval?, secondsAsleep: TimeInterval,
            installsAutomatically: Bool
        ) {
            self.holds = holds
            self.secondsSinceInput = secondsSinceInput
            self.secondsAsleep = secondsAsleep
            self.installsAutomatically = installsAutomatically
        }

        public static let unknown = Status(
            holds: [.unknown], secondsSinceInput: nil, secondsAsleep: 0, installsAutomatically: false
        )

        public var workHold: UpdateHold? { holds.first(where: \.losesWork) }

        var isQuiet: Bool {
            guard installsAutomatically, holds.isEmpty, let secondsSinceInput else { return false }
            return secondsSinceInput.isFinite && secondsSinceInput >= UpdateRestart.idleNeeded
        }
    }

    private enum Trigger { case idle, person }

    public static let idleNeeded: TimeInterval = 5 * 60
    public static let checkInterval: Duration = .seconds(60)

    public private(set) var isWaiting = false
    private var secondsAsleepWhenQuiet: TimeInterval?
    private var trigger: Trigger?

    public init() {}

    public var personAsked: Bool { trigger == .person }

    public mutating func updateIsWaiting() {
        self = UpdateRestart()
        isWaiting = true
    }

    public mutating func updateIsGone() { self = UpdateRestart() }

    public mutating func installsWhenIdle(_ status: Status) -> Bool {
        guard isWaiting, status.isQuiet else {
            secondsAsleepWhenQuiet = nil
            return false
        }
        let before = secondsAsleepWhenQuiet
        secondsAsleepWhenQuiet = status.secondsAsleep
        guard let before, abs(status.secondsAsleep - before) < 1 else { return false }
        trigger = .idle
        return true
    }

    public mutating func installsForPerson(_ status: Status) -> Bool {
        guard isWaiting, status.workHold == nil else { return false }
        trigger = .person
        return true
    }

    public mutating func installIsStarting() {
        if trigger == nil { trigger = .person }
    }

    public mutating func allowsQuit(_ status: Status) -> Bool {
        let allowed = switch trigger {
        case .idle: status.isQuiet
        case .person: status.workHold == nil
        case nil: true
        }
        if !allowed {
            if trigger == .idle { trigger = nil }
            secondsAsleepWhenQuiet = nil
        }
        return allowed
    }
}
