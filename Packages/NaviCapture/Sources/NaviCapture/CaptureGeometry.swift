import CoreGraphics
import Foundation
import NaviCore

public enum CaptureGeometry {
    public static func flip(_ rect: CGRect, primaryHeight: CGFloat) -> CGRect {
        CGRect(x: rect.minX, y: primaryHeight - rect.maxY, width: rect.width, height: rect.height)
    }

    public static func windowArea(window: CGRect, imageSize: CGSize, screen: CGRect, scale: CGFloat) -> CGRect {
        let snap = { (value: CGFloat) in (value * scale).rounded() / scale }
        return CGRect(
            x: snap(window.minX - screen.minX), y: snap(screen.maxY - window.maxY),
            width: imageSize.width, height: imageSize.height
        )
    }

    public typealias FrameHandle = NaviCore.FrameHandle

    public static func rect(from a: CGPoint, to b: CGPoint) -> CGRect {
        SelectionGeometry.rect(from: a, to: b)
    }

    public static func moved(_ rect: CGRect, by offset: CGVector, within bounds: CGRect) -> CGRect {
        SelectionGeometry.moved(rect, by: offset, within: bounds)
    }

    public static func oppositeCorner(of rect: CGRect, near point: CGPoint, tolerance: CGFloat) -> CGPoint? {
        SelectionGeometry.oppositeCorner(of: rect, near: point, tolerance: tolerance)
    }

    public static func frameHandle(of rect: CGRect, near point: CGPoint, tolerance: CGFloat) -> FrameHandle? {
        SelectionGeometry.frameHandle(of: rect, near: point, tolerance: tolerance)
    }

    public static func resized(
        _ rect: CGRect, handle: FrameHandle, to point: CGPoint, within bounds: CGRect, minSize: CGFloat
    ) -> CGRect {
        SelectionGeometry.resized(rect, handle: handle, to: point, within: bounds, minSize: minSize)
    }

    public static func pixelRect(forSelection selection: CGRect, viewSize: CGSize, imageSize: CGSize) -> CGRect {
        guard viewSize.width > 0, viewSize.height > 0 else { return .zero }
        let sx = imageSize.width / viewSize.width
        let sy = imageSize.height / viewSize.height
        let left = (selection.minX * sx).rounded(.down)
        let right = (selection.maxX * sx).rounded(.down) + 1
        let top = ((viewSize.height - selection.maxY) * sy).rounded(.down)
        let bottom = ((viewSize.height - selection.minY) * sy).rounded(.down) + 1
        let rect = CGRect(x: left, y: top, width: right - left, height: bottom - top)
        return rect.intersection(CGRect(origin: .zero, size: imageSize))
    }

    public static func viewRect(forPixels pixels: CGRect, viewSize: CGSize, imageSize: CGSize) -> CGRect {
        guard imageSize.width > 0, imageSize.height > 0 else { return .zero }
        let sx = viewSize.width / imageSize.width
        let sy = viewSize.height / imageSize.height
        return CGRect(
            x: pixels.minX * sx,
            y: viewSize.height - pixels.maxY * sy,
            width: pixels.width * sx,
            height: pixels.height * sy
        )
    }

    public static func pixel(at point: CGPoint, viewSize: CGSize, imageSize: CGSize) -> (x: Int, y: Int) {
        guard viewSize.width > 0, viewSize.height > 0 else { return (0, 0) }
        let x = Int((point.x * imageSize.width / viewSize.width).rounded(.down))
        let y = Int(((viewSize.height - point.y) * imageSize.height / viewSize.height).rounded(.down))
        return (min(max(x, 0), Int(imageSize.width) - 1), min(max(y, 0), Int(imageSize.height) - 1))
    }

    public static func snap(_ value: CGFloat, to edges: [CGFloat], tolerance: CGFloat) -> CGFloat {
        var best = value
        var bestDistance = tolerance
        for edge in edges {
            let distance = abs(edge - value)
            if distance <= bestDistance {
                best = edge
                bestDistance = distance
            }
        }
        return best
    }

