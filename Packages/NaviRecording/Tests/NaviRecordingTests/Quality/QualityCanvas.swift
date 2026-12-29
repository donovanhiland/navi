import AppKit
import CoreText
import CoreVideo

struct QualityCanvas {
    let width: Int
    let height: Int
    let context: CGContext

    init(width: Int, height: Int) {
        self.width = width
        self.height = height
        context = CGContext(
            data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: width * 4,
            space: CGColorSpace(name: CGColorSpace.sRGB)!,
            bitmapInfo: CGImageAlphaInfo.noneSkipFirst.rawValue | CGBitmapInfo.byteOrder32Little.rawValue
        )!
        context.setShouldSmoothFonts(false)
        context.interpolationQuality = .none
    }

    var byteCount: Int { width * height * 4 }
    var bytes: UnsafeMutableRawPointer { context.data! }
    var image: CGImage { context.makeImage()! }

    static func color(_ hex: Int) -> CGColor {
        CGColor(
            srgbRed: CGFloat(hex >> 16 & 255) / 255, green: CGFloat(hex >> 8 & 255) / 255,
            blue: CGFloat(hex & 255) / 255, alpha: 1
        )
    }

    func fill(_ rect: CGRect, _ hex: Int) {
        context.setFillColor(Self.color(hex))
        context.fill(flip(rect))
    }

    func round(_ rect: CGRect, radius: CGFloat, _ hex: Int, shadow: Bool = false) {
        context.saveGState()
        if shadow {
            context.setShadow(offset: CGSize(width: 0, height: -24), blur: 70, color: CGColor(gray: 0, alpha: 0.45))
        }
        context.setFillColor(Self.color(hex))
        context.addPath(CGPath(roundedRect: flip(rect), cornerWidth: radius, cornerHeight: radius, transform: nil))
        context.fillPath()
        context.restoreGState()
    }

    func text(_ string: String, x: CGFloat, y: CGFloat, size: CGFloat, _ hex: Int, mono: Bool = false) {
        let font = mono
            ? NSFont.monospacedSystemFont(ofSize: size, weight: .regular)
            : NSFont.systemFont(ofSize: size)
        let line = CTLineCreateWithAttributedString(NSAttributedString(
            string: string, attributes: [.font: font, .foregroundColor: NSColor(cgColor: Self.color(hex))!]
        ))
        context.textPosition = CGPoint(x: x, y: CGFloat(height) - y - size)
        CTLineDraw(line, context)
    }

    func draw(_ image: CGImage, x: CGFloat, y: CGFloat) {
        context.draw(image, in: flip(CGRect(x: x, y: y, width: CGFloat(image.width), height: CGFloat(image.height))))
    }

    func copyRows(from source: QualityCanvas, sourceRow: Int, to row: Int, count: Int, x: Int = 0) {
        for index in 0 ..< count where row + index < height && sourceRow + index < source.height {
            memcpy(
                bytes + (row + index) * width * 4 + x * 4,
                source.bytes + (sourceRow + index) * source.width * 4,
                min(source.width, width - x) * 4
            )
        }
    }

    func pointer(x: CGFloat, y: CGFloat) {
        let points: [(CGFloat, CGFloat)] = [(0, 0), (0, 34), (8, 27), (14, 40), (20, 37), (14, 25), (25, 25)]
        let path = CGMutablePath()
        path.addLines(between: points.map { CGPoint(x: x + $0.0, y: CGFloat(height) - y - $0.1) })
        path.closeSubpath()
        context.addPath(path)
        context.setFillColor(CGColor(gray: 0, alpha: 1))
        context.setStrokeColor(CGColor(gray: 1, alpha: 1))
        context.setLineWidth(3)
        context.drawPath(using: .fillStroke)
    }

    private func flip(_ rect: CGRect) -> CGRect {
        CGRect(x: rect.minX, y: CGFloat(height) - rect.maxY, width: rect.width, height: rect.height)
    }

    static func photo(width: Int, height: Int, seed: UInt64) -> CGImage {
        let canvas = QualityCanvas(width: width, height: height)
        let pixels = canvas.bytes.assumingMemoryBound(to: UInt8.self)
        func hash(_ x: Int, _ y: Int, _ salt: UInt64) -> Double {
            var value = UInt64(bitPattern: Int64(x &* 374_761_393 &+ y &* 668_265_263)) &+ seed &+ salt &* 0x9E37_79B9_7F4A_7C15
            value = (value ^ (value >> 30)) &* 0xBF58_476D_1CE4_E5B9
            value = (value ^ (value >> 27)) &* 0x94D0_49BB_1331_11EB
            return Double((value ^ (value >> 31)) & 0xFFFF) / 65535
        }
        func smooth(_ x: Double, _ y: Double, _ salt: UInt64) -> Double {
            let column = Int(x.rounded(.down)), row = Int(y.rounded(.down))
            let u = x - Double(column), v = y - Double(row)
            let s = u * u * (3 - 2 * u), t = v * v * (3 - 2 * v)
            let top = hash(column, row, salt) * (1 - s) + hash(column + 1, row, salt) * s
            let bottom = hash(column, row + 1, salt) * (1 - s) + hash(column + 1, row + 1, salt) * s
            return top * (1 - t) + bottom * t
        }
        for y in 0 ..< height {
            for x in 0 ..< width {
                var shade = [0.0, 0.0, 0.0]
                for (octave, scale) in [220.0, 90, 34, 12, 4].enumerated() {
                    let weight = pow(0.52, Double(octave)) * 0.5
                    let luma = smooth(Double(x) / scale, Double(y) / scale, UInt64(octave))
                    for channel in 0 ..< 3 {
                        let tint = octave < 2 ? smooth(Double(x) / scale, Double(y) / scale, UInt64(40 + channel * 7 + octave)) : luma
                        shade[channel] += weight * (luma * 0.55 + tint * 0.45)
                    }
                }
                let grain = (hash(x, y, 99) - 0.5) * 0.025
                for channel in 0 ..< 3 {
                    pixels[(y * width + x) * 4 + channel] = UInt8(min(max((shade[channel] + grain) * 255, 0), 255))
                }
                pixels[(y * width + x) * 4 + 3] = 255
            }
        }
        return canvas.image
    }
}
