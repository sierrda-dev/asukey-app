import XCTest
@testable import CoffreKit

/// Récupération par le kit d'urgence et vérification du mot de passe maître.
final class RecoveryTests: XCTestCase {
    private let password = "Un-mot-de-passe-solide-1"
    private let next = "Un-nouveau-mot-de-passe-2"
    private var folder: URL!

    override func setUpWithError() throws {
        Kdf.targetOverride = Kdf(name: "argon2id", memory: 19456, passes: 2, parallelism: 1)
        Vault.seenStore = nil
        Vault.sharedLocations = nil
        folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
    }

    override func tearDown() {
        Kdf.targetOverride = .default
        Vault.seenStore = nil
        FileIO.write = { data, url in try data.write(to: url, options: [.atomic]) }
        try? FileManager.default.removeItem(at: folder)
    }

    private func fixture(_ name: String) -> URL {
        Bundle.module.url(forResource: name, withExtension: nil, subdirectory: "Fixtures")!
    }

    private func text(_ name: String) throws -> String {
        try String(contentsOf: fixture(name), encoding: .utf8).trimmingCharacters(in: .whitespacesAndNewlines)
    }

    private func vault() async throws -> Vault {
        try await Vault.create(url: folder.appendingPathComponent("essai.vault"), password: password)
    }

    private func code(of work: () async throws -> Void) async -> String? {
        do { try await work(); return nil }
        catch let e as VaultError { return e.code }
        catch is VaultRollbackError { return "ROLLBACK" }
        catch { return "\(error)" }
    }

    func testRecoverySetsNewPasswordAndKeepsKit() async throws {
        let v = try await vault()
        XCTAssertFalse(Vault.hasRecovery(at: v.url))
        let kit = try v.setupRecovery()
        XCTAssertTrue(Vault.hasRecovery(at: v.url))

        let back = try await Vault.recover(url: v.url, code: kit.lowercased(), newPassword: next)
        XCTAssertTrue(back.hasRecovery)
        XCTAssertEqual(back.dataKeyForKeychain, v.dataKeyForKeychain)
        let actions = (back.data["audit"]?.array ?? []).compactMap { $0["a"]?.string }
        XCTAssertTrue(actions.contains("unlock_recovery"))

        let again = try await Vault.open(url: v.url, password: next)
        XCTAssertEqual(again.dataKeyForKeychain, v.dataKeyForKeychain)
        let old = await code { _ = try await Vault.open(url: v.url, password: self.password) }
        XCTAssertEqual(old, "PASSWORD")
        // Le même kit sert encore.
        _ = try await Vault.recover(url: v.url, code: kit, newPassword: password)
    }

    func testFailedRecoveryChangesNothing() async throws {
        let v = try await vault()
        let none = await code { _ = try await Vault.recover(url: v.url, code: "AAAAA-AAAAA-AAAAA-AAAAA-AAAAA", newPassword: self.next) }
        XCTAssertEqual(none, "NO_RECOVERY")
        let kit = try v.setupRecovery()
        let before = try Data(contentsOf: v.url)

        let wrong = await code { _ = try await Vault.recover(url: v.url, code: "AAAAA-AAAAA-AAAAA-AAAAA-AAAAA", newPassword: self.next) }
        XCTAssertEqual(wrong, "RECOVERY_CODE")
        let short = await code { _ = try await Vault.recover(url: v.url, code: kit, newPassword: "court") }
        XCTAssertEqual(short, "PASSWORD_SHORT")

        let store = MemorySeenStore()
        store.put(v.seenKey!, Int64.max / 2)
        Vault.seenStore = store
        let older = await code { _ = try await Vault.recover(url: v.url, code: kit, newPassword: self.next) }
        XCTAssertEqual(older, "ROLLBACK")
        Vault.seenStore = nil

        FileIO.write = { _, _ in throw NSError(domain: NSCocoaErrorDomain, code: 640) }
        let unwritten = await code { _ = try await Vault.recover(url: v.url, code: kit, newPassword: self.next) }
        XCTAssertNotNil(unwritten)
        XCTAssertEqual(try Data(contentsOf: v.url), before)
    }

    func testRecoveryKeepsSecretKeyUnlessDropped() async throws {
        let url = folder.appendingPathComponent("secret.vault")
        try FileManager.default.copyItem(at: fixture("secretkey.vault"), to: url)
        let sk = try text("secretkey.txt")
        let v = try await Vault.open(url: url, password: try text("password.txt"), secretKey: sk)
        let kit = try v.setupRecovery()
        let id = Vault.secretKeyId(of: url)

        let missing = await code { _ = try await Vault.recover(url: url, code: kit, newPassword: self.next) }
        XCTAssertEqual(missing, "SECRET_KEY")
        let other = "C7" + String(repeating: "A", count: 26)
        let wrong = await code { _ = try await Vault.recover(url: url, code: kit, newPassword: self.next, secretKey: other) }
        XCTAssertEqual(wrong, "SECRET_KEY_WRONG")

        let kept = try await Vault.recover(url: url, code: kit, newPassword: next, secretKey: sk)
        XCTAssertEqual(kept.secretKeyId, id)
        let ok = try await kept.passwordCheck.verify(next, secretKey: sk)
        XCTAssertTrue(ok)

        let dropped = try await Vault.recover(url: url, code: kit, newPassword: password, dropSecretKey: true)
        XCTAssertNil(dropped.secretKeyId)
        XCTAssertNil(Vault.secretKeyId(of: url))
    }

    func testVerifyPassword() async throws {
        let v = try await vault()
        let check = v.passwordCheck
        let good = try await check.verify(password)
        let bad = try await check.verify("pas-le-bon-mot-de-passe")
        let empty = try await check.verify("")
        XCTAssertTrue(good)
        XCTAssertFalse(bad)
        XCTAssertFalse(empty)
        try v.changeMasterPassword(next)
        XCTAssertNotEqual(check, v.passwordCheck)
    }

    func testSendChoicesLeaveOutTotp() {
        var item = Item.new(category: .login, vaultId: "v", by: "moi")
        item.setField("username", "camille")
        item.setField("password", "secret")
        item.setField("totp", "JBSWY3DPEHPK3PXP")
        item.custom = [CustomField(label: "Code", value: "ABCD", type: "totp"), CustomField(label: "PIN", value: "1234", type: "secret")]
        let choices = SecureSend.choices(for: item)
        XCTAssertEqual(choices.map(\.label), ["Nom d'utilisateur", "Mot de passe", "PIN"])
        XCTAssertEqual(choices.map(\.secret), [false, true, true])
    }

    func testVaultPaletteIsTheSharedOne() {
        XCTAssertEqual(Vault.vaultPalette.map(\.hex), Vault.vaultColors)
    }
}
