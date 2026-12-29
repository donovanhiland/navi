import CoreMedia
import CoreVideo
import Foundation
import ScreenCaptureKit

enum ScreenSample {
    static func make(_ image: CVPixelBuffer?, at time: CMTime) -> CMSampleBuffer {
        var timing = CMSampleTimingInfo(duration: .invalid, presentationTimeStamp: time, decodeTimeStamp: .invalid)
        var sample: CMSampleBuffer?
        if let image {
            var format: CMVideoFormatDescription?
            CMVideoFormatDescriptionCreateForImageBuffer(allocator: nil, imageBuffer: image, formatDescriptionOut: &format)
            CMSampleBufferCreateReadyWithImageBuffer(
                allocator: nil, imageBuffer: image, formatDescription: format!, sampleTiming: &timing, sampleBufferOut: &sample
            )
        } else {
            CMSampleBufferCreateReady(
                allocator: nil, dataBuffer: nil, formatDescription: nil, sampleCount: 1, sampleTimingEntryCount: 1,
                sampleTimingArray: &timing, sampleSizeEntryCount: 0, sampleSizeArray: nil, sampleBufferOut: &sample
            )
        }
        let attachments = CMSampleBufferGetSampleAttachmentsArray(sample!, createIfNecessary: true)! as NSArray
        let status = image == nil ? SCFrameStatus.idle : .complete
        (attachments[0] as! NSMutableDictionary)[SCStreamFrameInfo.status.rawValue] = status.rawValue
        return sample!
    }

    static func buffer(width: Int, height: Int) -> CVPixelBuffer {
        var buffer: CVPixelBuffer?
        CVPixelBufferCreate(nil, width, height, kCVPixelFormatType_32BGRA, [
            kCVPixelBufferIOSurfacePropertiesKey: [:] as CFDictionary, kCVPixelBufferMetalCompatibilityKey: true,
        ] as CFDictionary, &buffer)
        return buffer!
    }
}

final class ReferenceReader {
    let width: Int
    let height: Int
    let framesPerSecond: Int
    private let process = Process()
    private let pipe = Pipe()
    private var current: UnsafeMutableRawPointer
    private var previous: UnsafeMutableRawPointer
    private var count = 0

    init(_ url: URL) throws {
        let probe = Process(), answer = Pipe()
        probe.executableURL = URL(filePath: "/usr/bin/env")
        probe.arguments = [
            "ffprobe", "-v", "error", "-show_entries", "stream=width,height,r_frame_rate", "-of", "csv=p=0", url.path,
        ]
        probe.standardOutput = answer
        try probe.run()
        let text = String(decoding: answer.fileHandleForReading.readDataToEndOfFile(), as: UTF8.self)
        let parts = text.split { $0 == "," || $0 == "/" || $0 == "\n" }.compactMap { Int($0) }
        (width, height, framesPerSecond) = (parts[0], parts[1], parts[2] / parts[3])
        current = .allocate(byteCount: width * height * 4, alignment: 4096)
        previous = .allocate(byteCount: width * height * 4, alignment: 4096)
        process.executableURL = URL(filePath: "/usr/bin/env")
        process.arguments = ["ffmpeg", "-v", "error", "-threads", "4", "-i", url.path, "-f", "rawvideo", "-pix_fmt", "bgr0", "-"]
        process.standardOutput = pipe
        try process.run()
    }

    deinit {
        current.deallocate()
        previous.deallocate()
    }

    func next() throws -> (CVPixelBuffer, changed: Bool)? {
        swap(&current, &previous)
        let size = width * height * 4
        var filled = 0
        while filled < size {
            let got = read(pipe.fileHandleForReading.fileDescriptor, current + filled, size - filled)
            guard got > 0 else { return nil }
            filled += got
        }
        let changed = count == 0 || memcmp(current, previous, size) != 0
        count += 1
        let buffer = ScreenSample.buffer(width: width, height: height)
        CVPixelBufferLockBaseAddress(buffer, [])
        let base = CVPixelBufferGetBaseAddress(buffer)!, row = CVPixelBufferGetBytesPerRow(buffer)
        for y in 0 ..< height { memcpy(base + y * row, current + y * width * 4, width * 4) }
        CVPixelBufferUnlockBaseAddress(buffer, [])
        return (buffer, changed)
    }
}
