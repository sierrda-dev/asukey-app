// swift-tools-version:6.0
import PackageDescription
let package = Package(name: "argon", platforms: [.macOS(.v13)], targets: [.executableTarget(name: "argon", path: "Sources/argon")], swiftLanguageModes: [.v5])
