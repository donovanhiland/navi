import Foundation
import Testing
@testable import NaviCore

struct TextFolderTests {
    private func fast(_ text: String) -> [UInt8]? {
        var text = text
        return text.withUTF8 { TextFolder.fold($0) }
    }

    private func agrees(_ text: String) -> Bool {
        guard let folded = fast(text) else { return true }
        return folded.elementsEqual(TextFolder.system(text).utf8)
    }

    private func hex(_ text: String) -> String {
        text.unicodeScalars.map { String($0.value, radix: 16) }.joined(separator: " ")
    }

    @Test(arguments: [
        "Привет, МИР! Отчёт и ёлка", "日本語のテキスト、ガギグ。ＡＢＣ１２３", "مرحبا العالم مَرْحَبًا", "नमस्ते दुनिया फ़ाइल परियोजना",
        "😀 👍🏽 ❤️ 👨‍👩‍👧 🇧🇷", "Reunião de AVALIAÇÃO às 10", "Reunião às 10, й".decomposedStringWithCanonicalMapping,
        "Straße ŉ ﬁ İstanbul ΣΊΣΥΦΟΣ", "it’s “quoted” – and… 5 €", "한국어 텍스트", "Tiếng Việt", "สวัสดีครับ",
    ])
    func everydayTextTakesTheFastPathAndMatchesTheSystemFold(text: String) throws {
        let folded = try #require(fast(text))
        #expect(String(decoding: folded, as: UTF8.self) == TextFolder.system(text))
        #expect(folded.elementsEqual(TextFolder.system(text).utf8))
    }

    @Test(arguments: ["\u{301}abc", "\u{64E}ب", "日\u{301}\u{301}", "a\u{0}\u{301}", "日\u{591}\u{64E}", "1\u{FE0F}\u{20E3} 日\u{20E3}", "ｶﾞ", "\u{1112}\u{1161}\u{11AB}", "𠀋"])
    func textThatDependsOnItsNeighborsIsLeftToTheSystem(text: String) {
        #expect(fast(text) == nil)
        #expect(SearchCache.fold(text).elementsEqual(TextFolder.system(text).utf8))
    }

    @Test func everyScalarMatchesTheSystemFold() {
        var wrong: [String] = []
        for value in UInt32(0)..<0x20000 {
            guard let scalar = Unicode.Scalar(value) else { continue }
            for text in ["Aй\(scalar)B", "日\(scalar)\u{64E}ب", "\(scalar)\u{301}a", "न\u{94D}\(scalar)é"] where !agrees(text) {
                wrong.append(hex(text))
            }
        }
        #expect(wrong.isEmpty, "\(wrong.count): \(wrong.prefix(20))")
    }

    @Test func randomTextMatchesTheSystemFold() {
        var state: UInt64 = 11
        func next(_ bound: Int) -> Int {
            state = state &* 6_364_136_223_846_793_005 &+ 1_442_695_040_888_963_407
            return Int((state >> 33) % UInt64(bound))
        }
        let blocks: [Range<Int>] = [
            0x20..<0x7F, 0x00..<0x100, 0xA0..<0x250, 0x300..<0x370, 0x370..<0x530, 0x590..<0x780, 0x900..<0xE80,
            0x1100..<0x1200, 0x1E00..<0x2070, 0x20D0..<0x2100, 0x2100..<0x2C00, 0x3000..<0x3400, 0xAC00..<0xD7B0,
            0xF900..<0x10000, 0x1F000..<0x1FB00, 0x80..<0x20000,
        ]
        let rounds = Int(ProcessInfo.processInfo.environment["NAVI_FOLD_ROUNDS"] ?? "") ?? 20_000
        var wrong: [String] = []
        for _ in 0..<rounds {
            var scalars = String.UnicodeScalarView()
            let mixed = next(2) == 0
            let block = blocks[next(blocks.count)]
            for _ in 0..<(1 + next(24)) {
                let range = mixed ? blocks[next(blocks.count)] : next(5) == 0 ? blocks[3] : block
                if let scalar = Unicode.Scalar(UInt32(range.lowerBound + next(range.count))) { scalars.append(scalar) }
            }
            let text = String(scalars)
            if !agrees(text) { wrong.append(hex(text)) }
        }
        #expect(wrong.isEmpty, "\(wrong.count): \(wrong.prefix(20))")
    }

    @Test func foldingOnManyThreadsGivesTheSameKeys() {
        let texts = (0..<400).map { "Reunião \($0) отчёт 日本語 नमस्ते 😀 " + String(UnicodeScalar(0x400 + $0 % 256)!) }
        let expected = texts.map { Array(TextFolder.system($0).utf8) }
        nonisolated(unsafe) var matches = [Bool](repeating: false, count: texts.count)
        matches.withUnsafeMutableBufferPointer { buffer in
            nonisolated(unsafe) let slots = buffer
            DispatchQueue.concurrentPerform(iterations: texts.count) { slots[$0] = SearchCache.fold(texts[$0]) == expected[$0] }
        }
        #expect(matches.allSatisfy { $0 })
    }
}
