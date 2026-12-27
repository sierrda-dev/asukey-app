import XCTest
@testable import CoffreKit

/// Les pierres tombales ne doivent pas effacer un élément déplacé ou revenu d'un partage.
final class TombstoneTests: XCTestCase {
    private var folder: URL!

    override func setUpWithError() throws {
        Kdf.targetOverride = .default
        Vault.seenStore = nil
        Vault.sharedLocations = nil
        Vault.keepsUnsaved = false
        folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
    }

    override func tearDown() {
        try? FileManager.default.removeItem(at: folder)
    }

    private func vault() async throws -> Vault {
        try await Vault.create(url: folder.appendingPathComponent("essai.vault"), password: "Un-mot-de-passe-solide-1", firstName: "essai")
    }

    private func note(_ v: Vault, _ vaultId: String) throws -> Item {
        var it = Item.new(category: .note, vaultId: vaultId, by: "")
        it.title = "Note"
        try v.upsert(it)
        return v.item(it.id)!
    }

    private func merged(_ local: JSON, _ remote: JSON) -> [JSON] {
        var out = local
        _ = Merge.merge(local: &out, remote: remote, remoteNewer: false)
        return out["items"]?.array ?? []
    }

    func testMoveBetweenPersonalVaultsLeavesNoTomb() async throws {
        let v = try await vault()
        let other = try v.addVault(name: "Archives", color: "#888888")
        let it = try note(v, v.defaultVaultId)
        let before = v.data

        var moved = it
        moved.vaultId = other
        try v.upsert(moved)

        XCTAssertNil(v.data["tombs"]?[it.id])
        let again = try Vault.open(url: v.url, dataKey: v.dataKeyForKeychain)
        XCTAssertNil(again.data["tombs"]?[it.id])
        let items = merged(v.data, before)
        XCTAssertEqual(items.first { $0["id"]?.string == it.id }?["vaultId"]?.string, other)
    }

    func testStopSharingDatesItemsAfterTombs() async throws {
        let v = try await vault()
        let id = try v.addVault(name: "Famille", color: "#1a6ef5")
        let it = try note(v, id)
        try v.makeShared(id, file: folder.appendingPathComponent("Famille." + ShareCrypto.fileExtension))
        // Tombe posée par Windows au début du partage, datée après l'heure actuelle.
        let tomb = Bytes.nowMs() + 60_000
        v.edit { $0["tombs"] = .object([it.id: .number(Double(tomb))]) }
        try v.save()
        let before = v.data

        try v.stopSharing(id)

        let back = try XCTUnwrap(v.item(it.id))
        XCTAssertGreaterThan(back.updated, tomb)
        XCTAssertTrue(merged(v.data, before).contains { $0["id"]?.string == it.id })
    }
}
