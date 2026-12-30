import CoreVideo
import Metal

final class ChromaConverter {
    static let correctionRounds = 2

    struct Frame {
        let buffer: CVPixelBuffer
        let isChanged: Bool
    }

    private let width: Int
    private let height: Int
    private let queue: MTLCommandQueue
    private let shrink: MTLComputePipelineState
    private let correctLuma: MTLComputePipelineState
    private let correctChroma: MTLComputePipelineState
    private let storeChroma: MTLComputePipelineState
    private let findChange: MTLComputePipelineState
    private let changed: MTLBuffer
    private let textures: CVMetalTextureCache
    private let pool: CVPixelBufferPool
    private let luma: MTLTexture
    private let chroma: [MTLTexture]

    init?(width: Int, height: Int) {
        guard width % 2 == 0, height % 2 == 0,
              let device = MTLCreateSystemDefaultDevice(), let queue = device.makeCommandQueue(),
              let library = try? device.makeLibrary(source: Self.source, options: nil)
        else { return nil }

        func pipeline(_ name: String) -> MTLComputePipelineState? {
            library.makeFunction(name: name).flatMap { try? device.makeComputePipelineState(function: $0) }
        }
        func scratch(_ format: MTLPixelFormat, _ width: Int, _ height: Int) -> MTLTexture? {
            let descriptor = MTLTextureDescriptor.texture2DDescriptor(
                pixelFormat: format, width: width, height: height, mipmapped: false
            )
            descriptor.usage = [.shaderRead, .shaderWrite]
            descriptor.storageMode = .private
            return device.makeTexture(descriptor: descriptor)
        }

        var cache: CVMetalTextureCache?
        CVMetalTextureCacheCreate(nil, nil, device, nil, &cache)
        guard let cache, let pool = Self.makePool(width: width, height: height),
              let shrink = pipeline("shrinkChroma"), let correctLuma = pipeline("correctLuma"),
              let correctChroma = pipeline("correctChroma"), let storeChroma = pipeline("storeChroma"),
              let findChange = pipeline("findChange"), let changed = device.makeBuffer(length: 4, options: .storageModeShared),
              let luma = scratch(.r16Float, width, height),
              let first = scratch(.rg16Float, width / 2, height / 2),
              let second = scratch(.rg16Float, width / 2, height / 2)
        else { return nil }

        self.width = width
        self.height = height
        self.queue = queue
        self.shrink = shrink
        self.correctLuma = correctLuma
        self.correctChroma = correctChroma
        self.storeChroma = storeChroma
        self.findChange = findChange
        self.changed = changed
        textures = cache
        self.pool = pool
        self.luma = luma
        chroma = [first, second]
    }

    func convert(_ source: CVPixelBuffer, after last: CVPixelBuffer? = nil) -> Frame? {
        guard CVPixelBufferGetWidth(source) == width, CVPixelBufferGetHeight(source) == height,
              CVPixelBufferGetPixelFormatType(source) == kCVPixelFormatType_32BGRA
        else { return nil }
        var made: CVPixelBuffer?
        CVPixelBufferPoolCreatePixelBuffer(nil, pool, &made)
        guard let output = made,
              let picture = texture(source, .bgra8Unorm, plane: 0, width, height),
              let lumaPlane = texture(output, .r8Unorm, plane: 0, width, height),
              let chromaPlane = texture(output, .rg8Unorm, plane: 1, width / 2, height / 2),
              let commands = queue.makeCommandBuffer(), let encoder = commands.makeComputeCommandEncoder()
        else { return nil }

        run(shrink, on: encoder, [picture.texture, chroma[0]], width / 2, height / 2)
        for round in 0 ..< Self.correctionRounds {
            let current = chroma[round % 2], next = chroma[(round + 1) % 2]
            run(correctLuma, on: encoder, [picture.texture, current, luma], width, height)
            run(correctChroma, on: encoder, [picture.texture, luma, current, next], width / 2, height / 2)
        }
        run(storeChroma, on: encoder, [chroma[Self.correctionRounds % 2], chroma[(Self.correctionRounds + 1) % 2], chromaPlane.texture], width / 2, height / 2)
        run(correctLuma, on: encoder, [picture.texture, chroma[(Self.correctionRounds + 1) % 2], lumaPlane.texture], width, height)
        let before = last.flatMap { last in
            texture(last, .r8Unorm, plane: 0, width, height).flatMap { luma in
                texture(last, .rg8Unorm, plane: 1, width / 2, height / 2).map { (luma, $0) }
            }
        }
        changed.contents().storeBytes(of: before == nil ? 1 : 0, as: UInt32.self)
        if let before {
            encoder.setBuffer(changed, offset: 0, index: 0)
            run(findChange, on: encoder, [lumaPlane.texture, before.0.texture], width, height)
            run(findChange, on: encoder, [chromaPlane.texture, before.1.texture], width / 2, height / 2)
        }
        encoder.endEncoding()
        commands.commit()
        commands.waitUntilCompleted()
        guard commands.status == .completed else { return nil }
        withExtendedLifetime((picture, lumaPlane, chromaPlane, before)) {}
        VideoColor.tag(output)
        return Frame(buffer: output, isChanged: changed.contents().load(as: UInt32.self) != 0)
    }

    private func run(_ pipeline: MTLComputePipelineState, on encoder: MTLComputeCommandEncoder, _ images: [MTLTexture], _ width: Int, _ height: Int) {
        encoder.setComputePipelineState(pipeline)
        for (index, image) in images.enumerated() { encoder.setTexture(image, index: index) }
        let side = pipeline.threadExecutionWidth
        encoder.dispatchThreads(
            MTLSize(width: width, height: height, depth: 1),
            threadsPerThreadgroup: MTLSize(width: side, height: max(pipeline.maxTotalThreadsPerThreadgroup / side, 1), depth: 1)
        )
    }

