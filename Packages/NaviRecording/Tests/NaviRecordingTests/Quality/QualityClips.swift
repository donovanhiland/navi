import CoreGraphics
import Foundation

struct QualityClip {
    let name: String
    let width: Int
    let height: Int
    let framesPerSecond: Int
    let seconds: Double
    let textCrop: CGRect
    let render: (QualityCanvas, Int) -> Void

    var frameCount: Int { Int((seconds * Double(framesPerSecond)).rounded()) }

    static let retina = (width: 3024, height: 1964)

    nonisolated(unsafe) static let factories: [(name: String, make: () -> QualityClip)] = [
        ("code-scroll", code), ("dark-text", darkText), ("cursor", cursor),
        ("web", web), ("window-drag", windows), ("code-5k", fiveK),
    ]

    private static let sourceLines: [String] = {
        let folder = URL(filePath: #filePath).deletingLastPathComponent().deletingLastPathComponent()
            .deletingLastPathComponent().deletingLastPathComponent().appending(path: "Sources/NaviRecording")
        return ["GIFExporter.swift", "RegionOverlay.swift", "InputOverlay.swift", "RecordBar.swift"].flatMap { name in
            ((try? String(contentsOf: folder.appending(path: name), encoding: .utf8)) ?? "").components(separatedBy: "\n")
        }
    }()

    private static let lightInk = [0x1F2328, 0xCF222E, 0x0550AE, 0x8250DF, 0x116329, 0x953800, 0x6E7781]
    private static let darkInk = [0xE6EDF3, 0xFF3B30, 0x3B82F6, 0xD946EF, 0x22C55E, 0xF59E0B, 0xFF2D95, 0x06B6D4]

    private static func words(
        _ line: String, on canvas: QualityCanvas, x: CGFloat, y: CGFloat, size: CGFloat, inks: [Int], row: Int
    ) {
        let advance = size * 0.6018
        var column = 0
        for (index, word) in line.split(separator: " ", omittingEmptySubsequences: false).enumerated() {
            if !word.isEmpty {
                let ink = inks[word.count < 3 ? 0 : (word.count * 7 + index * 3 + row) % inks.count]
                canvas.text(String(word), x: x + CGFloat(column) * advance, y: y, size: size, ink, mono: true)
            }
            column += word.count + 1
        }
    }

    static func codePage(width: Int, lines: Int, rowHeight: Int, size: CGFloat, paper: Int, inks: [Int]) -> QualityCanvas {
        let page = QualityCanvas(width: width, height: lines * rowHeight)
        page.fill(CGRect(x: 0, y: 0, width: width, height: page.height), paper)
        for row in 0 ..< lines {
            let y = CGFloat(row * rowHeight + 8)
            page.text("\(row + 1)", x: 40, y: y, size: size, 0x8C959F, mono: true)
            words(sourceLines[row % sourceLines.count], on: page, x: 150, y: y, size: size, inks: inks, row: row)
        }
        return page
    }

    private static func scrollOffset(_ time: Double) -> Int {
        let moves: [(start: Double, length: Double, distance: Double)] = [
            (0.8, 1.6, 1400), (3.2, 0.9, 2600), (4.6, 2.2, 900), (7.4, 0.7, -3000), (8.5, 1.0, 500),
        ]
        return Int(moves.reduce(0.0) { total, move in
            let t = min(max((time - move.start) / move.length, 0), 1)
            return total + move.distance * (1 - pow(1 - t, 3))
        })
    }

    private static func editor(name: String, width: Int, height: Int, seconds: Double) -> QualityClip {
        let side = 420
        let page = codePage(width: width - side, lines: 320, rowHeight: 40, size: 25, paper: 0xFFFFFF, inks: lightInk)
        let shell = QualityCanvas(width: width, height: height)
        shell.fill(CGRect(x: 0, y: 0, width: width, height: height), 0xF6F8FA)
        shell.fill(CGRect(x: 0, y: 0, width: width, height: 84), 0xE7EAED)
        for row in 0 ..< 40 {
            shell.text("Component\(row)View.swift", x: 48, y: CGFloat(110 + row * 46), size: 25, row == 6 ? 0x0969DA : 0x57606A)
        }
        return QualityClip(
            name: name, width: width, height: height, framesPerSecond: 30, seconds: seconds,
            textCrop: CGRect(x: 560, y: 300, width: 1000, height: 600)
        ) { canvas, frame in
            memcpy(canvas.bytes, shell.bytes, canvas.byteCount)
            let offset = max(scrollOffset(Double(frame) / 30), 0)
            canvas.copyRows(from: page, sourceRow: offset, to: 84, count: height - 84, x: side)
        }
    }

    static func code() -> QualityClip { editor(name: "code-scroll", width: retina.width, height: retina.height, seconds: 10) }

    static func fiveK() -> QualityClip { editor(name: "code-5k", width: 5120, height: 2880, seconds: 6) }

    static func darkText() -> QualityClip {
        let rowHeight = 32
        let page = codePage(width: retina.width, lines: 400, rowHeight: rowHeight, size: 21, paper: 0x0D1117, inks: darkInk)
        let rows = retina.height / rowHeight
        return QualityClip(
            name: "dark-text", width: retina.width, height: retina.height, framesPerSecond: 30, seconds: 10,
            textCrop: CGRect(x: 100, y: 1300, width: 1000, height: 600)
        ) { canvas, frame in
            memset(canvas.bytes, 0, canvas.byteCount)
            canvas.fill(CGRect(x: 0, y: 0, width: canvas.width, height: canvas.height), 0x0D1117)
            let time = Double(frame) / 30
            let burst = time < 5 ? 0 : Int((time - 5) * 14)
            canvas.copyRows(from: page, sourceRow: burst * rowHeight, to: 0, count: (rows - 2) * rowHeight)
            let typed = "$ swift run recording-bench --clips all --compare today --worst-frame --open"
            let count = min(Int(time * 14), typed.count)
            let y = CGFloat((rows - 2) * rowHeight + 10)
            words(String(typed.prefix(count)), on: canvas, x: 40, y: y, size: 21, inks: darkInk, row: 3)
            if frame / 15 % 2 == 0 {
                canvas.fill(CGRect(x: 40 + CGFloat(count) * 21 * 0.6018, y: y, width: 12, height: 26), 0xE6EDF3)
            }
        }
    }

    static func cursor() -> QualityClip {
        let page = QualityCanvas(width: retina.width, height: retina.height)
        page.fill(CGRect(x: 0, y: 0, width: page.width, height: page.height), 0xFFFFFF)
        page.fill(CGRect(x: 0, y: 0, width: page.width, height: 120), 0xF2F2F7)
        page.text("Quarterly notes", x: 420, y: 190, size: 68, 0x1D1D1F)
        page.draw(QualityCanvas.photo(width: 820, height: 560, seed: 11), x: 1800, y: 340)
        let lines = sourceLines.filter { $0.count > 30 }
        for row in 0 ..< 40 {
            page.text(
                lines[row * 3 % lines.count].trimmingCharacters(in: .whitespaces), x: 420, y: CGFloat(330 + row * 40),
                size: 27, row % 9 == 4 ? 0x0066CC : 0x424245
            )
        }
        return QualityClip(
            name: "cursor", width: retina.width, height: retina.height, framesPerSecond: 60, seconds: 10,
            textCrop: CGRect(x: 420, y: 330, width: 1000, height: 600)
        ) { canvas, frame in
            memcpy(canvas.bytes, page.bytes, canvas.byteCount)
            let time = Double(frame) / 60
            let moving = time.truncatingRemainder(dividingBy: 2.5) < 1.7 ? time : (time / 2.5).rounded(.down) * 2.5 + 1.7
            canvas.pointer(x: 1400 + (900 * sin(moving * 1.9)).rounded(), y: 960 + (620 * sin(moving * 1.3 + 1)).rounded())
        }
    }

    static func web() -> QualityClip {
        let page = QualityCanvas(width: retina.width, height: retina.height)
        page.fill(CGRect(x: 0, y: 0, width: page.width, height: page.height), 0xFAFAFA)
        page.text("Ship faster with fewer meetings", x: 200, y: 150, size: 92, 0x18181B)
        let photos = (0 ..< 5).map { QualityCanvas.photo(width: 640, height: 420, seed: UInt64(100 + $0)) }
        let lines = sourceLines.filter { $0.count > 34 }
        for column in 0 ..< 3 {
            let x = CGFloat(200 + column * 900)
            page.round(CGRect(x: x, y: 900, width: 820, height: 640), radius: 32, 0xFFFFFF, shadow: true)
            for row in 0 ..< 10 {
                page.text(
                    String(lines[(row * 5 + column * 11) % lines.count].trimmingCharacters(in: .whitespaces).prefix(46)),
                    x: x + 48, y: CGFloat(960 + row * 44), size: 26, row == 0 ? 0xE11D48 : 0x3F3F46
                )
            }
        }
        return QualityClip(
            name: "web", width: retina.width, height: retina.height, framesPerSecond: 30, seconds: 10,
            textCrop: CGRect(x: 210, y: 920, width: 1000, height: 600)
        ) { canvas, frame in
            memcpy(canvas.bytes, page.bytes, canvas.byteCount)
            let time = Double(frame) / 30
            let slide = (time * 130).truncatingRemainder(dividingBy: 700)
            for index in 0 ..< 6 {
                let photo = photos[(index + Int(time * 130 / 700)) % photos.count]
                canvas.draw(photo, x: (CGFloat(index) * 700 - slide - 300).rounded(), y: 360)
            }
            for column in 0 ..< 3 {
                let x = CGFloat(248 + column * 900)
                let amount = 0.5 + 0.5 * sin(time * 1.2 + Double(column))
                canvas.round(CGRect(x: x, y: 1450, width: 720, height: 20), radius: 10, 0xE4E4E7)
                canvas.round(CGRect(x: x, y: 1450, width: 40 + 680 * amount, height: 20), radius: 10, 0x2563EB)
            }
            for dot in 0 ..< 12 {
                let angle = Double(dot) / 12 * 2 * .pi + time * 4
                let gray = 0x101010 * (4 + dot)
                canvas.round(CGRect(x: 1500 + 60 * cos(angle), y: 1720 + 60 * sin(angle), width: 16, height: 16), radius: 8, gray)
            }
        }
    }

    static func windows() -> QualityClip {
        let desk = QualityCanvas(width: retina.width, height: retina.height)
        desk.draw(QualityCanvas.photo(width: retina.width, height: retina.height, seed: 7), x: 0, y: 0)
        let panes = (0 ..< 3).map { index -> CGImage in
            let dark = index == 1
            let page = codePage(
                width: 1500, lines: 26, rowHeight: 38, size: 24,
                paper: dark ? 0x1E1E1E : 0xFFFFFF, inks: dark ? darkInk : lightInk
            )
            page.fill(CGRect(x: 0, y: 0, width: 1500, height: 60), dark ? 0x2D2D2D : 0xECECEC)
            for (dot, ink) in [0xFF5F57, 0xFEBC2E, 0x28C840].enumerated() {
                page.round(CGRect(x: 26 + dot * 40, y: 18, width: 24, height: 24), radius: 12, ink)
            }
            return page.image
        }
        return QualityClip(
            name: "window-drag", width: retina.width, height: retina.height, framesPerSecond: 60, seconds: 10,
            textCrop: CGRect(x: 800, y: 600, width: 1000, height: 600)
        ) { canvas, frame in
            memcpy(canvas.bytes, desk.bytes, canvas.byteCount)
            let time = Double(frame) / 60
            let places = [(150.0, 160.0), (1250.0, 260.0), (650.0, 760.0)]
            for (index, pane) in panes.enumerated() {
                let phase = time / 3.3 - Double(index)
                let t = min(max(phase, 0), 1)
                let sway = t > 0 && t < 1 ? sin(t * .pi * 2) : 0
                let x = (places[index].0 + sway * 420).rounded(), y = (places[index].1 + sway * 190).rounded()
                canvas.round(CGRect(x: x, y: y, width: 1500, height: 988), radius: 20, index == 1 ? 0x1E1E1E : 0xFFFFFF, shadow: true)
                canvas.draw(pane, x: x, y: y)
            }
            canvas.pointer(x: 1500 + 300 * sin(time), y: 300 + 80 * cos(time))
        }
    }
}
