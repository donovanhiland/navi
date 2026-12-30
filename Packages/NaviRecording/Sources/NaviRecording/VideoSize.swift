import CoreMedia
import VideoToolbox

enum VideoSize {
    static let h264Limit = 4096
    static let h264PixelLimit = 4096 * 2304
    static let hevcLimit = 8192

    static let longestSide: Int = hasHardwareHEVC ? hevcLimit : h264Limit

    static func codec(width: Int, height: Int) -> CMVideoCodecType {
        max(width, height) > h264Limit || width * height > h264PixelLimit ? kCMVideoCodecType_HEVC : kCMVideoCodecType_H264
    }

    private static let hasHardwareHEVC: Bool = {
        var session: VTCompressionSession?
        let status = VTCompressionSessionCreate(
            allocator: nil, width: 7680, height: 4320, codecType: kCMVideoCodecType_HEVC,
            encoderSpecification: [kVTVideoEncoderSpecification_RequireHardwareAcceleratedVideoEncoder: true] as CFDictionary,
            imageBufferAttributes: nil, compressedDataAllocator: nil, outputCallback: nil, refcon: nil,
            compressionSessionOut: &session
        )
        if let session { VTCompressionSessionInvalidate(session) }
        return status == noErr
    }()
}
