import XCTest
@testable import CoffreKit

final class ParityTests: XCTestCase {
    func testSecureSendRoundTrip() throws {
        let made = try SecureSend.create(
            title: "Wechat",
            fields: [.init(label: "mot de passe", value: "secret-test", secret: true)],
            note: "note",
            validity: 86_400,
            sender: "Test",
            recipients: ["Camille"])
        XCTAssertEqual(made.codes["Camille"]?.count, 23)
        let opened = try SecureSend.open(html: made.html, code: made.code)
        XCTAssertEqual(opened["title"]?.string, "Wechat")
        XCTAssertEqual(opened["fields"]?.array?.first?["value"]?.string, "secret-test")
        XCTAssertEqual(opened["recipient"]?.string, "Camille")
        XCTAssertThrowsError(try SecureSend.open(html: made.html, code: "AAAAA-AAAAA-AAAAA-AAAAA"))
    }

    func testEmergencyAccessRoundTrip() async throws {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: dir) }
        let ownerURL = dir.appendingPathComponent("owner.vault")
        let contactURL = dir.appendingPathComponent("contact.vault")
        let copyURL = dir.appendingPathComponent("copie.vault")
        let owner = try await Vault.create(url: ownerURL, password: "motdepasse-owner", firstName: "Owner", lastName: "Test")
        var item = Item.new(category: .login, vaultId: owner.defaultVaultId, by: "Owner")
        item.title = "Banque"
        item.setField("password", "pw-owner")
        try owner.upsert(item)
        let contact = try await Vault.create(url: contactURL, password: "motdepasse-contact", firstName: "Contact", lastName: "Test")
        let code = try contact.myShareCode()
        let package = try owner.createEmergencyAccess(contactShareCode: code, note: "pour plus tard")
        let peek = try Vault.peekEmergency(package)
        XCTAssertEqual(peek.owner, "Owner Test")
        XCTAssertEqual(owner.emergencyContacts.count, 1)
        let opened = try Vault.openEmergency(package: package, contact: contact, destination: copyURL, newPassword: "nouveau-mdp-copie")
        XCTAssertEqual(opened.activeItems.first?.title, "Banque")
        XCTAssertNil(opened.data["identity"])
        let again = try await Vault.open(url: copyURL, password: "nouveau-mdp-copie")
        XCTAssertEqual(again.activeItems.first?.field("password"), "pw-owner")
    }

    func testProtonPassImport() throws {
        let json = """
        {"vaults":{"v1":{"name":"Perso","items":[{"state":1,"data":{"type":"login","metadata":{"name":"Site","note":"n"},"content":{"itemUsername":"lea","password":"pw","urls":["https://exemple.fr"],"totpUri":""}}}]}}}
        """
        let r = try Importers.protonJSON(Data(json.utf8))
        XCTAssertEqual(r.items.count, 1)
        XCTAssertEqual(r.items[0]["fields"]?["username"]?.string, "lea")
        XCTAssertEqual(r.items[0]["fields"]?["url"]?.string, "https://exemple.fr")
    }
}
