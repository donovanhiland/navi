import CoreMedia
import CoreVideo
import Foundation

enum AV1Format {
    private static let sequenceHeader: UInt8 = 1
    private static let temporalDelimiter: UInt8 = 2

    struct Level: Equatable {
        let profile: UInt8
        let index: UInt8
        let tier: UInt8
    }

    static func description(header: Data, width: Int, height: Int, color: [CFString: Any]) throws -> CMFormatDescription {
        guard let record = configurationRecord(header: header) else {
            throw RecordingError.smallFileFailed("the encoder gave no stream header")
        }
        let extensions = color.merging([
            kCMFormatDescriptionExtension_SampleDescriptionExtensionAtoms: ["av1C": record] as CFDictionary,
        ]) { _, new in new }
        var description: CMFormatDescription?
        let status = CMVideoFormatDescriptionCreate(
            allocator: nil, codecType: kCMVideoCodecType_AV1, width: Int32(width), height: Int32(height),
            extensions: extensions as CFDictionary, formatDescriptionOut: &description
        )
        guard status == noErr, let description else {
            throw RecordingError.smallFileFailed("the video format was refused (\(status))")
        }
        return description
    }

    static func configurationRecord(header: Data) -> Data? {
        guard let level = level(header: header) else { return nil }
        let chromaIsHalfSize: UInt8 = 0b1100
        return Data([0x81, level.profile << 5 | level.index, level.tier << 7 | chromaIsHalfSize, 0]) + header
    }

    static func level(header: Data) -> Level? {
        guard let unit = unit(in: header, at: header.startIndex), unit.type == sequenceHeader else { return nil }
        var bits = BitReader(header[unit.payload])
        guard let profile = bits.read(3), bits.read(1) != nil, let isReduced = bits.read(1) else { return nil }
        if isReduced == 1 {
            return bits.read(5).map { Level(profile: UInt8(profile), index: UInt8($0), tier: 0) }
        }
        guard bits.read(1) == 0, bits.read(1) != nil, bits.read(5) != nil, bits.read(12) != nil, let index = bits.read(5) else { return nil }
        let tier = index > 7 ? bits.read(1) ?? 0 : 0
        return Level(profile: UInt8(profile), index: UInt8(index), tier: UInt8(tier))
    }

    static func withoutTemporalDelimiter(_ packet: Data) -> Data {
        guard let first = unit(in: packet, at: packet.startIndex), first.type == temporalDelimiter else { return packet }
        return Data(packet[first.payload.upperBound...])
    }

    private static func unit(in data: Data, at start: Int) -> (type: UInt8, payload: Range<Int>)? {
        guard start < data.endIndex else { return nil }
        let first = data[start]
        guard first & 0b10 != 0 else { return nil }
        var position = start + (first & 0b100 != 0 ? 2 : 1)
        var length = 0
        var shift = 0
        while position < data.endIndex, shift < 35 {
            let byte = data[position]
            position += 1
            length |= Int(byte & 0x7F) << shift
            shift += 7
            if byte & 0x80 == 0 {
                guard position + length <= data.endIndex else { return nil }
                return (first >> 3 & 0b1111, position ..< position + length)
            }
        }
        return nil
    }

    private struct BitReader {
        private let bytes: [UInt8]
        private var position = 0

        init(_ data: Data) { bytes = Array(data) }

        mutating func read(_ count: Int) -> Int? {
            guard position + count <= bytes.count * 8 else { return nil }
            let value = (position ..< position + count).reduce(0) { value, index in
                let bit: UInt8 = (bytes[index / 8] >> UInt8(7 - index % 8)) & 1
                return value * 2 + Int(bit)
            }
            position += count
            return value
        }
    }
}

struct VideoColorTags {
    static let unspecified: Int32 = 2
    private static var keys: [CFString] { [
        kCMFormatDescriptionExtension_ColorPrimaries, kCMFormatDescriptionExtension_TransferFunction,
        kCMFormatDescriptionExtension_YCbCrMatrix, kCMFormatDescriptionExtension_ChromaLocationTopField,
        kCMFormatDescriptionExtension_ChromaLocationBottomField,
    ] }

    let extensions: [CFString: Any]
    let primaries: Int32
    let transfer: Int32
    let matrix: Int32

    init(_ source: CMFormatDescription?) {
        let found = Self.keys.compactMap { key in
            source.flatMap { CMFormatDescriptionGetExtension($0, extensionKey: key) }.map { (key, $0 as Any) }
        }
        extensions = Dictionary(uniqueKeysWithValues: found)
        func code(_ key: CFString, _ convert: (CFString?) -> Int32) -> Int32 {
            (source.flatMap { CMFormatDescriptionGetExtension($0, extensionKey: key) } as? String)
                .map { convert($0 as CFString) } ?? Self.unspecified
        }
        primaries = code(kCMFormatDescriptionExtension_ColorPrimaries, CVColorPrimariesGetIntegerCodePointForString)
        transfer = code(kCMFormatDescriptionExtension_TransferFunction, CVTransferFunctionGetIntegerCodePointForString)
        matrix = code(kCMFormatDescriptionExtension_YCbCrMatrix, CVYCbCrMatrixGetIntegerCodePointForString)
    }
}
