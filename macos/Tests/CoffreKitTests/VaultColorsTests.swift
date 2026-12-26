import XCTest
@testable import CoffreKit

/// Couleurs des coffres : bien différentes par défaut, sans toucher à un choix déjà fait.
final class VaultColorsTests: XCTestCase {
    private let palette = ["#1a6ef5", "#7c3aed", "#db2777", "#dc2626", "#ea580c", "#ca8a04", "#16a34a", "#0d9488", "#475569"]
    private var folder: URL!

    override func setUpWithError() throws {
        Vault.seenStore = nil
        folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
    }

    override func tearDown() { try? FileManager.default.removeItem(at: folder) }

    func testEveryColorIsUsedBeforeOneComesBack() {
        var used: [String] = []
        for _ in palette { used.append(Vault.distinctColor(from: palette, used: used)) }
        XCTAssertEqual(Set(used), Set(palette))
        XCTAssertEqual(used.first, "#1a6ef5")
        XCTAssertTrue(palette.contains(Vault.distinctColor(from: palette, used: used)))
    }

    func testTwinVaultsGetDifferentColors() async throws {
        let v = try await Vault.create(url: folder.appendingPathComponent("essai.vault"), password: "Un-mot-de-passe-solide-1")
        let first = v.vaults[0]
        let second = try v.addVault(name: "LRDP", color: first.color)
        let third = try v.addVault(name: "Voisin", color: "#0570EB")
        try v.spreadColors(palette: palette, settled: [])
        let again = try Vault.open(url: v.url, dataKey: v.dataKeyForKeychain)
        XCTAssertEqual(again.vaults.map(\.name), ["Personnel", "LRDP", "Voisin"])
        XCTAssertEqual(again.vaults[0].color, first.color)
        XCTAssertGreaterThan(Vault.distance(again.vaults[0].color, again.vaults[1].color), 0.2)
        XCTAssertGreaterThan(Vault.distance(again.vaults[1].color, again.vaults[2].color), 0.1)

        // Deux fois la même couleur, choisie exprès : elle reste.
        try v.renameVault(second, name: "LRDP", color: first.color)
        try v.spreadColors(palette: palette, settled: [first.id, second, third])
        XCTAssertEqual(v.vaults[1].color, first.color)
    }
}
