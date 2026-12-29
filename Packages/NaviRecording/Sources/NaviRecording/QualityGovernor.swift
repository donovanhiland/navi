struct QualityGovernor: Equatable {
    static let still = 18.0
    static let coarsest = 44.0
    static let budgetShare = 0.85
    static let burstSeconds = 2.0
    static let easyPressure = 0.5
    static let pressureRange = 1.5
    static let reaction = 0.25

    let bitsPerSecond: Double
    let moving: Double
    private(set) var quantizer: Double
    private(set) var debt = 0.0
    private var lastTime: Double?

    static func movingQuantizer(framesPerSecond: Int) -> Double { framesPerSecond > 30 ? 19 : 21 }

    init(bitsPerSecond: Double, framesPerSecond: Int) {
        moving = Self.movingQuantizer(framesPerSecond: framesPerSecond)
        quantizer = moving
        self.bitsPerSecond = bitsPerSecond * Self.budgetShare
    }

    func adding(bytes: Int, at time: Double) -> QualityGovernor {
        var next = self
        let elapsed = max(time - (lastTime ?? time), 0)
        next.lastTime = max(time, lastTime ?? time)
        next.debt = max(debt - elapsed * bitsPerSecond, 0) + Double(bytes * 8)
        let pressure = next.debt / (bitsPerSecond * Self.burstSeconds)
        let target = moving + (Self.coarsest - moving) * min(max(pressure - Self.easyPressure, 0) / Self.pressureRange, 1)
        next.quantizer = quantizer + (target - quantizer) * Self.reaction
        return next
    }
}
