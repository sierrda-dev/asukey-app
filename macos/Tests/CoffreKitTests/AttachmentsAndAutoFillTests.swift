import CryptoKit
import XCTest
@testable import CoffreKit

/// Pièces jointes, remplissage (matching), passkeys runtime, identité/carte par défaut — sans compte Apple.
final class AttachmentsAndAutoFillTests: XCTestCase {
    override func setUp() { Kdf.targetOverride = .default; Vault.seenStore = nil }
    override func tearDown() { Kdf.targetOverride = .default; Vault.seenStore = nil }

    private func tempVault() async throws -> (URL, Vault) {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        let url = dir.appendingPathComponent("asukey.vault")
        let v = try await Vault.create(url: url, password: "Un-mot-de-passe-solide-1", firstName: "Mac")
        return (url, v)
    }

    func testAttachmentsRoundTripAndTamper() async throws {
        let (_, v) = try await tempVault()
        var it = Item.new(category: .document, vaultId: v.defaultVaultId, by: "Mac")
        it.title = "Passeport"
        try v.upsert(it)
        let content = Data(Bytes.random(50_000))
        let att = try v.addAttachment(itemId: it.id, name: "passeport.pdf", content: content, mime: "application/pdf")
        let file = v.attachmentDir(for: it.vaultId).appendingPathComponent(att.id + ".bin")
        XCTAssertTrue(FileManager.default.fileExists(atPath: file.path))
        XCTAssertEqual(try v.readAttachment(itemId: it.id, attachmentId: att.id), content)

        var raw = try Data(contentsOf: file)
        raw[raw.count - 1] ^= 1
        try raw.write(to: file)
        XCTAssertThrowsError(try v.readAttachment(itemId: it.id, attachmentId: att.id))

        try v.removeAttachment(itemId: it.id, attachmentId: att.id)
        XCTAssertFalse(FileManager.default.fileExists(atPath: file.path))
        XCTAssertTrue(v.item(it.id)?.attachments.isEmpty ?? false)
    }

    func testAutoFillHostMatch() {
        var it = Item.new(category: .login, vaultId: "v", by: "Mac")
        it.setField("url", "https://www.example.com/login")
        it.setField("password", "secret")
        it.setField("username", "ada")
        XCTAssertTrue(AutoFillMatch.matches(it, hosts: ["example.com"]))
        XCTAssertTrue(AutoFillMatch.matches(it, hosts: ["www.example.com"]))
        XCTAssertFalse(AutoFillMatch.matches(it, hosts: ["other.com"]))
        let pairs = AutoFillMatch.passwordItems(from: [it], hosts: ["example.com"])
        XCTAssertEqual(pairs.suggested.count, 1)
        XCTAssertEqual(AutoFillMatch.user(of: it), "ada")
    }

