import CoreVideo
import Foundation
import SvtAv1Enc

final class AV1Encoder {
    static let quality = 41
    static let preset = 9
    static let keyFrameSeconds = 10
    static let parallelism = ProcessInfo.processInfo.physicalMemory < 15 << 30 ? 3 : 4

    struct Packet {
        let data: Data
        let frame: Int
        let isKey: Bool
    }

    let header: Data
    private let handle: UnsafeMutablePointer<EbComponentType>
    private let width: Int
    private let height: Int
    private var blue: [UInt8]
    private var red: [UInt8]

    private static let silenceLog: Void = svt_av1_set_log_callback({ _, _, _, _, _ in }, nil)

    init(width: Int, height: Int, framesPerSecond: Int, color: VideoColorTags) throws {
        _ = Self.silenceLog
        var made: UnsafeMutablePointer<EbComponentType>?
        var configuration = EbSvtAv1EncConfiguration()
        guard svt_av1_enc_init_handle(&made, &configuration) == EB_ErrorNone, let made else {
            throw RecordingError.smallFileFailed("the encoder did not start")
        }
        do {
            header = try Self.start(
                made, &configuration, Self.settings(width, height, framesPerSecond, color)
            )
        } catch {
            svt_av1_enc_deinit_handle(made)
            throw error
        }
        handle = made
        self.width = width
        self.height = height
        let chromaCount = (width / 2) * (height / 2)
        blue = [UInt8](repeating: 0, count: chromaCount)
        red = blue
    }

    deinit {
        svt_av1_enc_deinit(handle)
        svt_av1_enc_deinit_handle(handle)
    }

    private static func settings(_ width: Int, _ height: Int, _ framesPerSecond: Int, _ color: VideoColorTags) -> [(String, Int)] {
        [
            ("width", width), ("height", height), ("fps-num", framesPerSecond), ("fps-denom", 1), ("input-depth", 8),
            ("preset", preset), ("crf", quality), ("keyint", keyFrameSeconds * framesPerSecond), ("scm", 1),
            ("lp", parallelism), ("hierarchical-levels", 3), ("qp-scale-compress-strength", 3),
            ("lookahead", 0), ("enable-tf", 0), ("enable-mfmv", 0),
            ("color-primaries", Int(color.primaries)), ("transfer-characteristics", Int(color.transfer)),
            ("matrix-coefficients", Int(color.matrix)),
        ]
    }

    private static func start(
        _ handle: UnsafeMutablePointer<EbComponentType>, _ configuration: inout EbSvtAv1EncConfiguration,
        _ settings: [(String, Int)]
    ) throws -> Data {
        for (name, value) in settings where svt_av1_enc_parse_parameter(&configuration, name, "\(value)") != EB_ErrorNone {
            throw RecordingError.smallFileFailed("the encoder refused \(name) \(value)")
        }
        guard svt_av1_enc_set_parameter(handle, &configuration) == EB_ErrorNone, svt_av1_enc_init(handle) == EB_ErrorNone else {
            throw RecordingError.smallFileFailed("the encoder refused this video size")
        }
        var stream: UnsafeMutablePointer<EbBufferHeaderType>?
        guard svt_av1_enc_stream_header(handle, &stream) == EB_ErrorNone, let stream, let bytes = stream.pointee.p_buffer else {
            svt_av1_enc_deinit(handle)
            throw RecordingError.smallFileFailed("the encoder gave no stream header")
        }
        defer { svt_av1_enc_stream_header_release(stream) }
        return AV1Format.withoutTemporalDelimiter(Data(bytes: bytes, count: Int(stream.pointee.n_filled_len)))
    }

