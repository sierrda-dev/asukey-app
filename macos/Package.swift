// swift-tools-version:6.0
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
        .executable(name: "asukey-autofill", targets: ["AutoFillHost"]),
    ],
    targets: [
        .target(name: "CoffreKit", path: "Sources/CoffreKit"),
        // Remplissage dans Safari et les apps : l'interface, puis le programme de l'extension. scripts/build-app.sh l'embarque
        // dans l'app quand la signature Apple le permet (docs/MAC-AUTOFILL.md).
        .target(name: "CoffreAutoFill", dependencies: ["CoffreKit"], path: "Sources/CoffreAutoFill"),
        .executableTarget(name: "AutoFillHost", dependencies: ["CoffreAutoFill"], path: "Sources/AutoFillHost"),
        .executableTarget(name: "CoffreMac", dependencies: ["CoffreKit"], path: "Sources/CoffreMac"),
    ] + tests
)
