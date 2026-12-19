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