    private func texture(
        _ buffer: CVPixelBuffer, _ format: MTLPixelFormat, plane: Int, _ width: Int, _ height: Int
    ) -> (holder: CVMetalTexture, texture: MTLTexture)? {
        var made: CVMetalTexture?
        let usage = [kCVMetalTextureUsage: MTLTextureUsage([.shaderRead, .shaderWrite]).rawValue] as CFDictionary
        CVMetalTextureCacheCreateTextureFromImage(nil, textures, buffer, usage, format, width, height, plane, &made)
        guard let made, let texture = CVMetalTextureGetTexture(made) else { return nil }
        return (made, texture)
    }

    private static func makePool(width: Int, height: Int) -> CVPixelBufferPool? {
        var pool: CVPixelBufferPool?
        CVPixelBufferPoolCreate(nil, nil, [
            kCVPixelBufferPixelFormatTypeKey: kCVPixelFormatType_420YpCbCr8BiPlanarVideoRange,
            kCVPixelBufferWidthKey: width, kCVPixelBufferHeightKey: height,
            kCVPixelBufferMetalCompatibilityKey: true,
            kCVPixelBufferIOSurfacePropertiesKey: [:] as CFDictionary,
        ] as CFDictionary, &pool)
        return pool
    }

    private static let source = """
    #include <metal_stdlib>
    using namespace metal;

    constant float3 weights = float3(0.2126, 0.7152, 0.0722);
    constexpr sampler between(coord::pixel, filter::linear, address::clamp_to_edge);

    static float2 difference(float3 rgb) {
        float y = dot(rgb, weights);
        return float2((rgb.b - y) / 1.8556, (rgb.r - y) / 1.5748);
    }

    static float3 shown(float y, float2 c) {
        float r = y + 1.5748 * c.y;
        float b = y + 1.8556 * c.x;
        return saturate(float3(r, (y - 0.2126 * r - 0.0722 * b) / 0.7152, b));
    }

    static float2 spread(texture2d<float, access::sample> chroma, uint2 at) {
        return chroma.sample(between, float2(float(at.x) * 0.5 + 0.5, (float(at.y) + 0.5) * 0.5)).rg;
    }

    static uint2 near(uint2 at, int x, int y, uint2 size) {
        return uint2(clamp(int2(at * 2) + int2(x, y), int2(0), int2(size) - 1));
    }

    kernel void shrinkChroma(texture2d<float, access::read> picture [[texture(0)]],
                             texture2d<float, access::write> chroma [[texture(1)]],
                             uint2 at [[thread_position_in_grid]]) {
        uint2 size = uint2(picture.get_width(), picture.get_height());
        float2 sum = 0;
        for (int y = 0; y < 2; y++) {
            for (int x = -1; x < 2; x++) {
                sum += difference(picture.read(near(at, x, y, size)).rgb) * (x == 0 ? 0.25 : 0.125);
            }
        }
        chroma.write(float4(sum, 0, 0), at);
    }

    kernel void correctLuma(texture2d<float, access::read> picture [[texture(0)]],
                            texture2d<float, access::sample> chroma [[texture(1)]],
                            texture2d<float, access::write> luma [[texture(2)]],
                            uint2 at [[thread_position_in_grid]]) {
        float3 rgb = picture.read(at).rgb;
        float2 c = spread(chroma, at);
        float want = dot(rgb, weights);
        float y = want;
        for (int step = 0; step < 2; step++) {
            y = saturate(y + want - dot(shown(y, c), weights));
        }
        luma.write(float4((16.0 + 219.0 * y) / 255.0), at);
    }

    kernel void correctChroma(texture2d<float, access::read> picture [[texture(0)]],
                              texture2d<float, access::read> luma [[texture(1)]],
                              texture2d<float, access::sample> chroma [[texture(2)]],
                              texture2d<float, access::write> next [[texture(3)]],
                              uint2 at [[thread_position_in_grid]]) {
        uint2 size = uint2(picture.get_width(), picture.get_height());
        float2 sum = 0;
        for (int y = 0; y < 2; y++) {
            for (int x = -1; x < 2; x++) {
                uint2 spot = near(at, x, y, size);
                float bright = (luma.read(spot).r * 255.0 - 16.0) / 219.0;
                float3 missing = picture.read(spot).rgb - shown(bright, spread(chroma, spot));
                sum += difference(missing) * (x == 0 ? 0.25 : 0.125);
            }
        }
        next.write(float4(clamp(chroma.read(at).rg + sum, -0.5, 0.5), 0, 0), at);
    }

    kernel void storeChroma(texture2d<float, access::read> chroma [[texture(0)]],
                            texture2d<float, access::write> rounded [[texture(1)]],
                            texture2d<float, access::write> plane [[texture(2)]],
                            uint2 at [[thread_position_in_grid]]) {
        float2 code = round(128.0 + 224.0 * chroma.read(at).rg);
        rounded.write(float4((code - 128.0) / 224.0, 0, 0), at);
        plane.write(float4(code / 255.0, 0, 0), at);
    }

    kernel void findChange(texture2d<float, access::read> now [[texture(0)]],
                           texture2d<float, access::read> before [[texture(1)]],
                           device atomic_uint &changed [[buffer(0)]],
                           uint2 at [[thread_position_in_grid]]) {
        if (any(now.read(at).rg != before.read(at).rg)) {
            atomic_store_explicit(&changed, 1, memory_order_relaxed);
        }
    }
    """
}
