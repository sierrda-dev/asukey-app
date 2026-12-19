// swift-tools-version:5.9
// asukey pour macOS (0.1.5.1) et iPhone (dossier ios) : cœur (CoffreKit) compatible octet pour octet avec le format de coffre de la version
// Windows, et application SwiftUI (CoffreMac). Compilation : swift build -c release ; tests : swift test.
import PackageDescription
import Foundation

// Les tests ne sont ajoutés que si leur dossier est présent : la construction marche aussi sans lui.
let testsDir = URL(fileURLWithPath: #filePath).deletingLastPathComponent().appendingPathComponent("Tests/CoffreKitTests").path
let tests: [Target] = FileManager.default.fileExists(atPath: testsDir)
    ? [.testTarget(name: "CoffreKitTests", dependencies: ["CoffreKit"], path: "Tests/CoffreKitTests", resources: [.copy("Fixtures")])]
    : []

let package = Package(
    name: "asukey",
    defaultLocalization: "fr",
    platforms: [.macOS(.v13), .iOS(.v17)],
    products: [
        .library(name: "CoffreKit", targets: ["CoffreKit"]),
        .library(name: "CoffreAutoFill", targets: ["CoffreAutoFill"]),
        .executable(name: "asukey", targets: ["CoffreMac"]),
    ],
    targets: [
        .target(name: "CoffreKit", path: "Sources/CoffreKit"),
        // Compile le Credential Provider (Safari / apps) sans produire d'appex signé — voir docs/MAC-AUTOFILL.md.
        .target(name: "CoffreAutoFill", dependencies: ["CoffreKit"], path: "Sources/CoffreAutoFill"),
        // L'app n'embarque pas l'appex (signature Apple requise) ; CoffreAutoFill se compile à part en CI.
        .executableTarget(name: "CoffreMac", dependencies: ["CoffreKit"], path: "Sources/CoffreMac"),
    ] + tests
)
