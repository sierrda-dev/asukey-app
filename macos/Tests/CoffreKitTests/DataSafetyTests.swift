import XCTest
@testable import CoffreKit

/// Protection des données : clés, fichiers illisibles, partages, déplacements, sauvegardes et Mode voyage.
final class DataSafetyTests: XCTestCase {
    private let password = "Un-mot-de-passe-solide-1"
    private var folder: URL!
    private var clock = 0.0

    override func setUpWithError() throws {
        Kdf.targetOverride = Kdf(name: "argon2id", memory: 19456, passes: 2, parallelism: 1)
        Vault.seenStore = nil
        Vault.sharedLocations = nil
        Vault.keepsUnsaved = false
        folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
    }

    override func tearDown() {
        Kdf.targetOverride = .default
        Vault.keepsUnsaved = false
        FileIO.read = { try Data(contentsOf: $0) }
        allowWrites()
        try? FileManager.default.removeItem(at: folder)
    }

    private func vault(_ name: String = "essai") async throws -> Vault {
        try await Vault.create(url: folder.appendingPathComponent(name + ".vault"), password: password, firstName: name)
    }

    private func reopen(_ v: Vault) throws -> Vault { try Vault.open(url: v.url, dataKey: v.dataKeyForKeychain) }

    @discardableResult
    private func note(_ v: Vault, _ vaultId: String? = nil, _ title: String = "Note") throws -> Item {
        var it = Item.new(category: .note, vaultId: vaultId ?? v.defaultVaultId, by: "")
        it.title = title
        try v.upsert(it)
        return v.item(it.id)!
    }

    private func share(_ v: Vault, _ name: String = "Famille") throws -> (id: String, file: URL) {
        let id = try v.addVault(name: name, color: "#1a6ef5")
        let file = folder.appendingPathComponent(name + "." + ShareCrypto.fileExtension)
        try v.makeShared(id, file: file)
        return (id, file)
    }

    private func failWrites(to file: URL) {
        let name = file.lastPathComponent
        FileIO.write = { data, url in
            if url.lastPathComponent == name { throw NSError(domain: NSCocoaErrorDomain, code: 640) }
            try data.write(to: url, options: [.atomic])
        }
    }

    private func allowWrites() { FileIO.write = { data, url in try data.write(to: url, options: [.atomic]) } }

    /// Date de modification distincte, quelle que soit la finesse du disque.
    private func touch(_ url: URL) throws {
        clock += 10
        try FileManager.default.setAttributes([.modificationDate: Date().addingTimeInterval(clock)], ofItemAtPath: url.path)
    }

    private func exists(_ url: URL) -> Bool { FileManager.default.fileExists(atPath: url.path) }

    private func recovery(of v: Vault) throws -> String? {
        try VaultFile.parse(Data(contentsOf: v.url)).recovery?.canonical()
    }

    func testRecoveryKeyFromAnotherDeviceIsKept() async throws {
        let a = try await vault()
        let b = try reopen(a)
        _ = try b.setupRecovery()
        try touch(a.url)
        let kit = try recovery(of: a)
        XCTAssertNotNil(kit)
        try note(a)
        XCTAssertTrue(a.hasRecovery)
        XCTAssertEqual(try recovery(of: a), kit)
    }

    func testFailedBatchAdoptsKeysFromDisk() async throws {
        let a = try await vault()
        let s = try share(a)
        let it = try note(a, s.id)
        let b = try reopen(a)
        let name = s.file.lastPathComponent
        nonisolated(unsafe) var once = true
        FileIO.write = { data, url in
            guard url.lastPathComponent == name, once else { return try data.write(to: url, options: [.atomic]) }
            once = false
            FileIO.write = { d, u in try d.write(to: u, options: [.atomic]) }
            _ = try b.setupRecovery()
            try FileManager.default.setAttributes([.modificationDate: Date().addingTimeInterval(30)], ofItemAtPath: b.url.path)
            throw NSError(domain: NSCocoaErrorDomain, code: 640)
        }
        XCTAssertThrowsError(try a.batch { try a.setArchived(it.id, true) })
        XCTAssertTrue(a.hasRecovery)
        let kit = try recovery(of: a)
        try note(a)
        XCTAssertEqual(try recovery(of: a), kit)
    }

