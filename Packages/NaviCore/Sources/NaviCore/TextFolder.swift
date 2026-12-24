import Foundation
import os

final class TextFolder {
    private enum Flag {
        static let known: UInt64 = 1 << 63
        static let unsupported: UInt64 = 1 << 62
        static let mark: UInt64 = 1 << 61
        static let dropsMarks: UInt64 = 1 << 60
        static let keepsMarks: UInt64 = 1 << 59
        static let onlyDropped: UInt64 = 1 << 58
    }

    private static let tableSize = 0x20000
    private static let droppingBases = ["a", "я", "α", " "].map { (text: $0, folded: system($0)) }
    private static let keepingBases = ["ب", "न", "か", "日", "😀"].map { (text: $0, folded: system($0)) }
    private static let probeMarks = ["\u{64E}", "\u{94D}", "\u{FE0F}"]

    private let table: UnsafeMutablePointer<UInt64>

    init() {
        table = calloc(Self.tableSize, MemoryLayout<UInt64>.stride)!.assumingMemoryBound(to: UInt64.self)
    }

    deinit { free(table) }

    private struct Pool: @unchecked Sendable {
        var idle: [TextFolder] = []
    }

    private static let pool = OSAllocatedUnfairLock(initialState: Pool())
    private static let poolLimit = max(ProcessInfo.processInfo.activeProcessorCount, 1)

    static func fold(_ bytes: UnsafeBufferPointer<UInt8>) -> [UInt8]? {
        let folder = pool.withLockUnchecked { $0.idle.popLast() } ?? TextFolder()
        defer {
            pool.withLockUnchecked { if $0.idle.count < poolLimit { $0.idle.append(folder) } }
        }
        return folder.fold(bytes)
    }

    static func system(_ string: String) -> String {
        string.folding(options: [.caseInsensitive, .diacriticInsensitive, .widthInsensitive], locale: nil)
    }

    private func fold(_ bytes: UnsafeBufferPointer<UInt8>) -> [UInt8]? {
        guard let source = bytes.baseAddress else { return [] }
        let count = bytes.count
        let output = UnsafeMutablePointer<UInt8>.allocate(capacity: count * 2 + 16)
        defer { output.deallocate() }
        var index = 0
        var written = 0
        var marks: UInt64 = 0
        var lastClass: UInt64 = 0
        while index < count {
            if index + 16 <= count {
                let chunk = UnsafeRawPointer(source + index).loadUnaligned(as: SIMD16<UInt8>.self)
                if chunk.max() < 0x80 {
                    let isUpper = (chunk &- 65) .< 26
                    let lowered = chunk.replacing(with: chunk | 0x20, where: isUpper)
                    UnsafeMutableRawPointer(output + written).storeBytes(of: lowered, as: SIMD16<UInt8>.self)
                    index += 16
                    written += 16
                    marks = source[index - 1] == 0 ? 0 : Flag.dropsMarks
                    continue
                }
            }
            let lead = source[index]
            if lead < 0x80 {
                output[written] = (lead &- 65) < 26 ? lead | 0x20 : lead
                index += 1
                written += 1
                marks = lead == 0 ? 0 : Flag.dropsMarks
                continue
            }
            let length = lead < 0xE0 ? 2 : lead < 0xF0 ? 3 : 4
            guard index + length <= count else { return nil }
            var value: UInt32
            switch length {
            case 2: value = UInt32(lead & 0x1F)
            case 3: value = UInt32(lead & 0x0F)
            default: value = UInt32(lead & 0x07)
            }
            for offset in 1..<length { value = value << 6 | UInt32(source[index + offset] & 0x3F) }
            index += length
            guard value < Self.tableSize else { return nil }
            var entry = table[Int(value)]
            if entry == 0 {
                entry = Self.entry(for: value)
                table[Int(value)] = entry
            }
            if entry & Flag.unsupported != 0 { return nil }
            if entry & Flag.mark != 0 {
                if marks == Flag.dropsMarks { continue }
                let combiningClass = (entry >> 40) & 0xFF
                if marks == 0 || entry & Flag.onlyDropped != 0 || combiningClass < lastClass { return nil }
                lastClass = combiningClass
            } else {
                lastClass = 0
                marks = entry & (Flag.dropsMarks | Flag.keepsMarks)
            }
            UnsafeMutableRawPointer(output + written).storeBytes(of: UInt32(truncatingIfNeeded: entry), as: UInt32.self)
            written += Int((entry >> 32) & 0x7)
        }
        return Array(UnsafeBufferPointer(start: output, count: written))
    }

    private static func entry(for value: UInt32) -> UInt64 {
        let unsupported = Flag.known | Flag.unsupported
        guard let scalar = Unicode.Scalar(value), !dependsOnNeighbors(value) else { return unsupported }
        if foldsToItself(value) { return Flag.known | Flag.keepsMarks | packed(Array(String(scalar).utf8)) }
        let text = String(scalar)
        if scalar.properties.isGraphemeExtend || scalar.properties.isEmojiModifier {
            guard droppingBases.allSatisfy({ drops(text, after: $0.text, folded: $0.folded) }) else { return unsupported }
            let kept = !(0x20D0...0x20FF).contains(value) && keepingBases.allSatisfy { keeps(text, after: $0.text, folded: $0.folded) }
            let combiningClass = UInt64(scalar.properties.canonicalCombiningClass.rawValue) << 40
            return Flag.known | Flag.mark | combiningClass | packed(Array(text.utf8)) | (kept ? 0 : Flag.onlyDropped)
        }
        let folded = system(text)
        let bytes = Array(folded.utf8)
        guard (1...4).contains(bytes.count) else { return unsupported }
        var entry = Flag.known | packed(bytes)
        if probeMarks.allSatisfy({ drops($0, after: text, folded: folded) }) {
            entry |= Flag.dropsMarks
        } else if probeMarks.allSatisfy({ keeps($0, after: text, folded: folded) }) {
            entry |= Flag.keepsMarks
        }
        return entry
    }

    private static func drops(_ mark: String, after base: String, folded: String) -> Bool {
        system(base + mark).utf8.elementsEqual(folded.utf8)
    }

    private static func keeps(_ mark: String, after base: String, folded: String) -> Bool {
        system(base + mark).utf8.elementsEqual((folded + mark).utf8)
    }

    private static func packed(_ bytes: [UInt8]) -> UInt64 {
        bytes.enumerated().reduce(UInt64(bytes.count) << 32) { $0 | UInt64($1.element) << (8 * $1.offset) }
    }

    private static func foldsToItself(_ value: UInt32) -> Bool {
        switch value {
        case 0x3400...0x4DBF, 0x4E00...0x9FFF, 0xAC00...0xD7A3: true
        default: false
        }
    }

    private static func dependsOnNeighbors(_ value: UInt32) -> Bool {
        switch value {
        case 0x1100...0x11FF, 0xA960...0xA97F, 0xD7B0...0xD7FF, 0xFF9E...0xFF9F: true
        default: false
        }
    }
}
