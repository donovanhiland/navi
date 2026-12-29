import Foundation
import Testing
@testable import NaviRecording

@Suite("QualityGovernor")
struct QualityGovernorTests {
    private func run(_ start: QualityGovernor, bytesPerFrame: Int, seconds: Double, from time: Double = 0) -> QualityGovernor {
        (0 ..< Int(seconds * 30)).reduce(start) { $0.adding(bytes: bytesPerFrame, at: time + Double($1) / 30) }
    }

    @Test func quietScreensStayAtFullQuality() {
        let governor = run(QualityGovernor(bitsPerSecond: 12_000_000), bytesPerFrame: 20_000, seconds: 20)
        #expect(governor.quantizer == QualityGovernor.moving)
    }

    @Test func aShortBurstKeepsItsQuality() {
        let governor = run(QualityGovernor(bitsPerSecond: 12_000_000), bytesPerFrame: 75_000, seconds: 1)
        #expect(governor.quantizer == QualityGovernor.moving)
    }

    @Test func steadyFootageIsHeldToTheBudget() {
        var governor = QualityGovernor(bitsPerSecond: 12_000_000)
        var bytes = 0
        for frame in 0 ..< 900 {
            let size = Int(400_000 * exp2((QualityGovernor.moving - governor.quantizer) / 6))
            bytes += size
            governor = governor.adding(bytes: size, at: Double(frame) / 30)
        }
        #expect(governor.quantizer > QualityGovernor.moving + 3)
        #expect(Double(bytes * 8) / 30 < 12_000_000)
    }

    @Test func qualityComesBackAfterFootageEnds() {
        let busy = run(QualityGovernor(bitsPerSecond: 12_000_000), bytesPerFrame: 300_000, seconds: 3)
        #expect(busy.quantizer > QualityGovernor.moving + 10)
        let calm = run(busy, bytesPerFrame: 1_000, seconds: 20, from: 3)
        #expect(calm.quantizer < QualityGovernor.moving + 0.5)
    }
}