    func testUnreadableOrForeignFileIsNotOverwritten() async throws {
        let v = try await vault()
        let original = try Data(contentsOf: v.url)
        let junk = Data("pas un coffre".utf8)
        try junk.write(to: v.url)
        try touch(v.url)
        XCTAssertFalse(try v.syncFromDisk())
        XCTAssertThrowsError(try note(v)) { XCTAssertEqual(($0 as? WriteRefused)?.code, "UNREADABLE") }
        XCTAssertEqual(try Data(contentsOf: v.url), junk)
        XCTAssertTrue(v.hasPendingWrite)

        let other = try await vault("autre")
        let foreign = try Data(contentsOf: other.url)
        try foreign.write(to: v.url)
        try touch(v.url)
        XCTAssertThrowsError(try v.save()) { XCTAssertEqual(($0 as? WriteRefused)?.code, "SYNC_OTHER") }
        XCTAssertEqual(try Data(contentsOf: v.url), foreign)

        try original.write(to: v.url)
        try touch(v.url)
        try v.save()
        XCTAssertFalse(v.hasPendingWrite)
        XCTAssertEqual(try reopen(v).items.count, 1)
    }

    func testMakeSharedRefusesExistingFileAndLeavesTombs() async throws {
        let v = try await vault()
        let id = try v.addVault(name: "Famille", color: "#1a6ef5")
        let it = try note(v, id)
        let taken = Vault.freeSharedFile(in: folder, name: "Famille")
        try Data("autre".utf8).write(to: taken)
        XCTAssertThrowsError(try v.makeShared(id, file: taken)) { XCTAssertEqual(($0 as? VaultError)?.code, "EXISTS") }
        XCTAssertEqual(try Data(contentsOf: taken), Data("autre".utf8))
        let free = Vault.freeSharedFile(in: folder, name: "Famille")
        XCTAssertNotEqual(free, taken)

        _ = try v.ensureIdentity()
        failWrites(to: v.url)
        XCTAssertThrowsError(try v.makeShared(id, file: free))
        XCTAssertFalse(exists(free))
        XCTAssertFalse(v.isShared(id))
        XCTAssertEqual(v.item(it.id)?.vaultId, id)
        allowWrites()

        try v.makeShared(id, file: free)
        XCTAssertNotNil(v.data["tombs"]?[it.id])
        XCTAssertTrue(try reopen(v).isShared(id))
    }

    func testStopSharingSavesMainBeforeDeleting() async throws {
        let v = try await vault()
        let s = try share(v)
        let it = try note(v, s.id)
        let att = try v.addAttachment(itemId: it.id, name: "a.txt", content: Data("bonjour".utf8))
        let other = try reopen(v)
        let theirs = try note(other, s.id, "Autre")

        failWrites(to: v.url)
        XCTAssertThrowsError(try v.stopSharing(s.id))
        XCTAssertTrue(exists(s.file))
        XCTAssertTrue(v.isShared(s.id))
        XCTAssertEqual(try v.readAttachment(itemId: it.id, attachmentId: att.id), Data("bonjour".utf8))
        allowWrites()

        try v.stopSharing(s.id)
        XCTAssertFalse(exists(s.file))
        let again = try reopen(v)
        XCTAssertNotNil(again.item(theirs.id))
        XCTAssertEqual(try again.readAttachment(itemId: it.id, attachmentId: att.id), Data("bonjour".utf8))
    }

