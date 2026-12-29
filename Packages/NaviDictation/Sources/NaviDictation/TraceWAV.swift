import Foundation

enum TraceWAV {
    private static let template: [UInt8] = [
        82, 73, 70, 70, 0, 0, 0, 0, 87, 65, 86, 69, 102, 109, 116, 32,
        16, 0, 0, 0, 1, 0, 1, 0, 128, 62, 0, 0, 0, 125, 0, 0, 2, 0, 16, 0,
        100, 97, 116, 97, 0, 0, 0, 0,
    ]

    static func encode(_ samples: [Float]) throws -> Data {
        guard samples.count <= (Int(UInt32.max) - 36) / 2 else { throw DictationTrace.Invalid.bundle }
        var data = Data(count: 44 + samples.count * 2)
        data.withUnsafeMutableBytes { (bytes: UnsafeMutableRawBufferPointer) in
            for (index, byte) in template.enumerated() { bytes[index] = byte }
            for (index, value) in [(4, dataSize(samples.count) + 36), (40, dataSize(samples.count))] {
                for byte in 0..<4 { bytes[index + byte] = UInt8(truncatingIfNeeded: value >> (8 * byte)) }
            }
            for (index, sample) in samples.enumerated() {
                let rounded = ((sample.isNaN ? 0 : Double(sample)) * 32768).rounded()
                let pcm = Int16(max(-32768, min(32767, rounded)))
                bytes[44 + index * 2] = UInt8(truncatingIfNeeded: pcm)
                bytes[45 + index * 2] = UInt8(truncatingIfNeeded: pcm >> 8)
            }
        }
        return data
    }

    private static func dataSize(_ sampleCount: Int) -> Int { sampleCount * 2 }

    static func validate(header: Data, size: Int, sampleCount: Int) throws {
        guard header.count == 44, size >= 44, size - 8 <= UInt32.max,
              sampleCount == (size - 44) / 2, size.isMultiple(of: 2)
        else { throw DictationTrace.Invalid.bundle }
        for (index, byte) in template.enumerated() where !(4..<8).contains(index) && !(40..<44).contains(index) {
            guard header[header.startIndex + index] == byte else { throw DictationTrace.Invalid.bundle }
        }
        for (index, value) in [(4, size - 8), (40, size - 44)] {
            for byte in 0..<4 {
                guard header[header.startIndex + index + byte] == UInt8(truncatingIfNeeded: value >> (8 * byte))
                else { throw DictationTrace.Invalid.bundle }
            }
        }
    }

    static func read(_ data: Data, sampleCount: Int) throws -> [Int16] {
        try validate(header: data.prefix(44), size: data.count, sampleCount: sampleCount)
        return data.dropFirst(44).withUnsafeBytes { bytes in
            (0..<sampleCount).map { Int16(littleEndian: bytes.loadUnaligned(fromByteOffset: $0 * 2, as: Int16.self)) }
        }
    }
}
