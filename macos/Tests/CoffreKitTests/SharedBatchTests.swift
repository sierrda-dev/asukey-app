import XCTest
@testable import CoffreKit

/// Modifications groupées d'un coffre partagé et import.
final class SharedBatchTests: XCTestCase {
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
        Vault.keepsUnsaved = false
        FileIO.write = { data, url in try data.write(to: url, options: [.atomic]) }
        try? FileManager.default.removeItem(at: folder)
    }

    private func vault(_ name: String = "essai") async throws -> Vault {
        try await Vault.create(url: folder.appendingPathComponent(name + ".vault"), password: "Un-mot-de-passe-solide-1", firstName: name)
    }

    private func share(_ v: Vault, _ name: String = "Famille") throws -> (id: String, file: URL) {
        let id = try v.addVault(name: name, color: "#1a6ef5")
        let file = folder.appendingPathComponent(name + "." + ShareCrypto.fileExtension)
        try v.makeShared(id, file: file)
        return (id, file)
    }

    private func note(_ v: Vault, _ vaultId: String? = nil, _ title: String = "Note") throws -> Item {
        var it = Item.new(category: .note, vaultId: vaultId ?? v.defaultVaultId, by: "")
        it.title = title
        try v.upsert(it)
        return v.item(it.id)!
    }

    private func move(_ v: Vault, _ it: Item, to vaultId: String) throws {
        var moved = it
        moved.vaultId = vaultId
        try v.upsert(moved)
    }

    private func countWrites() -> () -> [String: Int] {
        nonisolated(unsafe) var writes: [String: Int] = [:]
        FileIO.write = { data, url in writes[url.lastPathComponent, default: 0] += 1; try data.write(to: url, options: [.atomic]) }
        return { writes }
    }

    private func failWrites(to file: URL) {
        let name = file.lastPathComponent
        FileIO.write = { data, url in
            if url.lastPathComponent == name { throw NSError(domain: NSCocoaErrorDomain, code: 640) }
            try data.write(to: url, options: [.atomic])
        }
    }

    private func reopen(_ v: Vault) throws -> Vault { try Vault.open(url: v.url, dataKey: v.dataKeyForKeychain) }

    private func csv(_ n: Int) throws -> ImportResult {
        try Importers.csv("name,url,username,password\n" + (0..<n).map { "Site \($0),https://exemple\($0).fr,moi,pw\($0)" }.joined(separator: "\n"))
    }

    func testBatchWritesSharedFileOnce() async throws {
        let v = try await vault()
        let s = try share(v)
        let list = try (0..<4).map { try note(v, nil, "N\($0)") }
        let writes = countWrites()
        try v.batch { for it in list { try move(v, it, to: s.id) } }
        XCTAssertEqual(writes()[s.file.lastPathComponent], 1)
        XCTAssertEqual(writes()[v.url.lastPathComponent], 1)
        try v.batch { for it in list { try v.setArchived(it.id, true) } }
        XCTAssertEqual(writes()[s.file.lastPathComponent], 2)
        let again = try reopen(v)
        for it in list {
            XCTAssertEqual(again.item(it.id)?.vaultId, s.id)
            XCTAssertEqual(again.item(it.id)?.archived, true)
        }
        try v.batch { for it in list { try move(v, v.item(it.id)!, to: v.defaultVaultId) } }
        XCTAssertEqual(writes()[s.file.lastPathComponent], 3)
        XCTAssertEqual(try reopen(v).items.filter { $0.vaultId == v.defaultVaultId }.count, 4)
    }

    func testBatchKeepsWhatWasDoneBeforeAnError() async throws {
        let v = try await vault()
        let s = try share(v)
        let it = try note(v, s.id)
        XCTAssertThrowsError(try v.batch { try v.setArchived(it.id, true); throw VaultError("NOT_FOUND") })
        XCTAssertEqual(try reopen(v).item(it.id)?.archived, true)
    }

    func testBatchMergesChangesFromDisk() async throws {
        let v = try await vault()
        let s = try share(v)
        let mine = try note(v, s.id, "Moi")
        let other = try reopen(v)
        let theirs = try note(other, s.id, "Autre")
        try v.batch { try v.setArchived(mine.id, true) }
        let again = try reopen(v)
        XCTAssertNotNil(again.item(theirs.id))
        XCTAssertEqual(again.item(mine.id)?.archived, true)
    }

    func testFailedSharedWriteUndoesTheBatch() async throws {
        let v = try await vault()
        let s = try share(v)
        let personal = try note(v)
        let shared = try note(v, s.id, "Partagée")
        let att = try v.addAttachment(itemId: personal.id, name: "a.txt", content: Data("bonjour".utf8))
        let att2 = try v.addAttachment(itemId: shared.id, name: "b.txt", content: Data("salut".utf8))
        let before = v.data
        failWrites(to: s.file)
        XCTAssertThrowsError(try v.batch {
            try move(v, v.item(personal.id)!, to: s.id)
            try v.purge(shared.id)
        })
        XCTAssertEqual(v.data["items"], before["items"])
        XCTAssertEqual(v.data["tombs"], before["tombs"])
        XCTAssertEqual(v.item(personal.id)?.vaultId, v.defaultVaultId)
        XCTAssertEqual(v.item(shared.id)?.vaultId, s.id)
        XCTAssertEqual(try v.readAttachment(itemId: personal.id, attachmentId: att.id), Data("bonjour".utf8))
        XCTAssertEqual(try v.readAttachment(itemId: shared.id, attachmentId: att2.id), Data("salut".utf8))
        FileIO.write = { data, url in try data.write(to: url, options: [.atomic]) }
        try v.batch { try move(v, v.item(personal.id)!, to: s.id) }
        XCTAssertEqual(try v.readAttachment(itemId: personal.id, attachmentId: att.id), Data("bonjour".utf8))
    }

    func testFailedSecondSharedWriteUndoesTheFirst() async throws {
        let v = try await vault()
        let a = try share(v, "A"), b = try share(v, "B")
        let it = try note(v, a.id)
        let original = try Data(contentsOf: b.file)
        failWrites(to: a.file)
        XCTAssertThrowsError(try v.batch { try move(v, it, to: b.id) })
        XCTAssertEqual(try Data(contentsOf: b.file), original)
        XCTAssertEqual(v.items.map(\.vaultId), [a.id])
        XCTAssertEqual(try reopen(v).items.map(\.vaultId), [a.id])
    }

    func testBatchChecksPermissionOnDisk() async throws {
        let owner = try await vault("owner"), member = try await vault("member")
        let s = try share(owner)
        let it = try note(owner, s.id)
        let person = try owner.invite(s.id, code: try member.myShareCode(), role: "editor")
        try member.join(try member.previewJoin(s.file))
        try owner.setRole(s.id, memberId: person.id, role: "viewer")
        XCTAssertThrowsError(try member.batch { try member.setArchived(it.id, true) }) {
            XCTAssertEqual(($0 as? ShareError)?.code, "READ_ONLY")
        }
        XCTAssertEqual(member.item(it.id)?.archived, false)
        XCTAssertFalse(member.canEdit(s.id))
        XCTAssertEqual(try reopen(owner).item(it.id)?.archived, false)
    }

    func testSharedImportWritesOnce() async throws {
        let v = try await vault()
        let s = try share(v)
        let r = try csv(6)
        let writes = countWrites()
        XCTAssertEqual(try v.importItems(r, into: s.id), 6)
        XCTAssertEqual(writes()[s.file.lastPathComponent], 1)
        XCTAssertEqual(writes()[v.url.lastPathComponent], 1)
        XCTAssertEqual(try reopen(v).items.filter { $0.vaultId == s.id }.count, 6)
        failWrites(to: s.file)
        XCTAssertThrowsError(try v.importItems(try csv(2), into: s.id))
        XCTAssertEqual(v.items.count, 6)
    }

    func testPersonalImport() async throws {
        let v = try await vault()
        _ = try note(v)
        let writes = countWrites()
        XCTAssertEqual(try v.importItems(try csv(5), into: v.defaultVaultId), 5)
        XCTAssertEqual(writes()[v.url.lastPathComponent], 1)
        let items = try reopen(v).items
        XCTAssertEqual(items.map(\.title), ["Note"] + (0..<5).map { "Site \($0)" })
        XCTAssertTrue(items.allSatisfy { $0.vaultId == v.defaultVaultId })
        XCTAssertEqual(items.last?.json["by"]?.string, "essai")
    }

    // MARK: Déplacements entre plusieurs fichiers

    private func places(_ v: Vault, _ id: String) -> [String] { v.items.filter { $0.id == id }.map(\.vaultId).sorted() }

    /// Vérifie chaque façon de déplacer un élément d'un fichier à un autre.
    private func eachMove(_ check: (Vault, Item, String) throws -> Void) async throws {
        let v = try await vault()
        let a = try share(v, "A"), b = try share(v, "B")
        let home = v.defaultVaultId
        for (from, to) in [(a.id, b.id), (a.id, home), (home, a.id)] {
            let it = try note(v, from)
            try check(v, it, to)
            FileIO.write = { data, url in try data.write(to: url, options: [.atomic]) }
            for x in v.items where x.id == it.id { try v.purge(x.id) }
        }
    }

    func testMoveSurvivesAStopBetweenWrites() async throws {
        try await eachMove { v, it, to in
            let files = [v.url] + v.shared.values.compactMap(\.url)
            nonisolated(unsafe) var snapshots: [[URL: Data]] = []
            FileIO.write = { data, url in
                try data.write(to: url, options: [.atomic])
                snapshots.append(Dictionary(uniqueKeysWithValues: files.map { ($0, try! Data(contentsOf: $0)) }))
            }
            try v.batch { try move(v, it, to: to) }
            FileIO.write = { data, url in try data.write(to: url, options: [.atomic]) }
            XCTAssertEqual(places(try reopen(v), it.id), [to])
            XCTAssertGreaterThanOrEqual(snapshots.count, 2)
            for snap in snapshots {
                for (u, d) in snap { try d.write(to: u) }
                XCTAssertFalse(places(try reopen(v), it.id).isEmpty)
            }
            for (u, d) in snapshots.last! { try d.write(to: u) }
        }
    }

    func testFailedLaterWriteLeavesMemoryLikeDisk() async throws {
        try await eachMove { v, it, to in
            Vault.keepsUnsaved = true
            defer { Vault.keepsUnsaved = false }
            nonisolated(unsafe) var writes = 0
            FileIO.write = { data, url in
                writes += 1
                if writes == 2 { throw NSError(domain: NSCocoaErrorDomain, code: 640) }
                try data.write(to: url, options: [.atomic])
            }
            XCTAssertThrowsError(try v.batch { try move(v, it, to: to) })
            XCTAssertNil(v.unsaved)
            XCTAssertEqual(places(v, it.id), [it.vaultId])
            XCTAssertEqual(places(try reopen(v), it.id), [it.vaultId])
        }
    }

    func testFailedUndoLeavesMemoryLikeDisk() async throws {
        try await eachMove { v, it, to in
            nonisolated(unsafe) var writes = 0
            FileIO.write = { data, url in
                writes += 1
                if writes >= 2 { throw NSError(domain: NSCocoaErrorDomain, code: 640) }
                try data.write(to: url, options: [.atomic])
            }
            XCTAssertThrowsError(try v.batch { try move(v, it, to: to) })
            XCTAssertEqual(places(v, it.id), [it.vaultId, to].sorted())
            XCTAssertEqual(places(try reopen(v), it.id), places(v, it.id))
            FileIO.write = { data, url in try data.write(to: url, options: [.atomic]) }
            try v.save()
            XCTAssertEqual(places(try reopen(v), it.id), places(v, it.id))
        }
    }

    func testSwapBetweenFilesKeepsBothItems() async throws {
        let v = try await vault()
        let a = try share(v, "A"), b = try share(v, "B")
        let home = v.defaultVaultId
        for (x, y) in [(a.id, b.id), (a.id, home)] {
            let one = try note(v, x), two = try note(v, y)
            let files = [v.url] + v.shared.values.compactMap(\.url)
            nonisolated(unsafe) var snapshots: [[URL: Data]] = []
            FileIO.write = { data, url in
                try data.write(to: url, options: [.atomic])
                snapshots.append(Dictionary(uniqueKeysWithValues: files.map { ($0, try! Data(contentsOf: $0)) }))
            }
            try v.batch { try move(v, one, to: y); try move(v, two, to: x) }
            FileIO.write = { data, url in try data.write(to: url, options: [.atomic]) }
            let after = try reopen(v)
            XCTAssertEqual(places(after, one.id), [y])
            XCTAssertEqual(places(after, two.id), [x])
            for snap in snapshots {
                for (u, d) in snap { try d.write(to: u) }
                let mid = try reopen(v)
                XCTAssertFalse(places(mid, one.id).isEmpty)
                XCTAssertFalse(places(mid, two.id).isEmpty)
            }
            for (u, d) in snapshots.last! { try d.write(to: u) }
        }
    }

    func testArchivedSourceIsWrittenAfterDestination() async throws {
        let v = try await vault()
        let a = try share(v, "A"), b = try share(v, "B")
        let stays = try note(v, a.id), goes = try note(v, a.id)
        nonisolated(unsafe) var order: [String] = []
        FileIO.write = { data, url in order.append(url.lastPathComponent); try data.write(to: url, options: [.atomic]) }
        try v.batch { try v.setArchived(stays.id, true); try move(v, goes, to: b.id) }
        XCTAssertEqual(order, [b.file.lastPathComponent, a.file.lastPathComponent, v.url.lastPathComponent])
    }

    func testAttachmentIsCopiedBeforeTheMoveIsWritten() async throws {
        let v = try await vault()
        let s = try share(v)
        let it = try note(v, s.id)
        let att = try v.addAttachment(itemId: it.id, name: "a.txt", content: Data("bonjour".utf8))
        let src = v.attachmentDir(for: s.id).appendingPathComponent(att.id + ".bin")
        let dst = v.attachmentDir(for: v.defaultVaultId).appendingPathComponent(att.id + ".bin")
        nonisolated(unsafe) var both = true
        FileIO.write = { data, url in
            both = both && FileManager.default.fileExists(atPath: src.path) && FileManager.default.fileExists(atPath: dst.path)
            try data.write(to: url, options: [.atomic])
        }
        try v.batch { try move(v, v.item(it.id)!, to: v.defaultVaultId) }
        XCTAssertTrue(both)
        XCTAssertFalse(FileManager.default.fileExists(atPath: src.path))
        XCTAssertEqual(try v.readAttachment(itemId: it.id, attachmentId: att.id), Data("bonjour".utf8))
    }

    func testFailedBatchKeepsEarlierUnsavedChanges() async throws {
        let v = try await vault()
        let s = try share(v)
        let it = try note(v, s.id)
        Vault.keepsUnsaved = true
        failWrites(to: v.url)
        let waiting = try note(v, nil, "En attente")
        XCTAssertNotNil(v.unsaved)
        // Le coffre principal s'écrit, puis le fichier partagé échoue : l'écriture du principal est défaite.
        failWrites(to: s.file)
        XCTAssertThrowsError(try v.batch { try move(v, it, to: v.defaultVaultId) })
        XCTAssertNotNil(v.unsaved)
        XCTAssertNotNil(v.item(waiting.id))
        XCTAssertEqual(places(v, it.id), [s.id])
        FileIO.write = { data, url in try data.write(to: url, options: [.atomic]) }
        try v.save()
        XCTAssertNil(v.unsaved)
        let again = try reopen(v)
        XCTAssertNotNil(again.item(waiting.id))
        XCTAssertEqual(places(again, it.id), [s.id])
    }

    func testUndoKeepsAnotherMembersChange() async throws {
        let v = try await vault()
        let a = try share(v, "A"), b = try share(v, "B")
        let it = try note(v, a.id)
        let other = try reopen(v)
        nonisolated(unsafe) var theirs: String?
        FileIO.write = { data, url in
            if url.lastPathComponent == a.file.lastPathComponent, theirs == nil {
                theirs = ""
                var x = Item.new(category: .note, vaultId: b.id, by: ""); x.title = "Autre membre"; try other.upsert(x); theirs = x.id
                throw NSError(domain: NSCocoaErrorDomain, code: 640)
            }
            try data.write(to: url, options: [.atomic])
        }
        XCTAssertThrowsError(try v.batch { try move(v, it, to: b.id) })
        FileIO.write = { data, url in try data.write(to: url, options: [.atomic]) }
        let id = try XCTUnwrap(theirs)
        XCTAssertNotNil(v.item(id))
        XCTAssertNotNil(try reopen(v).item(id))
        XCTAssertFalse(places(v, it.id).isEmpty)
        XCTAssertEqual(places(v, it.id), places(try reopen(v), it.id))
    }

    func testUndoKeepsAnotherDevicesChange() async throws {
        let v = try await vault()
        let s = try share(v)
        let it = try note(v, s.id)
        let other = try reopen(v)
        nonisolated(unsafe) var theirs: String?
        FileIO.write = { data, url in
            if url.lastPathComponent == s.file.lastPathComponent, theirs == nil {
                theirs = ""
                var x = Item.new(category: .note, vaultId: other.defaultVaultId, by: ""); x.title = "Autre appareil"; try other.upsert(x); theirs = x.id
                throw NSError(domain: NSCocoaErrorDomain, code: 640)
            }
            try data.write(to: url, options: [.atomic])
        }
        XCTAssertThrowsError(try v.batch { try move(v, it, to: v.defaultVaultId) })
        FileIO.write = { data, url in try data.write(to: url, options: [.atomic]) }
        let id = try XCTUnwrap(theirs)
        XCTAssertNotNil(v.item(id))
        XCTAssertNotNil(try reopen(v).item(id))
        XCTAssertEqual(places(v, it.id), places(try reopen(v), it.id))
    }
}
