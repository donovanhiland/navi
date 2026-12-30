import CoreMedia
import VideoToolbox

final class VideoEncoder: @unchecked Sendable {
    typealias Output = @Sendable (Result<CMSampleBuffer, RecordingError>) -> Void

    static let keyFrameSeconds = 10.0
    static let stillAfterSeconds = 0.1
    static let waitingFrameLimit = 8

    let codec: CMVideoCodecType

    private let session: VTCompressionSession
    private let setsQuantizer: Bool
    private let converter: ChromaConverter?
    private let queue: DispatchQueue
    private let output: Output
    private var governor: QualityGovernor
    private var waiting = 0
    private var lastFrame: CVPixelBuffer?
    private var lastTime = CMTime.invalid
    private var lastKeyTime = CMTime.invalid
    private var needsStillFrame = false
    private(set) var droppedFrames = 0

    init(width: Int, height: Int, framesPerSecond: Int, queue: DispatchQueue, output: @escaping Output) throws {
        codec = VideoSize.codec(width: width, height: height)
        let bitRate = RecordingMath.videoBitRate(width: width, height: height, framesPerSecond: framesPerSecond)
        if let precise = Self.makeSession(width, height, codec, lowLatency: true), Self.takesQuantizer(precise) {
            session = precise
            setsQuantizer = true
        } else if let plain = Self.makeSession(width, height, codec, lowLatency: false) {
            session = plain
            setsQuantizer = false
            VTSessionSetProperty(plain, key: kVTCompressionPropertyKey_AverageBitRate, value: bitRate as CFNumber)
        } else {
            throw RecordingError.writerFailed("no video encoder")
        }
        self.queue = queue
        self.output = output
        converter = ChromaConverter(width: width, height: height)
        governor = QualityGovernor(bitsPerSecond: Double(bitRate), framesPerSecond: framesPerSecond)
        let profile = codec == kCMVideoCodecType_HEVC ? kVTProfileLevel_HEVC_Main_AutoLevel : kVTProfileLevel_H264_High_AutoLevel
        let properties: [CFString: Any] = [
            kVTCompressionPropertyKey_RealTime: true,
            kVTCompressionPropertyKey_ProfileLevel: profile,
            kVTCompressionPropertyKey_AllowFrameReordering: false,
            kVTCompressionPropertyKey_ExpectedFrameRate: framesPerSecond,
            kVTCompressionPropertyKey_MaxKeyFrameInterval: Int32.max,
        ].merging(VideoColor.sessionProperties) { first, _ in first }
        for (key, value) in properties { VTSessionSetProperty(session, key: key, value: value as CFTypeRef) }
        VTCompressionSessionPrepareToEncodeFrames(session)
    }

    private static func makeSession(_ width: Int, _ height: Int, _ codec: CMVideoCodecType, lowLatency: Bool) -> VTCompressionSession? {
        var session: VTCompressionSession?
        let specification = lowLatency ? [kVTVideoEncoderSpecification_EnableLowLatencyRateControl: true] as CFDictionary : nil
        let status = VTCompressionSessionCreate(
            allocator: nil, width: Int32(width), height: Int32(height), codecType: codec,
            encoderSpecification: specification, imageBufferAttributes: nil, compressedDataAllocator: nil,
            outputCallback: nil, refcon: nil, compressionSessionOut: &session
        )
        return status == noErr ? session : nil
    }

    private static func takesQuantizer(_ session: VTCompressionSession) -> Bool {
        var answer: CFTypeRef?
        let status = withUnsafeMutablePointer(to: &answer) {
            VTSessionCopyProperty(session, key: kVTCompressionPropertyKey_SupportsBaseFrameQP, allocator: nil, valueOut: $0)
        }
        return status == noErr && (answer as? Bool) == true
    }

    deinit { VTCompressionSessionInvalidate(session) }

    var isBehind: Bool { waiting >= Self.waitingFrameLimit / 2 }

    func encode(_ source: CVPixelBuffer, at time: CMTime) {
        guard waiting < Self.waitingFrameLimit else {
            droppedFrames += 1
            return
        }
        let converted = converter?.convert(source, after: lastFrame)
        if let converted, !converted.isChanged {
            screenIsStill(at: time)
            return
        }
        let frame = converted?.buffer ?? source
        let isKey = !lastKeyTime.isValid || (time - lastKeyTime).seconds >= Self.keyFrameSeconds
        submit(frame, at: time, quantizer: isKey ? QualityGovernor.still : governor.quantizer, isKey: isKey)
        lastFrame = frame
        needsStillFrame = !isKey
    }

    func screenIsStill(at time: CMTime) {
        guard needsStillFrame, let lastFrame, (time - lastTime).seconds >= Self.stillAfterSeconds else { return }
        needsStillFrame = false
        submit(lastFrame, at: time, quantizer: QualityGovernor.still, isKey: false)
    }

    func holdLastFrame(until time: CMTime) {
        guard let lastFrame, time > lastTime else { return }
        submit(lastFrame, at: time, quantizer: QualityGovernor.still, isKey: false)
    }

    func finish() {
        VTCompressionSessionCompleteFrames(session, untilPresentationTimeStamp: .invalid)
    }

    private func submit(_ frame: CVPixelBuffer, at time: CMTime, quantizer: Double, isKey: Bool) {
        var options: [CFString: Any] = setsQuantizer ? [kVTEncodeFrameOptionKey_BaseFrameQP: Int(quantizer.rounded())] : [:]
        if isKey { options[kVTEncodeFrameOptionKey_ForceKeyFrame] = true }
        waiting += 1
        let status = VTCompressionSessionEncodeFrame(
            session, imageBuffer: frame, presentationTimeStamp: time, duration: .invalid,
            frameProperties: options as CFDictionary, infoFlagsOut: nil
        ) { [weak self, queue] status, _, sample in
            nonisolated(unsafe) let sample = sample
            queue.async { [weak self] in self?.received(status, sample) }
        }
        lastTime = time
        if isKey { lastKeyTime = time }
        if status != noErr {
            waiting -= 1
            output(.failure(.writerFailed("the video encoder refused a frame (\(status))")))
        }
    }

    private func received(_ status: OSStatus, _ sample: CMSampleBuffer?) {
        waiting -= 1
        guard status == noErr else {
            output(.failure(.writerFailed("the video encoder failed (\(status))")))
            return
        }
        guard let sample else {
            droppedFrames += 1
            return
        }
        governor = governor.adding(bytes: CMSampleBufferGetTotalSampleSize(sample), at: sample.presentationTimeStamp.seconds)
        output(.success(sample))
    }
}