    func testSharedAttachmentsFollowTheFoundFile() async throws {
        let v = try await vault()
        let s = try share(v)
        let it = try note(v, s.id)
        let away = folder.appendingPathComponent("Ailleurs." + ShareCrypto.fileExtension)
        try FileManager.default.moveItem(at: s.file, to: away)
        try v.setSharedFile(s.id, url: away)
        XCTAssertEqual(v.attachmentDir(for: s.id), away.appendingPathExtension("pj"))
        let att = try v.addAttachment(itemId: it.id, name: "a.txt", content: Data("bonjour".utf8))
        XCTAssertTrue(exists(away.appendingPathExtension("pj").appendingPathComponent(att.id + ".bin")))

        v.shared[s.id]?.url = nil
        XCTAssertThrowsError(try v.addAttachment(itemId: it.id, name: "b.txt", content: Data("x".utf8))) {
            XCTAssertEqual(($0 as? VaultError)?.code, "MISSING")
        }
    }

    func testFailedSharedWriteIsReverted() async throws {
        let v = try await vault()
        let s = try share(v)
        let it = try note(v, s.id)
        failWrites(to: s.file)
        XCTAssertThrowsError(try v.setArchived(it.id, true))
        XCTAssertEqual(v.item(it.id)?.archived, false)
        allowWrites()

        let name = s.file.lastPathComponent
        nonisolated(unsafe) var reads = 0
        FileIO.read = { url in
            if url.lastPathComponent == name { reads += 1 }
            return try Data(contentsOf: url)
        }
        try v.setArchived(it.id, true)
        XCTAssertGreaterThan(reads, 0)

        let before = try Data(contentsOf: s.file)
        FileIO.read = { url in
            if url.lastPathComponent == name { throw CocoaError(.fileReadUnknown) }
            return try Data(contentsOf: url)
        }
        XCTAssertThrowsError(try v.setArchived(it.id, false))
        XCTAssertEqual(try Data(contentsOf: s.file), before)
        XCTAssertEqual(v.item(it.id)?.archived, true)
    }

    func testPendingPasskeyIsReleasedOnlyOnceWritten() async throws {
        let v = try await vault()
        let store = AutoFillStore(folder: folder.appendingPathComponent("remplissage"))
        let key = try PasskeyCrypto.create(rpId: "example.com", userHandle: Data([1]), userName: "ada").record
        try store.addPending(key, dataKey: v.dataKeyForKeychain)

        failWrites(to: v.url)
        XCTAssertThrowsError(try v.adoptPendingPasskeys(from: store))
        XCTAssertThrowsError(try v.adoptPendingPasskeys(from: store))
        Vault.keepsUnsaved = true
        XCTAssertTrue(try v.adoptPendingPasskeys(from: store).written.isEmpty)
        Vault.keepsUnsaved = false
        allowWrites()

        let done = try v.adoptPendingPasskeys(from: store)
        XCTAssertEqual(done.written.count, 1)
        XCTAssertTrue(try reopen(v).items.contains { $0.passkeyRecords.contains { $0.id == key.id } })
        store.removePending(done.written)

        let s = try share(v)
        var login = Item.new(category: .login, vaultId: s.id, by: "")
        login.title = "Partagé"; login.setField("url", "https://autre.example"); login.setField("username", "bob")
        try v.upsert(login)
        let shared = try PasskeyCrypto.create(rpId: "autre.example", userHandle: Data([2]), userName: "bob").record
        try store.addPending(shared, dataKey: v.dataKeyForKeychain)
        failWrites(to: s.file)
        XCTAssertThrowsError(try v.adoptPendingPasskeys(from: store))
        allowWrites()
        let next = try v.adoptPendingPasskeys(from: store)
        XCTAssertEqual(next.saved, 1)
        XCTAssertEqual(next.written.count, 1)
        XCTAssertEqual(try reopen(v).item(login.id)?.passkeyRecords.map(\.id), [shared.id])
    }

