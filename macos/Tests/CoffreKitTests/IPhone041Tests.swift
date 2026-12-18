import XCTest
@testable import CoffreKit

/// 0.4.1 sur iPhone (partagé avec le Mac) : alerte de site trompeur, alias e-mail, CXF.
final class IPhone041Tests: XCTestCase {
    private let saved: [(host: String, title: String)] = [
        ("paypal.com", "PayPal"), ("accounts.google.com", "Google"), ("amazon.fr", "Amazon"), ("ovh.com", "OVH"),
    ]

    /// Mêmes cas que V040Tests.LookalikeSites sous Windows.
    func testLookalike() {
        XCTAssertEqual(Lookalike.check("xn--pypal-4ve.com", saved: saved)?.reason, "lookalike", "punycode cyrillique")
        XCTAssertEqual(Lookalike.check("pаypal.com", saved: saved)?.reason, "lookalike", "cyrillique en Unicode")
        XCTAssertEqual(Lookalike.check("paypa1.com", saved: saved)?.reason, "lookalike", "chiffre 1 pour l")
        XCTAssertEqual(Lookalike.check("www.paypa1.com", saved: saved)?.site, "paypal.com", "site imité")
        XCTAssertEqual(Lookalike.check("gooogle.com", saved: saved)?.reason, "typo", "lettre en trop")
        XCTAssertEqual(Lookalike.check("gogole.com", saved: saved)?.reason, "typo", "lettres inversées")
        XCTAssertEqual(Lookalike.check("paypal-securite.com", saved: saved)?.reason, "inside", "nom dans un autre domaine")
        XCTAssertEqual(Lookalike.check("paypal.com.verification.io", saved: saved)?.reason, "inside", "nom en sous-domaine")
        XCTAssertNil(Lookalike.check("www.paypal.com", saved: saved), "vrai site")
        XCTAssertNil(Lookalike.check("mail.google.com", saved: saved), "vrai site, autre sous-domaine")
        XCTAssertNil(Lookalike.check("amazon.de", saved: saved), "même nom, autre pays")
        XCTAssertNil(Lookalike.check("ovh.net", saved: saved), "nom court")
        XCTAssertNil(Lookalike.check("ovb.com", saved: saved), "nom court")
        XCTAssertNil(Lookalike.check("wikipedia.org", saved: saved))
        XCTAssertNil(Lookalike.check("localhost", saved: saved))
        XCTAssertNil(Lookalike.check("192.168.1.1", saved: saved))
    }

    func testPunycode() {
        XCTAssertEqual(Lookalike.unicode("xn--bcher-kva"), "bücher")
        XCTAssertEqual(Lookalike.unicode("xn--mnchen-3ya"), "münchen")
        XCTAssertEqual(Lookalike.unicode("exemple"), "exemple")
        XCTAssertEqual(Lookalike.unicode("xn--!!"), "xn--!!", "illisible : inchangé")
    }

    func testAliasHelpers() throws {
        XCTAssertEqual(EmailAliases.siteOf("https://www.Exemple.fr/login"), "exemple.fr")
        XCTAssertEqual(EmailAliases.siteOf(""), "")
        XCTAssertEqual(EmailAliases.note("exemple.fr"), "asukey : exemple.fr")
        XCTAssertEqual(try EmailAliases.server(EmailAliases.simpleLogin).absoluteString, "https://app.simplelogin.io/")
        XCTAssertEqual(try EmailAliases.server(EmailAliases.addy, custom: "https://alias.exemple.fr/").absoluteString, "https://alias.exemple.fr/")
        XCTAssertThrowsError(try EmailAliases.server(EmailAliases.addy, custom: "http://alias.exemple.fr"))
        XCTAssertThrowsError(try EmailAliases.server("inconnu"))
        XCTAssertEqual(try EmailAliases.checkEmail(" a@b.fr ", EmailAliases.addy), "a@b.fr")
        XCTAssertThrowsError(try EmailAliases.checkEmail("pas une adresse", EmailAliases.addy))
    }

