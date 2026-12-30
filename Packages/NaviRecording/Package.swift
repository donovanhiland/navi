// swift-tools-version: 6.0
import PackageDescription

let package = Package(
    name: "NaviRecording",
    platforms: [.macOS(.v15)],
    products: [.library(name: "NaviRecording", targets: ["NaviRecording"])],
    dependencies: [.package(path: "../NaviCore")],
    targets: [
        .target(name: "NaviRecording", dependencies: ["NaviCore", "SvtAv1Enc"]),
        .binaryTarget(name: "SvtAv1Enc", path: "Vendor/SvtAv1Enc.xcframework"),
        .testTarget(name: "NaviRecordingTests", dependencies: ["NaviRecording"]),
    ]
)