    func testOnlyFailedMainWritesStayPending() async throws {
        let v = try await vault()
        let s = try share(v)
        let it = try note(v, s.id)
        XCTAssertThrowsError(try v.apply { throw ShareError("READ_ONLY") })
        failWrites(to: s.file)
        XCTAssertThrowsError(try v.apply { try v.setArchived(it.id, true) })
        XCTAssertFalse(v.hasPendingWrite)

        failWrites(to: v.url)
        XCTAssertTrue(try v.apply { try note(v) })
        XCTAssertFalse(try v.apply {})
        XCTAssertTrue(v.hasPendingWrite)
        allowWrites()
        try v.save()
        XCTAssertFalse(v.hasPendingWrite)
    }

    func testPendingPasswordIsRewrittenOnRetry() async throws {
        let v = try await vault()
        let it = try note(v)
        failWrites(to: v.url)
        XCTAssertThrowsError(try v.setPendingPassword(it.id, "Nouveau-1"))
        XCTAssertThrowsError(try v.setPendingPassword(it.id, "Nouveau-1"))
        allowWrites()
        try v.setPendingPassword(it.id, "Nouveau-1")
        XCTAssertEqual(try reopen(v).item(it.id)?.pendingPassword, "Nouveau-1")

        let s = try share(v)
        let shared = try note(v, s.id)
        failWrites(to: s.file)
        XCTAssertThrowsError(try v.setPendingPassword(shared.id, "Nouveau-2"))
        XCTAssertNil(v.item(shared.id)?.pendingPassword)
        allowWrites()
        try v.setPendingPassword(shared.id, "Nouveau-2")
        XCTAssertEqual(try reopen(v).item(shared.id)?.pendingPassword, "Nouveau-2")
    }

    func testMoveWritesDestinationFirst() async throws {
        let v = try await vault()
        let s = try share(v)
        var it = try note(v)
        it.vaultId = s.id
        failWrites(to: s.file)
        XCTAssertThrowsError(try v.upsert(it))
        XCTAssertEqual(v.item(it.id)?.vaultId, v.defaultVaultId)
        XCTAssertEqual(try reopen(v).item(it.id)?.vaultId, v.defaultVaultId)

        nonisolated(unsafe) var order: [String] = []
        FileIO.write = { data, url in order.append(url.lastPathComponent); try data.write(to: url, options: [.atomic]) }
        try v.upsert(it)
        XCTAssertEqual(order.first, s.file.lastPathComponent)
        allowWrites()

        var back = try XCTUnwrap(v.item(it.id))
        back.vaultId = v.defaultVaultId
        try v.upsert(back)
        var again = try XCTUnwrap(v.item(it.id))
        again.vaultId = s.id
        try v.upsert(again)
        XCTAssertEqual(try reopen(v).items.filter { $0.id == it.id }.map(\.vaultId), [s.id])
    }

    func testAttachmentIdsAndNamesAreChecked() async throws {
        XCTAssertTrue(Vault.isAttachmentId(Bytes.newId()))
        XCTAssertTrue(Vault.isAttachmentId("a-B_9"))
        for bad in ["", "..", "../x", "a/b", "a\\b", "a.b"] { XCTAssertFalse(Vault.isAttachmentId(bad), bad) }
        XCTAssertEqual(Vault.attachmentFileName("../../etc/passwd"), "passwd")
        XCTAssertEqual(Vault.attachmentFileName(".."), "piece-jointe")

        let v = try await vault()
        var it = try note(v)
        it.attachments = [AttachmentRef(id: "../dehors", name: "x", size: 1, mime: "text/plain", key: Bytes.base64(Bytes.random(32)), created: 0)]
        try v.upsert(it)
        XCTAssertThrowsError(try v.readAttachment(itemId: it.id, attachmentId: "../dehors")) {
            XCTAssertEqual(($0 as? VaultError)?.code, "INVALID")
        }
    }