    func testAliasNeedsToken() async {
        do {
            _ = try await EmailAliases.create(service: EmailAliases.simpleLogin, token: "  ", site: "exemple.fr")
            XCTFail("jeton vide accepté")
        } catch let e as AliasError {
            XCTAssertEqual(e.code, "TOKEN")
        } catch {
            XCTFail("\(error)")
        }
    }

    func testCxfRoundTrip() throws {
        var login = Item.new(category: .login, vaultId: "v1", by: "test")
        login.title = "GitHub"
        login.setField("username", "camille")
        login.setField("email", "camille@exemple.fr")
        login.setField("password", "Tr0ub4dor&3-très-long")
        login.setField("url", "https://github.com/login")
        login.setField("totp", "JBSWY3DPEHPK3PXP")
        login.notes = "note\nsur deux lignes"
        login.tags = ["travail"]
        login.custom = [CustomField(label: "site web", value: "https://gist.github.com", type: "url"),
                        CustomField(label: "question", value: "secret", type: "secret")]
        var card = Item.new(category: .card, vaultId: "v1", by: "test")
        card.title = "Visa"
        card.setField("number", "4111111111111111")
        card.setField("expiry", "03/27")
        card.setField("holder", "Camille Martin")
        var trashed = Item.new(category: .note, vaultId: "v1", by: "test")
        trashed.json["deletedAt"] = .number(1)

        let text = Cxf.export([login, card, trashed], accountName: "Camille", vaults: [(id: "v1", name: "Personnel")])
        XCTAssertTrue(text.contains("\"exporterRpId\" : \"asukey.com\""))
        let r = try Cxf.read(Data(text.utf8))
        XCTAssertEqual(r.items.count, 2, "élément supprimé non exporté")
        XCTAssertEqual(r.source, "CXF (asukey)")
        let l = Item(json: r.items.first { $0["title"]?.string == "GitHub" }!)
        XCTAssertEqual(l.category, .login)
        XCTAssertEqual(l.field("username"), "camille")
        XCTAssertEqual(l.field("email"), "camille@exemple.fr", "champ asukey remis à sa place")
        XCTAssertEqual(l.field("password"), "Tr0ub4dor&3-très-long")
        XCTAssertEqual(l.field("url"), "https://github.com/login")
        XCTAssertEqual(try Totp.parse(l.field("totp")).secret, try Totp.parse("JBSWY3DPEHPK3PXP").secret)
        XCTAssertEqual(l.notes, "note\nsur deux lignes")
        XCTAssertTrue(l.tags.contains("travail") && l.tags.contains("importé") && l.tags.contains("Personnel"))
        XCTAssertTrue(l.custom.contains { $0.type == "url" && $0.value == "https://gist.github.com" })
        XCTAssertTrue(l.custom.contains { $0.type == "secret" && $0.value == "secret" && $0.label == "question" })
        let c = Item(json: r.items.first { $0["title"]?.string == "Visa" }!)
        XCTAssertEqual(c.category, .card)
        XCTAssertEqual(c.field("expiry"), "03/27")
        XCTAssertEqual(c.field("holder"), "Camille Martin")
    }

    func testCxfDetectedFromJson() throws {
        let url = FileManager.default.temporaryDirectory.appendingPathComponent("cxf-\(UUID().uuidString).json")
        defer { try? FileManager.default.removeItem(at: url) }
        try Data(#"{"version":{"major":1,"minor":0},"accounts":[{"items":[{"id":"a","title":"","credentials":[{"type":"basic-auth","username":{"fieldType":"string","value":"x@y.fr"},"password":{"fieldType":"concealed-string","value":"pw"}}],"scope":{"urls":["https://exemple.fr"]}}]}]}"#.utf8).write(to: url)
        let r = try Importers.read(.bitwarden, file: url)
        XCTAssertEqual(r.items.count, 1)
        let it = Item(json: r.items[0])
        XCTAssertEqual(it.title, "exemple.fr", "titre d'après l'adresse")
        XCTAssertEqual(it.field("email"), "x@y.fr")
        XCTAssertEqual(Cxf.yearMonth("3/2027"), "2027-03")
        XCTAssertNil(Cxf.yearMonth("13/27"))
        XCTAssertThrowsError(try Cxf.read(Data(#"{"version":{"major":2},"accounts":[]}"#.utf8)))
    }
}
