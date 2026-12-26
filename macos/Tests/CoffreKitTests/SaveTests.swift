import XCTest
@testable import CoffreKit

/// Écriture impossible, écriture groupée (1.0.1).
final class SaveTests: XCTestCase {
    private let password = "Un-mot-de-passe-solide-1"
    private var folder: URL!

    override func setUpWithError() throws {
        Vault.seenStore = nil
        folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
    }

    override func tearDown() {
        Vault.keepsUnsaved = false
        FileIO.write = { data, url in try data.write(to: url, options: [.atomic]) }
        try? FileManager.default.removeItem(at: folder)
    }

    private func vault() async throws -> Vault { try await Vault.create(url: folder.appendingPathComponent("essai.vault"), password: password) }
    private func fail(_ code: Int) { FileIO.write = { _, _ in throw NSError(domain: NSCocoaErrorDomain, code: code) } }
    private func note(_ v: Vault) -> Item { var it = Item.new(category: .note, vaultId: v.defaultVaultId, by: ""); it.title = "Note"; return it }

    func testUnsavedIsKeptThenWritten() async throws {
        let v = try await vault()
        Vault.keepsUnsaved = true
        fail(640)
        try v.upsert(note(v))
        XCTAssertEqual(v.unsaved, "Il n'y a plus de place sur le disque.")
        XCTAssertEqual(v.activeItems.count, 1)
        FileIO.write = { data, url in try data.write(to: url, options: [.atomic]) }
        try v.save()
        XCTAssertNil(v.unsaved)
        let again = try Vault.open(url: v.url, dataKey: v.dataKeyForKeychain)
        XCTAssertEqual(again.activeItems.count, 1)
    }

    func testErrorStillThrownByDefault() async throws {
        let v = try await vault()
        fail(513)
        XCTAssertThrowsError(try v.upsert(note(v)))
        XCTAssertNil(v.unsaved)
    }

    /// Mot de passe maître et kit d'urgence : pas écrits, donc pas changés, même si un enregistrement passe ensuite.
    func testKeysRevertWhenNotWritten() async throws {
        let v = try await vault()
        Vault.keepsUnsaved = true
        fail(640)
        XCTAssertThrowsError(try v.changeMasterPassword("Un-autre-mot-de-passe-2"))
        XCTAssertThrowsError(try v.setupRecovery())
        XCTAssertFalse(v.hasRecovery)
        FileIO.write = { data, url in try data.write(to: url, options: [.atomic]) }
        try v.upsert(note(v))
        let again = try await Vault.open(url: v.url, password: password)
        XCTAssertFalse(again.hasRecovery)
        XCTAssertEqual(again.activeItems.count, 1)
    }

    func testBatchWritesOnceAndKeepsWhatWasDone() async throws {
        let v = try await vault()
        nonisolated(unsafe) var writes = 0
        FileIO.write = { data, url in writes += 1; try data.write(to: url, options: [.atomic]) }
        try v.batch { for _ in 0..<5 { try v.upsert(note(v)) } }
        XCTAssertEqual(writes, 1)
        XCTAssertThrowsError(try v.batch { try v.upsert(note(v)); throw VaultError("NOT_FOUND") })
        XCTAssertEqual(writes, 2)
        let again = try Vault.open(url: v.url, dataKey: v.dataKeyForKeychain)
        XCTAssertEqual(again.activeItems.count, 6)
    }
}
