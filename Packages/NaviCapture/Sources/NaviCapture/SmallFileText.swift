import AVFoundation

enum SmallFileText {
    static func ready(from source: URL, to small: URL) async -> String {
        guard let before = bytes(source), let after = bytes(small) else { return "Small file ready" }
        return ready(before: before, after: after, playsHere: await plays(small))
    }

    static func plays(_ url: URL) async -> Bool {
        (try? await AVAssetImageGenerator(asset: AVURLAsset(url: url)).image(at: .zero)) != nil
    }

    static func ready(before: Int, after: Int, playsHere: Bool) -> String {
        let sizes = "Small file ready: \(size(after)) instead of \(size(before))"
        return playsHere ? sizes : sizes + ". This Mac cannot play it."
    }

    private static func bytes(_ url: URL) -> Int? {
        try? url.resourceValues(forKeys: [.fileSizeKey]).fileSize
    }

    private static func size(_ bytes: Int) -> String {
        let megabytes = Double(bytes) / 1_000_000
        if megabytes < 0.095 { return "\(max(Int((Double(bytes) / 1_000).rounded()), 1)) KB" }
        return String(format: megabytes < 9.95 ? "%.1f MB" : "%.0f MB", megabytes)
    }
}