    func add(_ image: CVPixelBuffer, frame: Int) throws {
        CVPixelBufferLockBaseAddress(image, .readOnly)
        defer { CVPixelBufferUnlockBaseAddress(image, .readOnly) }
        guard CVPixelBufferGetPlaneCount(image) == 2, CVPixelBufferGetWidth(image) == width, CVPixelBufferGetHeight(image) == height,
              let luma = CVPixelBufferGetBaseAddressOfPlane(image, 0), let chroma = CVPixelBufferGetBaseAddressOfPlane(image, 1)
        else { throw RecordingError.smallFileFailed("a frame has the wrong shape") }
        splitChroma(chroma.assumingMemoryBound(to: UInt8.self), stride: CVPixelBufferGetBytesPerRowOfPlane(image, 1))
        let status = blue.withUnsafeMutableBufferPointer { blue in
            red.withUnsafeMutableBufferPointer { red in
                var picture = EbSvtIOFormat()
                picture.luma = luma.assumingMemoryBound(to: UInt8.self)
                picture.cb = blue.baseAddress
                picture.cr = red.baseAddress
                picture.y_stride = UInt32(CVPixelBufferGetBytesPerRowOfPlane(image, 0))
                picture.cb_stride = UInt32(width / 2)
                picture.cr_stride = UInt32(width / 2)
                return withUnsafeMutablePointer(to: &picture) { send($0, frame: frame) }
            }
        }
        guard status == EB_ErrorNone else { throw RecordingError.smallFileFailed("the encoder refused a frame") }
    }

    private func send(_ picture: UnsafeMutablePointer<EbSvtIOFormat>, frame: Int) -> EbErrorType {
        var input = EbBufferHeaderType()
        input.size = UInt32(MemoryLayout<EbBufferHeaderType>.size)
        input.n_filled_len = UInt32(width * height * 3 / 2)
        input.pts = Int64(frame)
        input.pic_type = EB_AV1_INVALID_PICTURE
        return picture.withMemoryRebound(to: UInt8.self, capacity: MemoryLayout<EbSvtIOFormat>.size) { bytes in
            input.p_buffer = bytes
            return svt_av1_enc_send_picture(handle, &input)
        }
    }

    private func splitChroma(_ source: UnsafePointer<UInt8>, stride: Int) {
        let columns = width / 2
        blue.withUnsafeMutableBufferPointer { blue in
            red.withUnsafeMutableBufferPointer { red in
                guard let blue = blue.baseAddress, let red = red.baseAddress else { return }
                for row in 0 ..< height / 2 {
                    let line = source + row * stride
                    let start = row * columns
                    for column in 0 ..< columns {
                        blue[start + column] = line[column * 2]
                        red[start + column] = line[column * 2 + 1]
                    }
                }
            }
        }
    }

    func end() throws {
        var last = EbBufferHeaderType()
        last.size = UInt32(MemoryLayout<EbBufferHeaderType>.size)
        last.flags = UInt32(EB_BUFFERFLAG_EOS)
        last.pic_type = EB_AV1_INVALID_PICTURE
        guard svt_av1_enc_send_picture(handle, &last) == EB_ErrorNone else {
            throw RecordingError.smallFileFailed("the encoder did not finish")
        }
    }

    func nextPacket(afterEnd: Bool) throws -> Packet? {
        var output: UnsafeMutablePointer<EbBufferHeaderType>?
        let status = svt_av1_enc_get_packet(handle, &output, afterEnd ? 1 : 0)
        if status == EB_NoErrorEmptyQueue { return nil }
        guard status == EB_ErrorNone, let packet = output else {
            throw RecordingError.smallFileFailed("the encoder stopped")
        }
        defer { svt_av1_enc_release_out_buffer(&output) }
        guard packet.pointee.n_filled_len > 0, let bytes = packet.pointee.p_buffer else { return nil }
        return Packet(
            data: AV1Format.withoutTemporalDelimiter(Data(bytes: bytes, count: Int(packet.pointee.n_filled_len))),
            frame: Int(packet.pointee.pts), isKey: packet.pointee.pic_type == EB_AV1_KEY_PICTURE
        )
    }
}