    /// Restaurer deux fois : la copie faite avant la première restauration reste intacte.
    func testEachRestoreKeepsItsOwnCopy() async throws {
        let v = try await vault()
        try note(v, nil, "Avant")
        let backup = try Backups.run(vault: v.url, folder: folder.appendingPathComponent("sauvegardes"))
        try note(v, nil, "Précieuse")
        let precious = try Data(contentsOf: v.url)
        for _ in 0..<3 { try Backups.restore(backup.url, to: v.url) }
        let kept = try FileManager.default.contentsOfDirectory(atPath: folder.path).filter { $0.contains("avant-restauration") }
        XCTAssertEqual(kept.count, 3, "une copie par restauration")
        XCTAssertEqual(try Data(contentsOf: v.url.appendingPathExtension("avant-restauration")), precious)
    }

    func testBackupKeepsAttachmentsAndCacheIsOrdered() async throws {
        let v = try await vault()
        let it = try note(v)
        let att = try v.addAttachment(itemId: it.id, name: "a.txt", content: Data("bonjour".utf8))
        XCTAssertTrue(v.hasPersonalAttachments)
        let copy = folder.appendingPathComponent("copie.vault")
        try FileManager.default.copyItem(at: v.url, to: copy)
        let b = try Backups.run(vault: copy, folder: folder.appendingPathComponent("sauvegardes"), attachments: v.attachmentDir(for: v.defaultVaultId))
        let contents = try Backups.contents(b.url)
        try FileManager.default.removeItem(at: b.url)
        XCTAssertEqual(contents.vault, try Data(contentsOf: copy))
        XCTAssertNotNil(contents.attachments[att.id + ".bin"])

        let cache = VaultCache()
        var written: [Data] = []
        XCTAssertFalse(cache.store(Data("rien".utf8)) { written.append($0) })
        let old = cache.ticket(), new = cache.ticket()
        XCTAssertTrue(cache.store(contents.vault, ticket: new) { written.append($0) })
        XCTAssertFalse(cache.store(contents.vault, ticket: old) { written.append($0) })
        let late = cache.ticket()
        cache.remove {}
        XCTAssertFalse(cache.store(contents.vault, ticket: late) { written.append($0) })
        XCTAssertEqual(written.count, 1)
    }

    func testTravelKeepsAttachmentsOnFailureAndAsksOnConflict() async throws {
        let v = try await vault()
        try v.setSafeForTravel(v.defaultVaultId, true)
        let id = try v.addVault(name: "Travail", color: "#1a6ef5")
        let it = try note(v, id)
        let att = try v.addAttachment(itemId: it.id, name: "a.txt", content: Data("bonjour".utf8))
        let now = Date()
        let archive = Vault.freeTravelArchive(in: folder, date: now)

        failWrites(to: v.url)
        XCTAssertThrowsError(try v.enableTravel(archive: archive))
        XCTAssertFalse(v.isTravelMode)
        XCTAssertEqual(try v.readAttachment(itemId: it.id, attachmentId: att.id), Data("bonjour".utf8))
        XCTAssertNotEqual(Vault.freeTravelArchive(in: folder, date: now), archive)
        allowWrites()

        let other = try reopen(v)
        let third = try reopen(v)
        try v.enableTravel(archive: archive)
        try touch(v.url)
        let travelling = try Data(contentsOf: v.url)
        XCTAssertFalse(try other.syncFromDisk())
        XCTAssertTrue(other.travelConflict)
        XCTAssertThrowsError(try other.save()) { XCTAssertEqual(($0 as? WriteRefused)?.code, "TRAVEL_CONFLICT") }
        XCTAssertEqual(try Data(contentsOf: v.url), travelling)
        try other.adoptDisk()
        XCTAssertTrue(other.isTravelMode)
        XCTAssertFalse(other.travelConflict)

        XCTAssertFalse(try third.syncFromDisk())
        try third.keepOverTravelConflict()
        XCTAssertFalse(try reopen(v).isTravelMode)
    }

