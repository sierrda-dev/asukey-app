import XCTest
@testable import CoffreKit

/// 1.0.2 : deux modifications de la même fiche faites sans se voir sont gardées toutes les deux (mêmes cas que V102ConflictTests.cs).
final class ConflictTests: XCTestCase {
    private var folder: URL!
    private var a: Vault!
    private var b: Vault!
    private var id = ""

    override func setUp() async throws {
        Kdf.targetOverride = .default
        Vault.seenStore = nil
        Vault.sharedLocations = nil
        Vault.keepsUnsaved = false
        folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        a = try await Vault.create(url: folder.appendingPathComponent("a.vault"), password: "Un-mot-de-passe-solide-1", firstName: "essai")
        var it = Item.new(category: .login, vaultId: a.defaultVaultId, by: "")
        it.title = "Banque"; it.setField("password", "depart"); it.notes = "n0"
        try a.upsert(it)
        id = it.id
        let other = folder.appendingPathComponent("b.vault")
        try FileManager.default.copyItem(at: a.url, to: other)
        b = try Vault.open(url: other, dataKey: a.dataKeyForKeychain)
        pause()
    }

    override func tearDown() {
        try? FileManager.default.removeItem(at: folder)
    }

    private func pause() { Thread.sleep(forTimeInterval: 0.005) }

    private func set(_ v: Vault, _ change: (inout Item) -> Void) throws {
        var it = try XCTUnwrap(v.item(id))
        change(&it)
        try v.upsert(it)
        pause()
    }

    /// Fusionne dans les deux sens, comme deux appareils qui échangent leur fichier ; le résultat doit être le même.
    private func sync() throws {
        let fromA = a.data, fromB = b.data
        a.edit { _ = Merge.merge(local: &$0, remote: fromB, remoteNewer: false) }
        b.edit { _ = Merge.merge(local: &$0, remote: fromA, remoteNewer: false) }
        XCTAssertEqual(a.item(id)?.json.canonical(), b.item(id)?.json.canonical(), "même fiche des deux côtés")
        let again = b.data
        var copy = a.data
        _ = Merge.merge(local: &copy, remote: again, remoteNewer: false)
        XCTAssertEqual(copy["items"]?.canonical(), a.data["items"]?.canonical(), "stable")
    }

    func testBothVersionsAreKept() throws {
        try set(a) { $0.setField("password", "depuis A") }
        try set(b) { $0.notes = "depuis B" }
        try sync()
        let it = try XCTUnwrap(a.item(id))
        XCTAssertEqual(it.notes, "depuis B")
        XCTAssertEqual(it.conflicts.map { $0.item.field("password") }, ["depuis A"])
        XCTAssertEqual(it.differences(with: it.conflicts[0].item).map(\.id), ["field.password", "notes"])
    }

    func testNoFalseAlarm() throws {
        for n in 0..<25 { try set(a) { $0.notes = "a\(n)" } }
        try sync()
        XCTAssertTrue(b.item(id)!.conflicts.isEmpty)
        try a.setArchived(id, true); pause()
        try set(b) { $0.notes = "c" }
        try sync()
        XCTAssertTrue(a.item(id)!.conflicts.isEmpty)
        try a.restoreVersion(id, index: 0); pause()
        try sync()
        XCTAssertTrue(b.item(id)!.conflicts.isEmpty)
    }

    func testThreeChoices() throws {
        for choice in 0..<3 {
            try set(a) { $0.setField("password", "depuis A \(choice)") }
            try set(b) { $0.setField("password", "depuis B \(choice)") }
            try sync()
            let t = try XCTUnwrap(a.item(id)?.conflicts.first?.id)
            var extra: String?
            switch choice {
            case 0: try a.keepCurrentVersion(id, conflict: t)
            case 1: try a.useOtherVersion(id, conflict: t)
            default: extra = try a.keepBothVersions(id, conflict: t, title: "Banque (autre version)")
            }
            pause()
            try sync()
            let it = try XCTUnwrap(b.item(id))
            XCTAssertTrue(it.conflicts.isEmpty, "choix \(choice)")
            XCTAssertEqual(it.field("password"), choice == 1 ? "depuis A 1" : "depuis B \(choice)")
            let kept = (it.json["versions"]?.array ?? []).compactMap { $0["item"]?["fields"]?["password"]?.string }
            XCTAssertTrue(kept.contains(choice == 1 ? "depuis B 1" : "depuis A \(choice)"))
            if let extra { XCTAssertEqual(b.item(extra)?.field("password"), "depuis A 2") }
            XCTAssertThrowsError(try a.keepCurrentVersion(id, conflict: t))
        }
    }

    func testEditedWhileOpen() throws {
        var editing = try XCTUnwrap(a.item(id))
        editing.notes = "saisie longue"
        try set(b) { $0.setField("password", "nouveau") }
        try sync()
        try a.upsert(editing); pause()
        XCTAssertEqual(a.item(id)?.notes, "saisie longue")
        XCTAssertEqual(a.item(id)?.conflicts.map { $0.item.field("password") }, ["nouveau"])
        try sync()
    }

    func testPendingPasswordIsNotLost() throws {
        try a.setPendingPassword(id, "choisi sur A"); pause()
        try set(b) { $0.notes = "autre chose" }
        try sync()
        XCTAssertEqual(b.item(id)?.conflicts.first?.item.pendingPassword, "choisi sur A")
    }
}
