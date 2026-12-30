// swift-tools-version:5.9
import PackageDescription

let package = Package(
    name: "CliUsageWidget",
    platforms: [.macOS(.v13)],
    targets: [
        // Platform-neutral logic: models, themes, settings, CLI detection, usage providers.
        .target(name: "CliUsageCore"),
        // AppKit + SwiftUI floating widget and menu bar item.
        .executableTarget(name: "CliUsageWidget", dependencies: ["CliUsageCore"]),
        .testTarget(name: "CliUsageCoreTests", dependencies: ["CliUsageCore"]),
    ]
)