    public static func snap(_ point: CGPoint, toWindows windows: [CGRect], bounds: CGRect, tolerance: CGFloat) -> CGPoint {
        func covered(_ edgePoint: CGPoint, before index: Int) -> Bool {
            windows[..<index].contains { front in
                front.minX < edgePoint.x && edgePoint.x < front.maxX && front.minY < edgePoint.y && edgePoint.y < front.maxY
            }
        }
        var xs: [CGFloat] = [bounds.minX, bounds.maxX]
        var ys: [CGFloat] = [bounds.minY, bounds.maxY]
        for (index, frame) in windows.enumerated() {
            if frame.minY - tolerance <= point.y, point.y <= frame.maxY + tolerance {
                let y = min(max(point.y, frame.minY), frame.maxY)
                xs += [frame.minX, frame.maxX].filter { !covered(CGPoint(x: $0, y: y), before: index) }
            }
            if frame.minX - tolerance <= point.x, point.x <= frame.maxX + tolerance {
                let x = min(max(point.x, frame.minX), frame.maxX)
                ys += [frame.minY, frame.maxY].filter { !covered(CGPoint(x: x, y: $0), before: index) }
            }
        }
        return CGPoint(x: snap(point.x, to: xs, tolerance: tolerance), y: snap(point.y, to: ys, tolerance: tolerance))
    }

    public static func fileName(
        for date: Date, fileExtension: String, suffix: String = "", timeZone: TimeZone = .current
    ) -> String {
        let formatter = DateFormatter()
        formatter.locale = Locale(identifier: "en_US_POSIX")
        formatter.timeZone = timeZone
        formatter.dateFormat = "yyyy-MM-dd 'at' HH.mm.ss"
        return "Navi \(formatter.string(from: date))\(suffix).\(fileExtension)"
    }

    public static func uniqueURL(in folder: URL, name: String, exists: (URL) -> Bool) -> URL {
        let first = folder.appending(path: name)
        guard exists(first) else { return first }
        let base = (name as NSString).deletingPathExtension
        let ext = (name as NSString).pathExtension
        var number = 2
        while true {
            let candidate = folder.appending(path: ext.isEmpty ? "\(base) (\(number))" : "\(base) (\(number)).\(ext)")
            if !exists(candidate) { return candidate }
            number += 1
        }
    }

    public static func isClick(from press: CGPoint, to point: CGPoint, threshold: CGFloat) -> Bool {
        hypot(point.x - press.x, point.y - press.y) <= threshold
    }

    public static func interpolate(_ a: CGRect, _ b: CGRect, progress: CGFloat) -> CGRect {
        let t = min(max(progress, 0), 1)
        return CGRect(
            x: a.minX + (b.minX - a.minX) * t,
            y: a.minY + (b.minY - a.minY) * t,
            width: a.width + (b.width - a.width) * t,
            height: a.height + (b.height - a.height) * t
        )
    }

    public static func easeOut(_ t: CGFloat) -> CGFloat {
        let clamped = min(max(t, 0), 1)
        return 1 - pow(1 - clamped, 3)
    }

    public static func toolbarOrigin(below area: CGRect, toolbar: CGSize, in screen: CGSize, gap: CGFloat, margin: CGFloat) -> CGPoint {
        let centered = area.midX - toolbar.width / 2
        let x = min(max(centered, margin), max(margin, screen.width - toolbar.width - margin))
        let below = area.maxY + gap
        if below + toolbar.height <= screen.height - margin { return CGPoint(x: x, y: below) }
        let above = area.minY - gap - toolbar.height
        if above >= margin { return CGPoint(x: x, y: above) }
        let inside = min(area.maxY, screen.height - margin) - gap - toolbar.height
        return CGPoint(x: x, y: max(margin, inside))
    }

    public static func actionsOrigin(beside area: CGRect, column: CGSize, in screen: CGSize, gap: CGFloat, margin: CGFloat) -> CGPoint {
        let maxY = max(margin, screen.height - column.height - margin)
        let y = min(max(area.maxY - column.height, margin), maxY)
        let right = area.maxX + gap
        if right + column.width <= screen.width - margin { return CGPoint(x: right, y: y) }
        let left = area.minX - gap - column.width
        if left >= margin { return CGPoint(x: left, y: y) }
        let insideX = min(area.maxX, screen.width - margin) - column.width
        let insideY = min(max(area.minY, margin), maxY)
        return CGPoint(x: max(margin, insideX), y: insideY)
    }

    public static func tipFrame(size: CGSize, mouse: CGPoint, gap: CGFloat, in screen: CGRect) -> CGRect {
        SelectionGeometry.tipFrame(size: size, mouse: mouse, gap: gap, in: screen)
    }
}
