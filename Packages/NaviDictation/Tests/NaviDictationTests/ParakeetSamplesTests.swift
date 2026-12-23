import AVFoundation
import FluidAudio
import Testing
@testable import NaviDictation

@Suite("Parakeet samples")
struct ParakeetSamplesTests {
    private func buffer(rate: Double, seconds: Double) -> AVAudioPCMBuffer {
        let format = AVAudioFormat(standardFormatWithSampleRate: rate, channels: 1)!
        let frames = AVAudioFrameCount(rate * seconds)
        let buffer = AVAudioPCMBuffer(pcmFormat: format, frameCapacity: frames)!
        buffer.frameLength = frames
        return buffer
    }

    @Test("audio after an input format change is kept")
    func mixedFormats() throws {
        let buffers = [
            buffer(rate: 48000, seconds: 1),
            buffer(rate: 48000, seconds: 1),
            buffer(rate: 24000, seconds: 1),
            buffer(rate: 16000, seconds: 1),
        ]
        let samples = try ParakeetEngine.samples(of: buffers)
        #expect(abs(samples.count - 64000) < 400)
    }

    @Test("short audio is padded to Parakeet's minimum, longer audio is left alone")
    func padding() {
        let minimum = ASRConstants.minimumRequiredSamples(forSampleRate: 16000)
        #expect(ParakeetModel.padded(Array(repeating: 1, count: 2000)).count == minimum)
        #expect(ParakeetModel.padded(Array(repeating: 1, count: minimum + 5)).count == minimum + 5)
    }

    @Test("no buffers give no samples")
    func empty() throws {
        #expect(try ParakeetEngine.samples(of: []).isEmpty)
    }

    private func speechLike(rate: Double, seconds: Double, chunk: Int, channels: AVAudioChannelCount = 1) -> [AVAudioPCMBuffer] {
        let format = AVAudioFormat(standardFormatWithSampleRate: rate, channels: channels)!
        let total = Int(rate * seconds)
        return stride(from: 0, to: total, by: chunk).map { start in
            let frames = min(chunk, total - start)
            let buffer = AVAudioPCMBuffer(pcmFormat: format, frameCapacity: AVAudioFrameCount(frames))!
            buffer.frameLength = AVAudioFrameCount(frames)
            for channel in 0 ..< Int(channels) {
                for frame in 0 ..< frames {
                    let time = Double(start + frame) / rate
                    let tone = sin(2 * .pi * 220 * time) + 0.5 * sin(2 * .pi * 1730 * time) + 0.2 * sin(2 * .pi * 6100 * time)
                    buffer.floatChannelData![channel][frame] = Float(tone * 0.3 * (0.5 + 0.5 * sin(3.1 * time)))
                }
            }
            return buffer
        }
    }

    private func largestGap(_ a: [Float], _ b: [Float]) -> Float {
        zip(a, b).map { abs($0 - $1) }.max() ?? 0
    }

    @Test("audio converted as it arrives matches converting it all at once", arguments: [
        (48_000.0, 512, 1), (48_000.0, 1024, 2), (44_100.0, 512, 1), (24_000.0, 480, 1), (16_000.0, 256, 1),
    ])
    func reelMatchesFullConversion(rate: Double, chunk: Int, channels: Int) throws {
        let buffers = speechLike(rate: rate, seconds: 6.3, chunk: chunk, channels: AVAudioChannelCount(channels))
        let reel = SampleReel()
        for count in stride(from: 7, to: buffers.count, by: 31) {
            let part = Array(buffers[..<count])
            let heard = try reel.samples(of: part)
            let whole = try ParakeetEngine.samples(of: part)
            #expect(heard.count == whole.count)
            #expect(largestGap(heard, whole) < 1e-4)
        }
        #expect(try reel.samples(of: buffers) == reel.samples(of: buffers))
    }

    @Test("audio converted as it arrives survives an input format change")
    func reelAcrossFormats() throws {
        let buffers = speechLike(rate: 48_000, seconds: 2, chunk: 512) + speechLike(rate: 24_000, seconds: 2, chunk: 480)
        let reel = SampleReel()
        for count in [50, 180, 200, 240, buffers.count] {
            let part = Array(buffers[..<count])
            let heard = try reel.samples(of: part)
            let whole = try ParakeetEngine.samples(of: part)
            #expect(heard.count == whole.count)
            #expect(largestGap(heard, whole) < 1e-4)
        }
    }
}