    func testOwnerCheck() async throws {
        let v = try await vault()
        XCTAssertTrue(OwnerCheck.matches(v.dataKeyForKeychain, vaultKey: v.dataKeyForKeychain))
        XCTAssertFalse(OwnerCheck.matches(Bytes.random(32), vaultKey: v.dataKeyForKeychain))
        XCTAssertFalse(OwnerCheck.matches(nil, vaultKey: v.dataKeyForKeychain))
        XCTAssertFalse(OwnerCheck.kitNeedsCheck(firstLaunch: true, hasRecovery: false))
        XCTAssertTrue(OwnerCheck.kitNeedsCheck(firstLaunch: false, hasRecovery: false))
        XCTAssertTrue(OwnerCheck.kitNeedsCheck(firstLaunch: true, hasRecovery: true))
        // Sans biométrie, le mot de passe maître confirme.
        let ok = try await v.passwordCheck.verify(password)
        let wrong = try await v.passwordCheck.verify(password + "x")
        XCTAssertTrue(ok)
        XCTAssertFalse(wrong)
    }

    /// Réécrit le fichier comme le ferait un appareil resté ouvert avec une ancienne clé de récupération.
    private func rewrite(_ v: Vault, recovery: JSON?, _ change: (inout JSON) -> Void = { _ in }) throws {
        let file = try VaultFile.parse(Data(contentsOf: v.url))
        var j = try JSON.parse(file.decrypt(dataKey: v.dataKeyForKeychain))
        j["updated"] = .number(Double((j["updated"]?.int64 ?? 0) + 1000))
        change(&j)
        let bytes = try VaultFile.encrypt(Data(j.serialized().utf8), dek: v.dataKeyForKeychain, kdf: file.raw["kdf"]!, wrap: file.wrap, recovery: recovery)
        try bytes.write(to: v.url)
        try touch(v.url)
    }

    func testRetiredRecoveryKeyStaysRetired() async throws {
        let v = try await vault()
        _ = try v.setupRecovery()
        let old = try VaultFile.parse(Data(contentsOf: v.url)).recovery
        _ = try v.setupRecovery()
        let kit = try recovery(of: v)

        try rewrite(v, recovery: old)
        XCTAssertTrue(try v.syncFromDisk())
        XCTAssertEqual(try recovery(of: v), kit)
        try rewrite(v, recovery: nil)
        XCTAssertTrue(try v.syncFromDisk())
        XCTAssertEqual(try recovery(of: v), kit)

        let again = try reopen(v)
        try rewrite(again, recovery: old) { $0["retiredRecovery"] = nil }
        _ = try again.syncFromDisk()
        XCTAssertEqual(try recovery(of: again), kit)

        // Kit créé par un appareil 1.0.0 : sans liste des anciennes clés, le journal suffit.
        again.edit { $0["retiredRecovery"] = nil }
        try rewrite(again, recovery: old) { j in
            j["retiredRecovery"] = nil
            j["audit"] = .array((j["audit"]?.array ?? []).filter { $0["a"]?.string != "recovery_setup" })
        }
        _ = try again.syncFromDisk()
        XCTAssertEqual(try recovery(of: again), kit)

        let other = try reopen(again)
        _ = try other.setupRecovery()
        let next = try recovery(of: other)
        let nextBlock = try VaultFile.parse(Data(contentsOf: v.url)).recovery
        try rewrite(again, recovery: nextBlock) { $0["retiredRecovery"] = nil }
        XCTAssertTrue(try again.syncFromDisk())
        XCTAssertEqual(try recovery(of: again), next)
    }

