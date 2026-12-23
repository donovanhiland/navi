@preconcurrency import AVFoundation
import FluidAudio
import Foundation

final class SampleReel: @unchecked Sendable {
    static let outputRate = 16_000
    static let context: Double = 0.25

    private struct Run {
        var firstBuffer = 0
        var stableFrames = 0
    }

    private let lock = NSLock()
    private let converter = AudioConverter()
    private var stable: [Float] = []
    private var run = Run()

    func samples(of buffers: [AVAudioPCMBuffer]) throws -> [Float] {
        try lock.withLock {
            var tail: [Float] = []
            while run.firstBuffer < buffers.count {
                let format = buffers[run.firstBuffer].format
                let next = buffers[run.firstBuffer...].firstIndex { $0.format != format }
                tail = try advance(over: buffers[run.firstBuffer ..< (next ?? buffers.count)], format: format)
                guard let next else { break }
                stable += tail
                tail = []
                run = Run(firstBuffer: next)
            }
            return stable + tail
        }
    }

    private func advance(over buffers: ArraySlice<AVAudioPCMBuffer>, format: AVAudioFormat) throws -> [Float] {
        let rate = Int(format.sampleRate)
        guard rate > 0, Double(rate) == format.sampleRate else {
            return try ParakeetEngine.samples(of: Array(buffers), converter: converter)
        }
        let step = rate / Self.greatestCommonDivisor(rate, Self.outputRate)
        let perStep = Self.outputRate / Self.greatestCommonDivisor(rate, Self.outputRate)
        let contextFrames = Int(Double(rate) * Self.context)
        let start = max(0, run.stableFrames - contextFrames) / step * step
        guard let input = Self.joined(buffers, from: start) else { return [] }
        let total = start + Int(input.frameLength)
        let converted = try converter.resampleBuffer(input)
        let fresh = converted.dropFirst((run.stableFrames - start) / step * perStep)

        let nextStable = max(run.stableFrames, max(0, total - contextFrames) / step * step)
        let settled = (nextStable - run.stableFrames) / step * perStep
        guard settled <= fresh.count else { return Array(fresh) }
        stable += fresh.prefix(settled)
        run.stableFrames = nextStable
        return Array(fresh.dropFirst(settled))
    }

    private static func joined(_ buffers: ArraySlice<AVAudioPCMBuffer>, from start: Int) -> AVAudioPCMBuffer? {
        var skipped = 0
        var first = buffers.startIndex
        while first < buffers.endIndex, skipped + Int(buffers[first].frameLength) <= start {
            skipped += Int(buffers[first].frameLength)
            first += 1
        }
        guard let whole = ParakeetEngine.join(Array(buffers[first...])) else { return nil }
        let offset = start - skipped
        guard offset > 0 else { return whole }
        let left = Int(whole.frameLength) - offset
        guard left > 0,
              let part = AVAudioPCMBuffer(pcmFormat: whole.format, frameCapacity: AVAudioFrameCount(left))
        else { return nil }
        let bytesPerFrame = Int(whole.format.streamDescription.pointee.mBytesPerFrame)
        let source = UnsafeMutableAudioBufferListPointer(whole.mutableAudioBufferList)
        let target = UnsafeMutableAudioBufferListPointer(part.mutableAudioBufferList)
        for index in 0 ..< min(source.count, target.count) {
            guard let from = source[index].mData, let to = target[index].mData else { continue }
            memcpy(to, from.advanced(by: offset * bytesPerFrame), left * bytesPerFrame)
        }
        part.frameLength = AVAudioFrameCount(left)
        return part
    }

    private static func greatestCommonDivisor(_ a: Int, _ b: Int) -> Int {
        b == 0 ? a : greatestCommonDivisor(b, a % b)
    }
}