    func testPasskeyAssert() throws {
        let key = P256.Signing.PrivateKey()
        let rec = PasskeyRecord(json: .object([
            "id": .string(Bytes.base64Url(Bytes.random(32))),
            "rpId": .string("example.com"),
            "rpName": .string("Example"),
            "userId": .string(Bytes.base64Url(Bytes.random(16))),
            "userName": .string("ada@example.com"),
            "userDisplayName": .string("Ada"),
            "privateKey": .string(Bytes.base64([UInt8](key.derRepresentation))),
            "alg": .number(-7),
            "created": .number(Double(Bytes.nowMs())),
        ]))
        let clientHash = PasskeyCrypto.clientDataHash(Data(#"{"type":"webauthn.get","challenge":"abc","origin":"https://example.com"}"#.utf8))
        let assertion = try PasskeyCrypto.assert(record: rec, clientDataHash: clientHash)
        XCTAssertEqual(assertion.credentialId, rec.id)
        XCTAssertEqual(assertion.authenticatorData.count, 37)
        XCTAssertFalse(assertion.signature.isEmpty)
        // Signature vérifiable avec la clé publique.
        let pub = key.publicKey
        var msg = assertion.authenticatorData
        msg.append(clientHash)
        XCTAssertTrue(pub.isValidSignature(try P256.Signing.ECDSASignature(derRepresentation: assertion.signature), for: msg))
    }

    /// Création : attestation « none » lisible, clé réutilisable, même disposition que Authenticator.cs.
    func testPasskeyCreate() throws {
        let handle = Data("compte-42".utf8)
        let made = try PasskeyCrypto.create(rpId: "Example.com", userHandle: handle, userName: "ada")
        XCTAssertEqual(made.record.rpId, "example.com")
        XCTAssertEqual(made.record.userHandle, handle)
        XCTAssertEqual(made.record.credentialID, made.credentialID)
        let o = [UInt8](made.attestationObject)
        XCTAssertEqual(o.count, 30 + 164)
        XCTAssertEqual(Array(o[0..<30]), [0xa3, 0x63] + Array("fmt".utf8) + [0x64] + Array("none".utf8) + [0x67] + Array("attStmt".utf8)
                       + [0xa0, 0x68] + Array("authData".utf8) + [0x58, 164])
        let auth = Array(o[30...])
        XCTAssertEqual(auth[0..<32], Array(SHA256.hash(data: Data("example.com".utf8)))[0..<32])
        XCTAssertEqual(auth[32], 0x5d)
        XCTAssertEqual(Array(auth[37..<53]), PasskeyCrypto.aaguid)
        XCTAssertEqual(Array(auth[53..<55]), [0, 32])
        XCTAssertEqual(Data(auth[55..<87]), made.credentialID)
        // La clé publique annoncée au site vérifie bien les connexions suivantes.
        let point = Data(auth[97..<129] + auth[132..<164])
        let pub = try P256.Signing.PublicKey(rawRepresentation: point)
        let hash = Data(Bytes.random(32))
        let signed = try PasskeyCrypto.assert(record: PasskeyRecord(json: made.record.json), clientDataHash: hash, rpId: "example.com")
        XCTAssertTrue(pub.isValidSignature(try P256.Signing.ECDSASignature(derRepresentation: signed.signature), for: signed.authenticatorData + hash))
        XCTAssertThrowsError(try PasskeyCrypto.assert(record: made.record, clientDataHash: hash, rpId: "login.example.com"), "un autre nom de site est refusé")
        XCTAssertThrowsError(try PasskeyCrypto.create(rpId: "com", userHandle: handle, userName: ""))
    }

    /// Copie pour l'extension : réduite, chiffrée comme le coffre, ouverte par le mot de passe maître.
    func testAutoFillCopy() async throws {
        let (url, v) = try await tempVault()
        var it = Item.new(category: .login, vaultId: v.defaultVaultId, by: "Mac")
        it.title = "Exemple"; it.setField("url", "https://example.com"); it.setField("username", "ada"); it.setField("password", "secret-9")
        it.notes = "note privée"
        try v.upsert(it)
        var card = Item.new(category: .card, vaultId: v.defaultVaultId, by: "Mac")
        card.title = "Visa"; card.setField("number", "4111111111111111")
        try v.upsert(card)
        var old = Item.new(category: .login, vaultId: v.defaultVaultId, by: "Mac")
        old.title = "Ancien"; old.setField("password", "x")
        try v.upsert(old); try v.moveToTrash(old.id)

        let store = AutoFillStore(folder: url.deletingLastPathComponent().appendingPathComponent("partage"))
        try store.write(try v.autoFillCopy().encrypted())
        XCTAssertNil(String(decoding: try Data(contentsOf: store.vaultURL), as: UTF8.self).range(of: "secret-9"))
        let copy = try await Vault.open(url: store.vaultURL, password: "Un-mot-de-passe-solide-1")
        XCTAssertEqual(copy.items.map(\.id), [it.id], "ni carte, ni corbeille")
        XCTAssertEqual(copy.items[0].field("password"), "secret-9")
        XCTAssertEqual(copy.items[0].notes, "")
        do { _ = try await Vault.open(url: store.vaultURL, password: "un-autre-mot-de-passe"); XCTFail("mauvais mot de passe accepté") } catch {}
        store.removeVault()
        XCTAssertFalse(store.hasVault)
    }

    /// Clé d'accès créée dans l'extension : déposée chiffrée, puis rangée une seule fois au bon endroit.
    func testPendingPasskeys() async throws {
        let (url, v) = try await tempVault()
        var it = Item.new(category: .login, vaultId: v.defaultVaultId, by: "Mac")
        it.title = "Exemple"; it.setField("url", "https://www.example.com"); it.setField("username", "ada")
        try v.upsert(it)
        let store = AutoFillStore(folder: url.deletingLastPathComponent().appendingPathComponent("partage"))
        let known = try PasskeyCrypto.create(rpId: "example.com", userHandle: Data([1]), userName: "ada").record
        let other = try PasskeyCrypto.create(rpId: "autre.example", userHandle: Data([2]), userName: "bob").record
        try store.addPending(known, dataKey: v.dataKeyForKeychain)
        try store.addPending(other, dataKey: v.dataKeyForKeychain)
        XCTAssertTrue(store.pending(dataKey: Bytes.random(32)).isEmpty, "illisible pour un autre coffre")

        let waiting = store.pending(dataKey: v.dataKeyForKeychain)
        XCTAssertEqual(Set(waiting.map(\.record.id)), [known.id, other.id])
        for p in waiting { XCTAssertNotNil(try v.savePasskey(p.record)) }
        for p in waiting { XCTAssertNil(try v.savePasskey(p.record), "déjà rangée") }
        XCTAssertEqual(v.item(it.id)?.passkeyRecords, [known])
        XCTAssertEqual(v.activeItems.first { $0.host == "autre.example" }?.passkeyRecords, [other])
        XCTAssertEqual(v.activeItems.count, 2)
        store.removePending(waiting.map(\.url))
        XCTAssertTrue(store.pending(dataKey: v.dataKeyForKeychain).isEmpty)
    }

    func testDefaultFillIdentityAndCard() async throws {
        let (_, v) = try await tempVault()
        var id = Item.new(category: .identity, vaultId: v.defaultVaultId, by: "Mac")
        id.title = "Moi"; id.setField("firstName", "Ada"); id.setField("lastName", "Lovelace")
        try v.upsert(id)
        var card = Item.new(category: .card, vaultId: v.defaultVaultId, by: "Mac")
        card.title = "Visa"; card.setField("number", "4111111111111111")
        try v.upsert(card)

        try v.setDefaultFill(category: .identity, itemId: id.id)
        try v.setDefaultFill(category: .card, itemId: card.id)
        XCTAssertEqual(v.defaultIdentityId, id.id)
        XCTAssertEqual(v.defaultCardId, card.id)
        XCTAssertEqual(v.defaultFill(category: .identity)?.id, id.id)
        XCTAssertEqual(v.defaultFill(category: .card)?.id, card.id)

        try v.updateProfile(firstName: "Ada", lastName: "Lovelace", photo: nil)
        XCTAssertEqual(v.defaultIdentityId, id.id, "updateProfile conserve defaultIdentity")
        XCTAssertEqual(v.defaultCardId, card.id)

        try v.setDefaultFill(category: .identity, itemId: nil)
        XCTAssertNil(v.defaultIdentityId)
        XCTAssertEqual(v.defaultFill(category: .identity)?.id, id.id, "repli sur le seul élément actif")
    }
}