    func testBlockedWriteCanBeResolved() async throws {
        let v = try await vault()
        XCTAssertFalse(try v.syncFromDisk())
        let good = try Data(contentsOf: v.url)
        try Data().write(to: v.url)
        try touch(v.url)
        XCTAssertThrowsError(try note(v))
        XCTAssertFalse(v.writeBlocked)
        XCTAssertGreaterThan(v.refusedWrites, 0)

        let snapshot = try v.snapshot()
        let backup = try Backups.run(snapshot: snapshot, folder: folder.appendingPathComponent("sauvegardes"))
        XCTAssertEqual(try Backups.contents(backup.url).vault, snapshot)

        try good.write(to: v.url)
        try touch(v.url)
        try v.save()
        XCTAssertFalse(v.hasPendingWrite)

        let junk = Data("pas un coffre".utf8)
        try junk.write(to: v.url)
        try touch(v.url)
        XCTAssertThrowsError(try v.save())
        v.refusedSince -= 31_000
        XCTAssertTrue(v.writeBlocked)
        let aside = try XCTUnwrap(try v.setAsideAndSave())
        XCTAssertEqual(try Data(contentsOf: aside), junk)
        XCTAssertFalse(v.hasPendingWrite)
        XCTAssertFalse(v.writeBlocked)
        XCTAssertEqual(try reopen(v).items.count, 1)
        XCTAssertNil(try v.setAsideAndSave())
    }

    func testSharedVaultRecoversByItself() async throws {
        let v = try await vault()
        let s = try share(v)
        let it = try note(v, s.id)
        let name = s.file.lastPathComponent
        FileIO.read = { url in
            if url.lastPathComponent == name { throw CocoaError(.fileReadUnknown) }
            return try Data(contentsOf: url)
        }
        v.reloadShared()
        XCTAssertFalse(v.canEdit(s.id))
        FileIO.read = { try Data(contentsOf: $0) }
        XCTAssertTrue(try v.syncFromDisk())
        XCTAssertTrue(v.canEdit(s.id))

        let good = try Data(contentsOf: s.file)
        try Data().write(to: s.file)
        try touch(s.file)
        XCTAssertThrowsError(try v.setArchived(it.id, true))
        XCTAssertFalse(v.canEdit(s.id))
        try good.write(to: s.file)
        try touch(s.file)
        _ = try v.syncFromDisk()
        XCTAssertTrue(v.canEdit(s.id))
    }

    func testLegacySharedAttachmentsAreStillFound() async throws {
        let v = try await vault()
        let s = try share(v)
        let it = try note(v, s.id)
        let att = try v.addAttachment(itemId: it.id, name: "a.txt", content: Data("bonjour".utf8))
        let away = folder.appendingPathComponent("Ailleurs." + ShareCrypto.fileExtension)
        try FileManager.default.moveItem(at: s.file, to: away)
        v.shared[s.id]?.url = away
        XCTAssertEqual(try v.readAttachment(itemId: it.id, attachmentId: att.id), Data("bonjour".utf8))

        try v.setSharedFile(s.id, url: away)
        XCTAssertTrue(exists(away.appendingPathExtension("pj").appendingPathComponent(att.id + ".bin")))
        try v.stopSharing(s.id)
        XCTAssertEqual(try v.readAttachment(itemId: it.id, attachmentId: att.id), Data("bonjour".utf8))
    }

    func testOneFailingPasskeyDoesNotHoldBackTheOthers() async throws {
        let v = try await vault()
        let s = try share(v)
        var login = Item.new(category: .login, vaultId: s.id, by: "")
        login.title = "Partagé"; login.setField("url", "https://autre.example"); login.setField("username", "bob")
        try v.upsert(login)
        let store = AutoFillStore(folder: folder.appendingPathComponent("remplissage"))
        let shared = try PasskeyCrypto.create(rpId: "autre.example", userHandle: Data([2]), userName: "bob").record
        let mine = try PasskeyCrypto.create(rpId: "example.com", userHandle: Data([1]), userName: "ada").record
        try store.addPending(shared, dataKey: v.dataKeyForKeychain)
        try store.addPending(mine, dataKey: v.dataKeyForKeychain)
        failWrites(to: s.file)
        let r = try v.adoptPendingPasskeys(from: store)
        XCTAssertEqual(r.written.count, 1)
        XCTAssertTrue(try reopen(v).items.contains { $0.passkeyRecords.contains { $0.id == mine.id } })
    }
}
