import CoreVideo
import Foundation
import Metal
import VideoToolbox
import Testing
@testable import NaviRecording

@Suite("ChromaConverter", .enabled(if: MTLCreateSystemDefaultDevice() != nil))
struct ChromaConverterTests {
    static let side = 64

    private static func striped(_ ink: SIMD3<Double>, on paper: SIMD3<Double>) -> CVPixelBuffer {
        let buffer = ScreenSample.buffer(width: side, height: side)
        CVPixelBufferLockBaseAddress(buffer, [])
        let base = CVPixelBufferGetBaseAddress(buffer)!.assumingMemoryBound(to: UInt8.self)
        for y in 0 ..< side {
            for x in 0 ..< side {
                let color = x % 5 == 0 ? ink : paper
                let at = y * CVPixelBufferGetBytesPerRow(buffer) + x * 4
                for channel in 0 ..< 3 { base[at + channel] = UInt8(color[2 - channel]) }
                base[at + 3] = 255
            }
        }
        CVPixelBufferUnlockBaseAddress(buffer, [])
        return buffer
    }

    private static func shown(_ buffer: CVPixelBuffer, x: Int, y: Int) -> SIMD3<Double> {
        let luma = CVPixelBufferGetBaseAddressOfPlane(buffer, 0)!.assumingMemoryBound(to: UInt8.self)
        let chroma = CVPixelBufferGetBaseAddressOfPlane(buffer, 1)!.assumingMemoryBound(to: UInt8.self)
        let lumaRow = CVPixelBufferGetBytesPerRowOfPlane(buffer, 0), chromaRow = CVPixelBufferGetBytesPerRowOfPlane(buffer, 1)
        func sample(_ channel: Int) -> Double {
            let row = min(y / 2, side / 2 - 1) * chromaRow
            let left = Double(chroma[row + x / 2 * 2 + channel])
            let right = Double(chroma[row + min((x + 1) / 2, side / 2 - 1) * 2 + channel])
            return ((left + right) / 2 - 128) / 224
        }
        let bright = (Double(luma[y * lumaRow + x]) - 16) / 219
        let red = bright + 1.5748 * sample(1), blue = bright + 1.8556 * sample(0)
        let green = (bright - 0.2126 * red - 0.0722 * blue) / 0.7152
        return (SIMD3(red, green, blue) * 255).clamped(lowerBound: .zero, upperBound: SIMD3(repeating: 255))
    }

    private static func error(_ converted: CVPixelBuffer, ink: SIMD3<Double>, paper: SIMD3<Double>) -> Double {
        CVPixelBufferLockBaseAddress(converted, .readOnly)
        defer { CVPixelBufferUnlockBaseAddress(converted, .readOnly) }
        var total = 0.0
        for y in 8 ..< side - 8 {
            for x in 8 ..< side - 8 {
                let miss = shown(converted, x: x, y: y) - (x % 5 == 0 ? ink : paper)
                total += (miss * miss).sum()
            }
        }
        return (total / Double((side - 16) * (side - 16) * 3)).squareRoot()
    }

    private static func plain(_ source: CVPixelBuffer) throws -> CVPixelBuffer {
        var output: CVPixelBuffer?, session: VTPixelTransferSession?
        CVPixelBufferCreate(nil, side, side, kCVPixelFormatType_420YpCbCr8BiPlanarVideoRange, nil, &output)
        VideoColor.tag(output!)
        VTPixelTransferSessionCreate(allocator: nil, pixelTransferSessionOut: &session)
        #expect(VTPixelTransferSessionTransferImage(session!, from: source, to: output!) == noErr)
        return output!
    }

    @Test(arguments: [
        (SIMD3(255.0, 59, 48), SIMD3(13.0, 17, 23)), (SIMD3(59.0, 130, 246), SIMD3(13.0, 17, 23)),
        (SIMD3(207.0, 34, 46), SIMD3(255.0, 255, 255)), (SIMD3(130.0, 80, 223), SIMD3(255.0, 255, 255)),
    ])
    func thinColoredTextIsCloserThanAPlainConversion(ink: SIMD3<Double>, paper: SIMD3<Double>) throws {
        let source = Self.striped(ink, on: paper)
        let converter = try #require(ChromaConverter(width: Self.side, height: Self.side))
        let ours = Self.error(try #require(converter.convert(source)).buffer, ink: ink, paper: paper)
        let plain = Self.error(try Self.plain(source), ink: ink, paper: paper)
        #expect(ours < plain * 0.95, "ours \(ours), plain \(plain)")
    }

    @Test func grayStaysGray() throws {
        let gray = SIMD3(119.0, 119, 119)
        let converter = try #require(ChromaConverter(width: Self.side, height: Self.side))
        let output = try #require(converter.convert(Self.striped(gray, on: gray)))
        #expect(Self.error(output.buffer, ink: gray, paper: gray) < 1)
    }

    @Test func theSameScreenTwiceIsNotAChange() throws {
        let paper = SIMD3(255.0, 255, 255)
        let converter = try #require(ChromaConverter(width: Self.side, height: Self.side))
        let first = try #require(converter.convert(Self.striped(.zero, on: paper)))
        #expect(first.isChanged)
        #expect(try #require(converter.convert(Self.striped(.zero, on: paper), after: first.buffer)).isChanged == false)
        let faint = SIMD3(3.0, 0, 0)
        #expect(try #require(converter.convert(Self.striped(faint, on: paper), after: first.buffer)).isChanged)
    }

    @Test func aFrameOfAnotherSizeIsRefused() throws {
        let converter = try #require(ChromaConverter(width: 32, height: 32))
        #expect(converter.convert(Self.striped(.zero, on: .zero)) == nil)
    }
}
